using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Codes.Timber;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Session;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Critérios de madeira pelo assistente (NBR 7190-1:2022, ADR 0202). Sem conta: a proposta grava as classes que o
/// usuário deu como ajuste próprio da barra, e o TimberCriteria do Reacao.Codes as lê de volta.
/// </summary>
public sealed class TimberCriterionProposalTests
{
    [Fact]
    public void Classes_vao_para_a_barra_e_voltam_pelo_arquivo()
    {
        var m = new StructuralModel();
        var section = new Section("8x20", 0.016, 5.3e-5, 8.5e-6, 1e-5);
        m.AddMember(new Member(1, m.AddNode(1, 0, 0, 0), m.AddNode(2, 3, 0, 0), section, TimberClasses.D30.ToCoreMaterial(TimberClasses.D30.E0Mean / 16)));
        m.AddMember(new Member(2, m.GetNode(2), m.AddNode(3, 6, 0, 0), section, new Material("A36", 2e8, 78.5, 7.7e7)));
        var s = new DocumentSession();
        s.OpenJson(ModelFile.ToJson(m));

        var p = Proposal.Create(s.Document, "t", "", [new TimberCriterionOp([1], Carregamento: 3, Umidade: 2)]);
        Assert.Equal(("carregamento 2, umidade 1, serrada", "carregamento 3, umidade 2, serrada"), (p.Changes.Single().Single().Antes, p.Changes.Single().Single().Depois));
        Assert.True(p.Apply(s.History, [0]));

        var back = ModelFile.FromJson(ModelFile.ToJson(ModelBridge.ToModel(s.Document)));
        var c = TimberCriteria.For(back, back.GetMember(1));
        Assert.Equal((3, 2), ((int)c.Load + 1, c.Moisture));

        Assert.Throws<ProposalException>(() => new TimberCriterionOp([2], Umidade: 2).Describe(s.Document)); // aço
        Assert.Throws<ProposalException>(() => new TimberCriterionOp([1], Umidade: 5).Describe(s.Document));
        Assert.Throws<ProposalException>(() => new TimberCriterionOp([1]).Describe(s.Document));
    }
}
