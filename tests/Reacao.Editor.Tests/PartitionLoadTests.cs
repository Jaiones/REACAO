using Reacao.Core.Model;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Divisórias sem posição definida (NBR 6120:2019, 6.2, Tabela 11) numa laje de 4 × 5 m de apartamento: parede de 1,5 kN/m com
/// carga de uso de 1,5 kN/m² cai na faixa até 2,0 kN/m, 0,75 kN/m². À mão: 0,75 × 20 m² = 15 kN nos apoios.
/// </summary>
public class PartitionLoadTests
{
    private static ModelDocument Slab()
    {
        var m = new StructuralModel();
        var concrete = new Material("C25", 25e6, 25, 10.4e6);
        var section = new Section("V", 0.06, 4.5e-4, 1.25e-4, 3e-4);
        var n = new[] { m.AddNode(1, 0, 0, 3), m.AddNode(2, 4, 0, 3), m.AddNode(3, 4, 5, 3), m.AddNode(4, 0, 5, 3) };
        for (var i = 0; i < 4; i++)
        {
            m.AddMember(new Member(i + 1, n[i], n[(i + 1) % 4], section, concrete));
            m.AddSupport(new Support(n[i], [true, true, true, true, true, true]));
        }

        m.SetPlate(new Plate(5, n.Select(p => new Vector3(p.X, p.Y, p.Z)).ToList(), 0.1, concrete, 0.5));
        m.AddLoadCase(new LoadCase("G", false) { Nature = LoadNature.Permanent });
        return ModelBridge.FromModel(m);
    }

    [Fact]
    public void Table_11_load_reaches_the_supports()
    {
        var d = Slab();
        var op = new PartitionLoadOp([5], 1.5, 1.5);
        Assert.Contains("0.75 kN/m²", Assert.Single(op.Describe(d)).Depois);
        d = op.ToEdit(d).Apply(d);
        var c = Assert.Single(d.LoadCases, x => x.Name == "Divisórias");
        Assert.Equal(LoadNature.Permanent, c.Nature);
        Assert.Equal(-0.75, Assert.IsType<PlatePressure>(Assert.Single(c.Loads)).Value);

        var set = AnalysisRunner.Run(d, 0, TestContext.Current.CancellationToken);
        Assert.True(set.HasResults, string.Join(" | ", set.Messages.Select(m => m.Code + ": " + m.Text)));
        var state = set.States.First(s => s.Name == "Divisórias").State!;
        Assert.Equal(15.0, d.Supports.Keys.Sum(id => state.Reaction(id).Fz), 6);
    }

    [Fact]
    public void Heavy_wall_and_high_use_load_are_refused()
    {
        var d = Slab();
        Assert.Contains("carga em linha", Assert.Throws<ProposalException>(() => new PartitionLoadOp([5], 3.5, 1.5).Describe(d)).Message);
        Assert.Contains("dispensa", Assert.Throws<ProposalException>(() => new PartitionLoadOp([5], 1.0, 5.0).Describe(d)).Message);
        Assert.Throws<ProposalException>(() => new PartitionLoadOp([9], 1.0, 1.5).Describe(d));
    }
}
