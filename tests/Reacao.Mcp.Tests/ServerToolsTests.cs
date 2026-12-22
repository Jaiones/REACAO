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
}
