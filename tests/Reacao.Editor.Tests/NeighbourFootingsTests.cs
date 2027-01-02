using Xunit;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;

namespace Reacao.Editor.Tests;

/// <summary>"Otimizar as sapatas" com vizinhas perto demais e com o pilar fora do centro. Equilíbrio: a área não muda com a forma, N·γ/σ.</summary>
public class NeighbourFootingsTests
{
    private static Foundation Footing(int node) => new(node, FoundationKind.Footing, [new(node, 0.2, 0.2)], 0.8, 0.8, 0.4, 0.05, 25_000)
    { SoilPressure = 200, Bars = [new("a", 0.010, 6, 0.14), new("b", 0.010, 6, 0.14)] };

    private static IReadOnlyList<FootingResize> Resize((double X, double Load)[] columns, out StructuralModel model, IReadOnlyList<Foundation>? saved = null, IReadOnlySet<int>? only = null)
    {
        var m = new StructuralModel();
        var g = new LoadCase("G");
        var steel = new Material("S", 200e6, 0.3, 78.5);
        for (var i = 1; i <= columns.Length; i++)
        {
            var (x, load) = columns[i - 1];
            var (foot, top) = (m.AddNode(i, x, 0, 0), m.AddNode(i + 100, x, 0, 3));
            m.AddMember(new Member(i, foot, top, new Section("P", 0.01, 1e-4, 1e-4, 1e-6), steel));
            m.AddSupport(new Support(foot, [true, true, true, false, false, true]));
            m.AddSupport(new Support(top, [true, true, false, false, false, false]));
            g.Add(new NodalLoad(top, 0, 0, -load));
        }

        m.AddLoadCase(g);
        m.AddCombination("ELS", (g, 1.0));
        m.AddCombination("ELU", (g, 1.4));
        m.Foundations = saved ?? [.. columns.Select((_, i) => Footing(i + 1))];
        var doc = ModelBridge.FromModel(m);
        model = ModelBridge.ToModel(doc);
        return FoundationChecks.Resize(model, AnalysisRunner.Run(doc, 1), only: only);
    }

    private static List<Foundation> After(StructuralModel model, IReadOnlyList<FootingResize> list) =>
        [.. model.Foundations.Select(f => list.FirstOrDefault(r => r.Before.Id == f.Id)?.After ?? f)];

    [Fact]
    public void Two_close_footings_get_narrower_and_longer_until_they_fit()
    {
        // 600 kN em 200 kPa: 3 m² mais o peso, lado de 1,80 m; com 1,50 m entre eixos, as quadradas se invadiriam.
        var list = Resize([(0, 600), (1.5, 600), (8, 600)], out var model);
        var after = After(model, list);
        Assert.Empty(FoundationChecks.Overlaps(model, after));
        Assert.All(list, r => Assert.True(r.Ok));
        Assert.Equal((1.5, 1.5), (after[0].A, after[1].A));
        Assert.InRange(after[0].B, 2.0, 2.3);
        Assert.Equal(after[2].A, after[2].B); // a que está longe continua quadrada
        // Gravadas, não há mais o que propor.
        Assert.Empty(Resize([(0, 600), (1.5, 600), (8, 600)], out _, after));
    }

    [Fact]
    public void A_fixed_neighbour_makes_the_other_give_way()
    {
        var saved = new[] { Footing(1) with { A = 1.8, B = 1.8, H = 0.55 }, Footing(2) };
        var list = Resize([(0, 600), (1.5, 400)], out var model, saved, new HashSet<int> { 2 });
        var after = After(model, list);
        Assert.Equal(2, Assert.Single(list).Before.Id);
        Assert.Equal((1.8, 1.2), (after[0].A, after[1].A)); // 2·1,5 − 1,8
        Assert.Empty(FoundationChecks.Overlaps(model, after));
    }

    [Fact]
    public void Columns_too_close_keep_the_free_proposal_and_the_overlap_shows()
    {
        var list = Resize([(0, 600), (0.5, 600)], out var model);
        Assert.Equal((list[0].After.A, list[0].After.A), (list[0].After.B, list[1].After.A));
        Assert.Single(FoundationChecks.Overlaps(model, After(model, list)));
    }

    [Fact]
    public void A_footing_off_its_column_keeps_the_boundary_side_and_grows_along_it()
    {
        // Rente à divisa: a = 1,0 m, pilar de 20 cm na borda, e = 0,40 m, com H = N·e/3 no topo. 150 kN em 200 kPa: 1,0 × 1,0 não basta com H·h.
        var saved = new[] { Footing(1) with { A = 1.0, B = 1.0, OffsetX = 0.4 } };
        var r = Assert.Single(Resize([(0, 150)], out _, saved));
        Assert.True(r.Ok, string.Join(" ", r.Check.Checks.Select(c => $"{c.Id} {c.Utilization:0.00}")));
        Assert.Equal((1.0, 0.4), (r.After.A, r.After.OffsetX));
        Assert.InRange(r.After.B, 1.05, 1.5);
        Assert.Equal(0.55, r.After.H); // a aba maior, 0,80 m, dos dois lados: 1,6/3
        // Com o dobro da carga nem 2,5 vezes o lado basta: a linha sai em vermelho, não calada.
        Assert.False(Assert.Single(Resize([(0, 300)], out _, saved)).Ok);
    }
}
