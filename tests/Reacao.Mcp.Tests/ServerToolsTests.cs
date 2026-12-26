using System.Reflection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Server;
using Reacao.Mcp.Tools;
using Xunit;

namespace Reacao.Mcp.Tests;

/// <summary>
/// O servidor de verdade (o executável, pela entrada e saída padrão) serve toda ferramenta escrita no projeto: uma
/// classe de ferramentas esquecida no Program.cs some do cliente sem erro nenhum (reacao_concreto e reacao_fundacoes
/// ficaram assim até este teste).
/// </summary>
public sealed class ServerToolsTests
{
    [Fact]
    public async Task Servidor_lista_todas_as_ferramentas_do_projeto()
    {
        var written = typeof(ReadTools).Assembly.GetTypes()
            .Where(t => t.GetCustomAttribute<McpServerToolTypeAttribute>() is not null)
            .SelectMany(t => t.GetMethods())
            .Select(m => m.GetCustomAttribute<McpServerToolAttribute>()?.Name)
            .OfType<string>()
            .ToHashSet();

        var dll = Path.Combine(AppContext.BaseDirectory, "Reacao.Mcp.dll");
        await using var client = await McpClient.CreateAsync(
            new StdioClientTransport(new StdioClientTransportOptions { Name = "reacao", Command = "dotnet", Arguments = [dll] }),
            cancellationToken: TestContext.Current.CancellationToken);
        var served = (await client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken)).Select(t => t.Name).ToHashSet();

        Assert.NotEmpty(written);
        Assert.Empty(written.Except(served));
    }

    /// <summary>
    /// Pedido que o Reação não faz (operação ou campo que não existe) volta ao cliente com o motivo, em português, e o
    /// pedido de dizer isso ao usuário. Antes voltava só "An error occurred invoking", e o assistente improvisava.
    /// </summary>
    [Fact]
    public async Task Pedido_que_o_Reacao_nao_faz_volta_com_o_motivo()
    {
        var dll = Path.Combine(AppContext.BaseDirectory, "Reacao.Mcp.dll");
        var ct = TestContext.Current.CancellationToken;
        await using var client = await McpClient.CreateAsync(
            new StdioClientTransport(new StdioClientTransportOptions { Name = "reacao", Command = "dotnet", Arguments = [dll] }), cancellationToken: ct);

        async Task<string> Call(string tool, string operations)
        {
            var args = new Dictionary<string, object?> { ["justificativa"] = "teste", ["operacoes"] = System.Text.Json.JsonDocument.Parse(operations).RootElement };
            var r = await client.CallToolAsync(tool, args, cancellationToken: ct);
            Assert.True(r.IsError);
            return string.Join(" ", r.Content.OfType<ModelContextProtocol.Protocol.TextContentBlock>().Select(c => c.Text));
        }

        var stair = await Call("reacao_propor", """[{"tipo":"gerar_escada","degraus":10}]""");
        Assert.Contains("\"gerar_escada\" não existe", stair);
        Assert.Contains("gerar_galpao", stair);
        Assert.Contains("Diga ao usuário que o Reação ainda não faz isso", stair);
        Assert.Contains("Campo \"cor\" não existe", await Call("reacao_analisar_proposta", """[{"tipo":"acrescentar_no","x":1,"y":0,"z":0,"cor":"azul"}]"""));
        Assert.Contains("campo \"tipo\"", await Call("reacao_propor", """[{"x":1}]"""));
        Assert.Contains("formato errado (em $[0].x)", await Call("reacao_propor", """[{"tipo":"acrescentar_no","x":"um","y":0,"z":0}]"""));
        // Pedido certo passa pela conferência e só para porque o aplicativo não está aberto neste teste.
        Assert.Contains("não está aberto", await Call("reacao_propor", """[{"tipo":"acrescentar_no","x":1,"y":0,"z":0}]"""));
    }
}
