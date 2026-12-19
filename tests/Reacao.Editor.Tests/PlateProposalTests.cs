using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Session;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Laje, parede e cor de caso pelo assistente (formato 17, ADR 0241). Sem conta nova: a proposta grava o contorno, o tipo
/// e a cor que o usuário informou; a parede fora do prumo e a cor fora de #RRGGBB são recusadas já na proposta.
/// </summary>
public sealed class PlateProposalTests
{
    private static DocumentSession Session()
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddLoadCase(new LoadCase("Q") { Nature = LoadNature.Variable });
        var s = new DocumentSession();
        s.OpenJson(ModelFile.ToJson(m));
        return s;
    }

    private static readonly double[][] Vertical = [[0, 0, 0], [4, 0, 0], [4, 0, 3], [0, 0, 3]];

    [Fact]
    public void Parede_vertical_entra_como_parede_e_laje_como_laje()
    {
        var s = Session();
        Assert.True(Proposal.Create(s.Document, "t", "", [new PlateOp(Vertical, 0.15, "C30", 0.5, "parede")]).Apply(s.History, [0]));
        double[][] floor = [[0, 0, 3], [4, 0, 3], [4, 5, 3], [0, 5, 3]];
        Assert.True(Proposal.Create(s.Document, "t", "", [new PlateOp(floor, 0.12, "C30")]).Apply(s.History, [0]));

        Assert.Equal([PlateKind.Wall, PlateKind.Slab], s.Document.Plates.Values.Select(p => p.Kind));
        Assert.Equal(0.15, s.Document.Plates[1].Thickness);
    }

    [Fact]
    public void Parede_fora_do_prumo_e_recusada()
    {
        var s = Session();
        double[][] floor = [[0, 0, 0], [4, 0, 0], [4, 5, 0], [0, 5, 0]];
        Assert.Throws<ProposalException>(() => Proposal.Create(s.Document, "t", "", [new PlateOp(floor, 0.15, "C30", 0.5, "parede")]));
        Assert.Throws<ProposalException>(() => Proposal.Create(s.Document, "t", "", [new PlateOp(Vertical, 0.15, "C30", 0.5, "viga")]));
    }

    [Fact]
    public void Cor_do_caso_entra_e_volta_a_automatica()
    {
        var s = Session();
        var p = Proposal.Create(s.Document, "t", "", [new CaseColorOp("q", "#ff8800")]);
        Assert.Equal("#FF8800", p.Changes.Single().Single().Depois);
        Assert.True(p.Apply(s.History, [0]));
        Assert.Equal("#FF8800", s.Document.LoadCases.Single().Color);
        Assert.Equal("#FF8800", ModelBridge.ToModel(s.Document).LoadCases.Single().Color);

        Assert.True(Proposal.Create(s.Document, "t", "", [new CaseColorOp("Q", null)]).Apply(s.History, [0]));
        Assert.Null(s.Document.LoadCases.Single().Color);

        Assert.Throws<ProposalException>(() => Proposal.Create(s.Document, "t", "", [new CaseColorOp("Q", "laranja")]));
        Assert.Throws<ProposalException>(() => Proposal.Create(s.Document, "t", "", [new CaseColorOp("G", "#000000")]));
    }
}
