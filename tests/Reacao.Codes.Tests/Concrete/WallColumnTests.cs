using Reacao.Codes.Concrete.Columns;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>Pilares-parede (ABNT NBR 6118:2023, 15.9), em conta fechada pela Figura 15.4 e pela Figura 15.5.</summary>
public class WallColumnTests
{
    [Fact]
    public void EquivalentLengthFollowsFigure154()
    {
        // ℓ = 3 m, b = 1,5 m: β = 2.
        Assert.Equal(3.0, WallColumn.EquivalentLength(WallEdges.BothFree, 3, 1.5), 12);
        Assert.Equal(3 / (1 + 4.0 / 9), WallColumn.EquivalentLength(WallEdges.OneSupported, 3, 1.5), 12); // 2,077
        Assert.Equal(0.75, WallColumn.EquivalentLength(WallEdges.BothSupported, 3, 1.5), 12);              // ℓ/(2β)
        Assert.Equal(3 / 1.25, WallColumn.EquivalentLength(WallEdges.BothSupported, 3, 6), 12);            // β = 0,5
        Assert.Equal(0.8, WallColumn.EquivalentLength(WallEdges.OneClamped, 3, 0.4), 12);                  // β = 7,5: 2b
        Assert.Equal(0.3 * 6, WallColumn.EquivalentLength(WallEdges.OneSupported, 6, 0.5), 12);            // piso 0,3ℓ

        // λ = 3,46·0,75/0,15 = 17,3.
        Assert.Equal(17.3, WallColumn.Slenderness(WallEdges.BothSupported, 3, 1.5, 0.15), 9);
    }

    [Fact]
    public void StripsSplitNormalForceAndOutOfPlaneMoment()
    {
        // b = 2 m, h = 0,2 m: 3h = 0,6 m → 4 faixas de 0,5 m. Nd = 2000, Mxd = 400: nd(x) = 1000 + 600·x.
        // Faixa externa em x = 0,75: (1000 + 450)·0,5 = 725 kN; m1yd = 30 kN·m/m → Myd = 15 kN·m.
        var strips = WallColumn.Strips(2.0, 0.2, 2000, 400, 30);
        Assert.Equal(4, strips.Count);
        Assert.Equal(0.5, strips[0].Width, 12);
        Assert.Equal(725, strips[^1].Nd, 9);
        Assert.Equal(275, strips[0].Nd, 9);
        Assert.Equal(2000, strips.Sum(s => s.Nd), 9);
        Assert.Equal(15, strips[0].Myd, 12);
    }
}
