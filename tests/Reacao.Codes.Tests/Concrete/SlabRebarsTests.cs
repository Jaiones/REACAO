using Reacao.Catalogs;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Barras da laje para o Revit (formato 34): malhas no retângulo do contorno, positivas 4 cm além do contorno (20.1 da
/// ABNT NBR 6118:2023) e cobrimento de laje do critério padrão. Contas à mão.
/// </summary>
public class SlabRebarsTests
{
    private static StructuralModel Model()
    {
        var m = new StructuralModel();
        m.SetPlate(new Plate(1, [new(0, 0, 3), new(4, 0, 3), new(4, 5, 3), new(0, 5, 3)], 0.10,
            Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial(), 0.5));
        return m;
    }

    [Fact]
    public void Saved_layers_become_bar_sets_in_the_slab()
    {
        var model = Model();
        model.SlabReinforcements = [new SlabReinforcement(1) { BottomX = new SlabBars(0.0063, 0.12), BottomY = new SlabBars(0.005, 0.20) }];
        var r = ConcreteMemberDesigner.SlabRebars(model, 1)!;
        var c = r.Cover;
        Assert.Equal(2, r.Bars.Count);
        var x = r.Bars[0];
        // N1: 4 m + 2·4 cm ao longo de x, repetida em y a cada 12 cm na largura 5 − 2c; por baixo, a c + φ/2 da face.
        Assert.Equal(4.08, (x.Points[1] - x.Points[0]).Length, 9);
        Assert.Equal((int)Math.Floor((5 - 2 * c) / 0.12 + 1e-9) + 1, x.Count);
        Assert.Equal(1.0, x.Direction.Y, 9);
        Assert.Equal(3 - 0.05 + c + 0.00315, x.Points[0].Z, 9);
        // N2 por cima da N1.
        var y = r.Bars[1];
        Assert.Equal(5.08, (y.Points[1] - y.Points[0]).Length, 9);
        Assert.Equal(3 - 0.05 + c + 0.0063 + 0.0025, y.Points[0].Z, 9);
    }

    [Fact]
    public void Automatic_layers_follow_the_required_area()
    {
        // 2,5 cm²/m em x com h = 10 cm: φ6,3 c/12 (o mesmo de SlabDetailingTests); sem área, sem camada.
        var (bx, by, tx, ty) = ConcreteMemberDesigner.SlabLayers(Model(), 1, (2.5e-4, double.NaN, double.NaN, double.NaN));
        Assert.Equal(new SlabLayer(0.0063, 0.12), bx);
        Assert.Null(by);
        Assert.Null(tx);
        Assert.Null(ty);
    }
}
