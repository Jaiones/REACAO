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

    [Fact]
    public void Girder_alone_needs_no_extra_bar_and_solid_slab_is_not_a_joist_slab()
    {
        Assert.DoesNotContain(ConcreteMemberDesigner.JoistRebars(Model(), 1, 0.39e-4, 0)!.Bars, b => b.Mark == "N1");
        var solid = new StructuralModel();
        solid.SetPlate(Model().Plates.First() with { System = null });
        Assert.Null(ConcreteMemberDesigner.JoistRebars(solid, 1, 1e-4, 0));
    }
}
