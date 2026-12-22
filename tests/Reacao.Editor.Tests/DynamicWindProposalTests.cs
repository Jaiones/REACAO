using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

// Vento dinâmico pelo assistente (proposta vento_dinamico): a torre de 10 pavimentos do DynamicWindRunTests, com o vento do
// projeto (V0 40 m/s, S1 1, categoria III, grupo 3 do S3), dá o mesmo caso que a tela Carregamentos > Vento dinâmico
// (DynamicWindRun, conferido lá contra a chamada direta do método discreto da NBR 6123:2023, 9.4). Nada entra antes de
// aprovar, e aprovar é um passo só do desfazer.
public class DynamicWindProposalTests
{
    private static ModelDocument Tower(bool wind = true)
    {
        const double g = 9.80665;
        var m = new StructuralModel();
        var steel = new Material("aço", 2.0e8, 78.5, 7.7e7, 1.2e-5, 7.85);
        var section = new Section("pilar", 0.1, 8e-3, 8e-3, 1.6e-2);
        var nodes = Enumerable.Range(0, 11).Select(k => m.AddNode(k + 1, 0, 0, 3.0 * k)).ToList();
        for (var k = 0; k < 10; k++)
            m.AddMember(new Member(k + 1, nodes[k], nodes[k + 1], section, steel));
        m.AddSupport(Support.Fixed(nodes[0]));
        var dead = new LoadCase("G") { Nature = LoadNature.Permanent };
        foreach (var n in nodes.Skip(1))
            dead.Add(new NodalLoad(n, Fz: -20 * g));
        m.AddLoadCase(dead);
        var d = ModelBridge.FromModel(m);
        return wind ? d with { Wind = new WindSettings { V0 = 40, S1 = 1, Category = "III", S3Group = 3 } } : d;
    }

    [Fact]
    public void Proposal_gives_the_same_case_as_the_screen_in_one_undo_step()
    {
        var d0 = Tower();
        var p = Proposal.Create(d0, "Claude", "pedido do usuário: vento dinâmico, edifício de aço soldado, Ca 1,2",
            [new DynamicWindOp("edificio-aco-soldado", 1.2, Largura: 10)]);
        var screen = DynamicWindRun.Run(d0, 0, 40, 1, Nbr6123.Edition2023.S3(3).Value, TerrainCategory.III, 0.01, 1.2, width: 10,
            cancellationToken: TestContext.Current.CancellationToken);

        var changes = Assert.Single(p.Changes);
        Assert.Contains(changes, c => c.Alvo == "modo usado" && c.Depois.StartsWith($"{screen.Mode}º modo"));
        Assert.Contains(changes, c => c.Alvo == "não incluído");
        Assert.Equal(10, changes.Count(c => c.Alvo.StartsWith("cota ")));

        var h = new DocumentHistory(d0);
        Assert.True(p.Apply(h, [0]));
        var added = h.Current.LoadCases.Single(c => c.Name == screen.Wind.Case.Name);
        var expected = screen.Wind.Case.NodalLoads.Sum(l => l.Fx);
        var model = ModelBridge.ToModel(h.Current);
        Assert.Equal(expected, model.LoadCases.Single(c => c.Name == added.Name).NodalLoads.Sum(l => l.Fx), 4);
        Assert.Equal(LoadNature.Wind, added.Nature);

        h.Undo();
        Assert.Same(d0, h.Current);
    }

    [Fact]
    public void Missing_wind_unknown_type_or_bad_direction_are_refused_with_the_reason()
    {
        var none = Assert.Throws<ProposalException>(() => Proposal.Create(Tower(wind: false), "Claude", "", [new DynamicWindOp("madeira", 1.2)]));
        Assert.Contains("gerar_vento", none.Message);
        var type = Assert.Throws<ProposalException>(() => Proposal.Create(Tower(), "Claude", "", [new DynamicWindOp("galpao", 1.2)]));
        Assert.Contains("concreto-aporticado", type.Message);
        var dir = Assert.Throws<ProposalException>(() => Proposal.Create(Tower(), "Claude", "", [new DynamicWindOp("madeira", 1.2, 45)]));
        Assert.Contains("270", dir.Message);
    }
}
