using System.Collections.Immutable;
using Reacao.Core.Model;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Força concentrada de cobertura (NBR 6120:2019, 6.4): 1 kN no meio de cada terça, sem a distribuída, e valendo só para a
/// terça. Terça de 5 m em dois trechos de 2,5 m (uma peça) sobre duas vigas apoiadas nas pontas. Conta à mão: uma força de
/// 1 kN no meio da peça (no fim do primeiro trecho), reações de 0,5 kN em cada ponta da terça; os 0,5 kN para cima postos
/// nas pontas anulam essas reações, e os apoios das vigas ficam com zero. O caso forma um grupo alternativo com o da
/// sobrecarga distribuída, para não somarem.
/// </summary>
public class RoofPointLoadTests
{
    private static ModelDocument Roof()
    {
        var m = new StructuralModel();
        var steel = new Material("A36", 200e6, 77, 77e6);
        var section = new Section("Ue", 0.0012, 3e-6, 1e-6, 1e-8);
        var a = m.AddNode(1, 0, 0, 5);
        var b = m.AddNode(2, 5, 0, 5);
        var mid = m.AddNode(5, 2.5, 0, 5);
        m.AddMember(new Member(1, a, mid, section, steel));
        m.AddMember(new Member(2, mid, b, section, steel));
        var supports = new[] { m.AddNode(6, 0, -2, 5), m.AddNode(7, 0, 2, 5), m.AddNode(8, 5, -2, 5), m.AddNode(9, 5, 2, 5) };
        m.AddMember(new Member(3, supports[0], a, section, steel));
        m.AddMember(new Member(4, a, supports[1], section, steel));
        m.AddMember(new Member(5, supports[2], b, section, steel));
        m.AddMember(new Member(6, b, supports[3], section, steel));
        foreach (var p in supports)
            m.AddSupport(new Support(p, [true, true, true, true, false, false]));
        m.AddLoadCase(new LoadCase("Sobrecarga de cobertura") { Nature = LoadNature.Variable });
        var d = ModelBridge.FromModel(m);
        return d with { Pieces = [new MemberPiece("Terça 1", [1, 2])] };
    }

    [Fact]
    public void One_kilonewton_per_purlin_that_does_not_reach_the_frames()
    {
        var d = Roof();
        var op = new RoofPointLoadOp([1, 2], "Sobrecarga de cobertura");
        var changes = op.Describe(d);
        Assert.Single(changes, c => c.Alvo.Contains("Terça 1"));
        Assert.Contains(changes, c => c.Alvo == "grupo");
        var after = op.ToEdit(d).Apply(d);
        var c = Assert.Single(after.LoadCases, x => x.Name == "Concentrada na cobertura");
        Assert.Equal(LoadNature.Variable, c.Nature);
        var point = Assert.Single(c.Loads.OfType<MemberPointLoad>());
        Assert.Equal((1, -1.0, 2.5), (point.Member.Id, point.Value, point.Position));
        Assert.Equal([0.5, 0.5], c.Loads.OfType<NodalLoad>().Select(l => l.Fz));
        var group = Assert.Single(after.LoadGroups);
        Assert.Equal(LoadGroupRelation.Alternative, group.Relation);

        var model = ModelBridge.ToModel(after);
        var r = Reacao.Solver.LinearStaticAnalysis.Run(model, model.LoadCases.Single(x => x.Name == "Concentrada na cobertura"));
        Assert.All(r.Reactions, x => Assert.Equal(0, x.Fz, 6));

        Assert.Contains(new RoofPointLoadOp([1]).Describe(d), x => x.Alvo == "aviso");
        Assert.Throws<ProposalException>(() => new RoofPointLoadOp([1], "nada").Describe(d));
        Assert.Throws<ProposalException>(() => new RoofPointLoadOp([1], "Sobrecarga de cobertura").Describe(after));
    }
}
