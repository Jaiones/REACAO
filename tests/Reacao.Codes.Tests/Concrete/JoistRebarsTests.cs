using Reacao.Catalogs;
using Reacao.Codes.Concrete;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>Barras da treliçada: vigotas a meio entre-eixo da borda e só o que falta depois dos banzos da treliça. Contas à mão.</summary>
public class JoistRebarsTests
{
    // 3,0 × 4,0 m com as vigotas em y, a cada 42 cm; TB 12M tem dois banzos inferiores φ5: 2 × 0,196 = 0,393 cm².
    private static StructuralModel Model()
    {
        var m = new StructuralModel();
        m.SetPlate(new Plate(1, [new(0, 0, 3), new(3, 0, 3), new(3, 4, 3), new(0, 4, 3)], 0.16, Reacao.Catalogs.Materials.Concrete.FromFck(25).ToCoreMaterial(), 0.5)
        {
            System = new SlabSystem(SlabType.Lattice) { Direction = new Vector3(0, 1, 0), RibSpacing = 0.42, RibWidth = 0.10, TotalHeight = 0.16, Topping = 0.04, Product = "TB 12M", PinnedRibs = true },
        });
        return m;
    }

    [Fact]
    public void Extra_bar_covers_what_the_girder_lacks_in_every_joist()
    {
        var bars = ConcreteMemberDesigner.JoistRebars(Model(), 1, 0.80e-4, 0)!.Bars;
        // Faltam 0,407 cm²: duas φ5 (0,393) não chegam, uma φ8 (0,503) cobre com menos aço que duas φ6,3 (0,623).
        var extra = Assert.Single(bars, b => b.Mark == "N1");
        Assert.Equal((0.008, 7), (extra.Diameter, extra.Count)); // a primeira a 0,21 m da borda x = 3: eixos em 2,79 − 0,42k, o 7º em 0,27 m
        Assert.Equal(0.27, Math.Min(extra.Points[0].X, extra.Points[0].X + 6 * extra.Spacing * extra.Direction.X), 9);
        Assert.Equal(4.08, (extra.Points[1] - extra.Points[0]).Length, 9); // 4 cm além de cada borda
        Assert.Equal(0, extra.Points[1].X - extra.Points[0].X, 9);
        Assert.Equal(["N1", "N5", "N6"], bars.Select(b => b.Mark));
        Assert.All(bars.Skip(1), m => Assert.True(Math.PI * m.Diameter * m.Diameter / 4 / m.Spacing >= 0.9e-4 - 1e-9));
    }

    // Duas biapoiadas de 4,0 m em y lado a lado na linha das vigotas (y = 4): vão de 4 m, menor lado de 3 m.
    [Theory]
    [InlineData(0.80e-4, 0.9e-4)] // 0,15 × 0,80 / 0,42 = 0,29 cm²/m: manda o mínimo de 0,9
    [InlineData(4.20e-4, 1.5e-4)] // 0,15 × 4,20 / 0,42 = 1,5 cm²/m
    public void Pinned_joists_get_one_short_top_bar_over_the_beam_between_two_slabs(double asPerRib, double need)
    {
        var m = Model();
        var first = m.Plates.First();
        m.SetPlate(first with { Id = 2, Outline = [new(0, 4, 3), new(3, 4, 3), new(3, 8, 3), new(0, 8, 3)] });
        var steel = m.Plates.ToDictionary(p => p.Id, p => ConcreteMemberDesigner.JoistCrackSteel(p, asPerRib)!.Value);
        Assert.Equal((double.NaN, need), (steel[1].TopX, Math.Round(steel[1].TopY, 9)));

        var top = Assert.Single(ConcreteMemberDesigner.JoistRebars(m, 1, asPerRib, 0, steel)!.Bars, b => b.Mark.StartsWith("N3", StringComparison.Ordinal));
        Assert.True(Math.PI * top.Diameter * top.Diameter / 4 / top.Spacing >= need - 1e-9);
        Assert.Equal(2, top.Points.Count); // reta: na capa não há altura para a perna
        Assert.Equal((3.25, 4.75), (Math.Round(top.Points.Min(p => p.Y), 6), Math.Round(top.Points.Max(p => p.Y), 6))); // 0,25 × 3 m para cada lado
        // A comum sai numa laje só, e a borda de fora não ganha negativa.
        Assert.DoesNotContain(ConcreteMemberDesigner.JoistRebars(m, 2, asPerRib, 0, steel)!.Bars, b => b.Mark[..2] is "N3" or "N4");
        // Vigota contínua não usa a construtiva.
        Assert.Null(ConcreteMemberDesigner.JoistCrackSteel(first with { System = first.System! with { PinnedRibs = false } }, asPerRib));
    }

    [Fact]
    public void Joists_that_land_on_the_beam_give_the_shared_bar_when_the_other_slab_runs_along_it()
    {
        // A laje 1 tem as vigotas em x, paralelas à viga y = 4; as da laje 2, em y, chegam nela.
        var m = Model();
        var first = m.Plates.First();
        m.SetPlate(first with { System = first.System! with { Direction = new Vector3(1, 0, 0) } });
        m.SetPlate(first with { Id = 2, Outline = [new(0, 4, 3), new(3, 4, 3), new(3, 8, 3), new(0, 8, 3)] });
        var steel = m.Plates.ToDictionary(p => p.Id, p => ConcreteMemberDesigner.JoistCrackSteel(p, 0.80e-4)!.Value);
        Assert.DoesNotContain(ConcreteMemberDesigner.JoistRebars(m, 1, 0.80e-4, 0, steel)!.Bars, b => b.Mark[..2] is "N3" or "N4");
        Assert.Single(ConcreteMemberDesigner.JoistRebars(m, 2, 0.80e-4, 0, steel)!.Bars, b => b.Mark[..2] == "N3");
    }

    [Fact]
    public void Girder_alone_needs_no_extra_bar_and_solid_slab_is_not_a_joist_slab()
    {
        Assert.DoesNotContain(ConcreteMemberDesigner.JoistRebars(Model(), 1, 0.39e-4, 0)!.Bars, b => b.Mark == "N1");
        var solid = new StructuralModel();
        solid.SetPlate(Model().Plates.First() with { System = null });
        Assert.Null(ConcreteMemberDesigner.JoistRebars(solid, 1, 1e-4, 0));
    }
}
