using System.Runtime.CompilerServices;
using Reacao.Editor.Assistant;
using Reacao.Editor.Session;
using Reacao.Mcp.Tools;
using ModelContextProtocol;
using Xunit;

namespace Reacao.Mcp.Tests;

/// <summary>Ferramentas sobre o modelo aberto no App, pelo canal local (ADR 0091). Um App de teste no mesmo processo.</summary>
public sealed class LiveToolsTests
{
    private static string Example([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Reacao.App", "Examples", "galpao-20x18.reacao"));

    [Fact]
    public async Task Le_o_modelo_aberto_com_alteracao_nao_salva_e_a_situacao_da_proposta()
    {
        var session = new DocumentSession();
        session.Open(Example());
        session.History.Execute(Editor.Editing.ModelEdits.AddNode(0, 0, 12)); // alteração não salva
        var inbox = new AssistantInbox(session);
        var pipe = "reacao-teste-" + Guid.NewGuid().ToString("N")[..8];
        await using var host = new AssistantChannelHost(inbox, session, pipe);
        // Espera o canal subir: com a máquina carregada pelos outros testes, 1,5 s da ferramenta podem não bastar.
        Assert.NotNull(await AssistantChannel.SendAsync(new ChannelRequest("documento"), pipe, 15000, TestContext.Current.CancellationToken));
        ReadTools.PipeName = pipe;
        try
        {
            var summary = ReadTools.ReadModel();
            Assert.Equal(session.Document.Nodes.Count, summary.Nos);
            Assert.Contains("aberto no aplicativo", summary.Arquivo);

            var p = inbox.Submit("Claude", "", [new AddNodeOp(1, 1, 1)]);
            Assert.Equal("Pendente", ProposalTools.Status(p.Id).Situacao);
            inbox.Reject(p.Id);
            Assert.Equal("Recusada", ProposalTools.Status(p.Id).Situacao);
            Assert.Throws<McpException>(() => ProposalTools.Status("nao-existe"));
        }
        finally
        {
            ReadTools.PipeName = null;
        }
    }

    [Fact]
    public void Sem_o_app_aberto_a_ferramenta_explica_o_que_fazer()
    {
        ReadTools.PipeName = "reacao-ninguem-" + Guid.NewGuid().ToString("N")[..8];
        try
        {
            var e = Assert.Throws<McpException>(() => ReadTools.ReadModel());
            Assert.Contains("não está aberto", e.Message);
        }
        finally
        {
            ReadTools.PipeName = null;
        }
    }
}
