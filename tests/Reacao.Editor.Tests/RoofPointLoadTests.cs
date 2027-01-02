using Reacao.Core.Model;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Força concentrada de cobertura (NBR 6120:2019, 6.4): 1 kN no meio de cada terça, sem a distribuída. Conta à mão na terça
/// biapoiada de 5 m: reações de 0,5 kN em cada ponta; as duas terças somam 2 kN. O caso forma um grupo alternativo com o da
/// sobrecarga distribuída, para não somarem.
/// </summary>
public class RoofPointLoadTests
{
    private static ModelDocument Purlins()
    {
        var m = new StructuralModel();
        var steel = new Material("A36", 200e6, 77, 77e6);
        var section = new Section("Ue", 0.0012, 3e-6, 1e-6, 1e-8);
        var n = new[] { m.AddNode(1, 0, 0, 5), m.AddNode(2, 5, 0, 5), m.AddNode(3, 0, 2, 5), m.AddNode(4, 5, 2, 5) };
        m.AddMember(new Member(1, n[0], n[1], section, steel));
        m.AddMember(new Member(2, n[2], n[3], section, steel));
        foreach (var p in n)
            m.AddSupport(new Support(p, [true, true, true, p.Id is 1 or 3, false, false]));
        m.AddLoadCase(new LoadCase("Sobrecarga de cobertura") { Nature = LoadNature.Variable });
        return ModelBridge.FromModel(m);
    }

    [Fact]
    public void One_kilonewton_at_midspan_alternating_with_the_distributed_load()
    {
        var d = Purlins();
        var op = new RoofPointLoadOp([1, 2], "Sobrecarga de cobertura");
        Assert.Contains(op.Describe(d), c => c.Alvo == "grupo");
        var after = op.ToEdit(d).Apply(d);
        var c = Assert.Single(after.LoadCases, x => x.Name == "Concentrada na cobertura");
        Assert.Equal(LoadNature.Variable, c.Nature);
        Assert.All(c.Loads.OfType<MemberPointLoad>(), l => Assert.Equal((-1.0, 2.5), (l.Value, l.Position)));
        var group = Assert.Single(after.LoadGroups);
        Assert.Equal(LoadGroupRelation.Alternative, group.Relation);
        Assert.Equal(2, group.CaseKeys.Length);

        var model = ModelBridge.ToModel(after);
        var r = Reacao.Solver.LinearStaticAnalysis.Run(model, model.LoadCases.Single(x => x.Name == "Concentrada na cobertura"));
        Assert.Equal(2.0, r.Reactions.Sum(x => x.Fz), 6);
        Assert.Equal(0.5, r.Reactions.Single(x => x.NodeId == 2).Fz, 6);

        Assert.Contains(new RoofPointLoadOp([1]).Describe(d), x => x.Alvo == "aviso");
        Assert.Throws<ProposalException>(() => new RoofPointLoadOp([1], "nada").Describe(d));
        Assert.Throws<ProposalException>(() => new RoofPointLoadOp([1], "Sobrecarga de cobertura").Describe(after));
    }
}
