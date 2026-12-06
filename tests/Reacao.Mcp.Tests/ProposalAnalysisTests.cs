using System.Runtime.CompilerServices;
using ModelContextProtocol;
using Reacao.Core.IO;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Session;
using Reacao.Mcp.Tools;
using Xunit;

namespace Reacao.Mcp.Tests;

/// <summary>Analisar uma proposta no solver antes de aprovar: nada é alterado e os números são os do solver.</summary>
public sealed class ProposalAnalysisTests
{
    private static string Example([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Reacao.App", "Examples", "galpao-20x18.reacao"));

    private static ProposalOperation[] SmallerSections()
    {
        var s = new DocumentSession();
        s.Open(Example());
        return [new SetSectionOp(s.Document.Members.Keys.ToList(), "W 150 x 13,0")];
    }

    [Fact]
    public void Secao_menor_aumenta_o_deslocamento_e_o_arquivo_nao_muda()
    {
        var bytes = File.ReadAllBytes(Example());

        var analysis = ProposalTools.Analyze(SmallerSections(), Example());

        Assert.Equal(bytes, File.ReadAllBytes(Example()));
        Assert.Equal("Reação", analysis.Motor);
        var envelope = Assert.Single(analysis.Estados, e => e.Nome == "Envoltória");
        Assert.NotNull(envelope.Atual);
        Assert.True(envelope.Proposto > envelope.Atual);
    }

    [Fact]
    public void Proposto_e_o_mesmo_que_o_solver_da_ao_arquivo_ja_alterado()
    {
        // Caminho independente: aplica as operações, grava o arquivo e pede os resultados pela ferramenta de leitura.
        var session = new DocumentSession();
        session.Open(Example());
        var preview = Proposal.Create(session.Document, "teste", "", SmallerSections()).Preview;
        var dir = Path.Combine(Path.GetTempPath(), "reacao-mcp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var changed = Path.Combine(dir, "alterado.reacao");
        ModelFile.Save(ModelBridge.ToModel(preview), changed);

        var expected = ReadTools.Results(changed).Estados.ToDictionary(e => e.Nome, e => e.DeslocamentoMaximo);
        var analysis = ProposalTools.Analyze(SmallerSections(), Example());

        Assert.Equal(expected.Count, analysis.Estados.Count);
        foreach (var e in analysis.Estados)
            Assert.Equal(expected[e.Nome], e.Proposto, 12);
    }

    [Fact]
    public void Operacao_invalida_e_recusada_com_o_motivo()
    {
        var e = Assert.Throws<McpException>(() => ProposalTools.Analyze([new SetNodeOp(9999, 0, 0, 0)], Example()));
        Assert.Contains("9999", e.Message);
    }
}
