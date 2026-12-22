using System.Text.Json;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Session;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Fundação (formato 24) e armadura adotada (formato 26) pelo assistente. Sem conta nova: a proposta grava os números
/// do usuário pelas mesmas edições das janelas (fck em MPa vira kN/m², ângulo em graus vira rad) e recusa o que o
/// Validate do núcleo recusa.
/// </summary>
public sealed class ConcreteProposalTests
{
    private static DocumentSession Session()
    {
        var m = new StructuralModel();
        var a = m.AddNode(1, 0, 0, 0);
        var b = m.AddNode(2, 0, 0, 3);
        var c = m.AddNode(3, 5, 0, 3);
        var concrete = new Material("C30", 2.6e7, 25, 1.1e7) { Kind = MaterialKind.CastInPlaceConcrete };
        m.AddMember(new Member(1, a, b, new Section("P30", 0.09, 6.75e-4, 6.75e-4, 1.1e-3), concrete));
        m.AddMember(new Member(2, b, c, new Section("V2050", 0.1, 2.1e-3, 3.3e-4, 1e-3), new Material("A572", 2e8, 78.5, 7.7e7)));
        m.AddSupport(Support.Fixed(a));
        var s = new DocumentSession();
        s.OpenJson(ModelFile.ToJson(m));
        return s;
    }

    [Fact]
    public void Sapata_e_bloco_entram_pelo_json_e_passam_pelo_arquivo()
    {
        var s = Session();
        const string json = """
            [{"tipo":"fundacao","elemento":"sapata","pilares":[{"no":1,"ap":0.3,"bp":0.3}],"a":2,"b":2,"altura":0.5,"fck":25,"solo":200,"rotacao":90}]
            """;
        var p = Proposal.Create(s.Document, "t", "", JsonSerializer.Deserialize<ProposalOperation[]>(json, JsonSerializerOptions.Web)!);
        Assert.Equal(("fundação 1", "—"), (p.Changes.Single().Single().Alvo, p.Changes.Single().Single().Antes));
        Assert.True(p.Apply(s.History, [0]));

        var f = ModelFile.FromJson(ModelFile.ToJson(ModelBridge.ToModel(s.Document))).Foundations.Single();
        Assert.Equal((FoundationKind.Footing, 25000.0, 200.0), (f.Kind, f.Fck, f.SoilPressure!.Value));
        Assert.Equal(Math.PI / 2, f.Rotation, 12);

        // Trocar a 1 por bloco de duas estacas.
        p = Proposal.Create(s.Document, "t", "", [new FoundationOp("bloco", [new(1, 0.3, 0.3)], 1.6, 0.6, 0.6, 25, Estacas: [[-0.5, 0], [0.5, 0]],
            DiametroEstaca: 0.3, CargaEstaca: 400, Fundacao: 1)]);
        Assert.Contains("sapata isolada", p.Changes.Single().Single().Antes);
        Assert.True(p.Apply(s.History, [0]));
        Assert.Equal(2, s.Document.Foundations.Single().Piles!.Count);

        Assert.Throws<ProposalException>(() => new FoundationOp("sapata", [new(2, 0.3, 0.3)], 2, 2, 0.5, 25, Solo: 200).Describe(s.Document)); // sem apoio
        Assert.Throws<ProposalException>(() => new FoundationOp("sapata", [new(1, 0.3, 0.3)], 2, 2, 0.5, 25).Describe(s.Document)); // sem solo
    }

    [Fact]
    public void Armadura_grava_e_volta_a_automatica()
    {
        var s = Session();
        var p = Proposal.Create(s.Document, "t", "", [new ReinforcementOp(1, Longitudinal: new(4, 0.016), Estribos: new(0.005, 0.15))]);
        Assert.Equal(("automática", "longitudinal 4 ϕ 16; estribos ϕ 5 c/ 150 mm, 2 ramos"), (p.Changes.Single().Single().Antes, p.Changes.Single().Single().Depois));
        Assert.True(p.Apply(s.History, [0]));
        Assert.Equal(new BarSet(4, 0.016), s.Document.Reinforcements.Single().Longitudinal);

        Assert.True(Proposal.Create(s.Document, "t", "", [new ReinforcementOp(1)]).Apply(s.History, [0]));
        Assert.Empty(s.Document.Reinforcements);

        Assert.Throws<ProposalException>(() => new ReinforcementOp(2, Inferior: new(2, 0.01)).Describe(s.Document)); // aço
        Assert.Throws<ProposalException>(() => new ReinforcementOp(1, Estribos: new(0.005, 0.15, 1)).Describe(s.Document)); // um ramo
    }
}
