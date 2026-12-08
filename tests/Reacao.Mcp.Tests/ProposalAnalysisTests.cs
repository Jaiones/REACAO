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
        Assert.True(envelope.Proposto.Deslocamento > envelope.Atual!.Deslocamento);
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
            Assert.Equal(expected[e.Nome], e.Proposto.Deslocamento, 12);
    }

    [Fact]
    public void Operacao_invalida_e_recusada_com_o_motivo()
    {
        var e = Assert.Throws<McpException>(() => ProposalTools.Analyze([new SetNodeOp(9999, 0, 0, 0)], Example()));
        Assert.Contains("9999", e.Message);
    }

    [Fact]
    public void Esforcos_e_reacao_do_balanco_pela_estatica()
    {
        // Balanço de L = 6 m engastado em x = 0, carga P = 10 kN para baixo na ponta. Isostático (estática elementar;
        // por exemplo Hibbeler, Resistência dos Materiais, 7ª ed., cap. 6): |M|máx = P·L = 60 kN·m no engaste,
        // |V| = P = 10 kN em toda a barra, reação = P = 10 kN e N = 0. Não depende da rigidez da seção.
        const double P = 10, L = 6;
        var model = Editor.Editing.PropertyEdits.AddLoadCase("G").Apply(ModelDocument.Empty());
        model = Proposal.Create(model, "t", "", [
            new AddMemberOp(0, 0, 0, L, 0, 0, "W 150 x 13,0", "MR250"),
            new SetSupportOp([[0, 0, 0]], "engaste"),
        ]).Preview;
        var dir = Path.Combine(Path.GetTempPath(), "reacao-balanco-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "balanco.reacao");
        ModelFile.Save(ModelBridge.ToModel(model), file);
        var tip = model.Nodes.Values.Single(n => n.X == L).Id;

        var analysis = ProposalTools.Analyze([new AddNodalLoadOp("G", [tip], 0, 0, -P)], file);

        var g = analysis.Estados.Single(e => e.Nome == "G").Proposto;
        Assert.Equal(P * L, g.Momento, 6);
        Assert.Equal(P, g.Cortante, 6);
        Assert.Equal(P, g.Reacao, 6);
        Assert.Equal(0, g.Normal, 6);
        Assert.True(g.Deslocamento > 0);
    }
}
