using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Foundations;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>Bloco com estacas em qualquer arranjo: no polígono regular volta ao modelo de Blévot já testado.</summary>
public class PileCapGeneralTests
{
    private static readonly ConcreteDesignParameters C = new(30);

    [Fact]
    public void FourPilesInSquareMatchBlevot()
    {
        // Quatro estacas a ±0,6 m, pilar 40 × 40, Nd = 2000 kN, d = 0,75 m. No Blévot, r = 0,6·√2 e c = ap·√2/4; cada lado
        // tem um tirante e a tração total numa direção é a de dois lados.
        (double, double)[] piles = [(0.6, 0.6), (-0.6, 0.6), (-0.6, -0.6), (0.6, -0.6)];
        var area = Math.PI * 0.4 * 0.4 / 4;
        var g = PileCapGeneral.Design(piles, [500, 500, 500, 500], 0.4, 0.4, 0.75, area, C);
        var b = PileCap.Design(4, 0.6 * Math.Sqrt(2), 0.4 * Math.Sqrt(2) / 4, 2000, 0.75, 0.16, area, C);
        Assert.All(g.TanTheta, t => Assert.Equal(b.TanTheta, t, 9));
        Assert.All(g.StressAtPile, s => Assert.Equal(b.StressAtPile, s, 6));
        Assert.Equal(b.StressAtColumn, g.StressAtColumn, 6);
        Assert.Equal(2 * b.TieForce, g.TieX, 9);
        Assert.Equal(2 * b.TieForce, g.TieY, 9);
    }

    [Fact]
    public void IrregularLayoutTakesTheWorseSide()
    {
        // Três estacas: duas à direita (x = 0,8) e uma à esquerda (x = −0,9), reações 400, 400 e 700 kN; d = 0,8, pilar 40 × 40.
        (double, double)[] piles = [(0.8, 0.5), (0.8, -0.5), (-0.9, 0)];
        var g = PileCapGeneral.Design(piles, [400, 400, 700], 0.4, 0.4, 0.8, 0.1, C);
        var right = 2 * 400 * (0.8 - 0.1) / 0.8;
        var left = 700 * (0.9 - 0.1) / 0.8;
        Assert.Equal(Math.Max(right, left), g.TieX, 9);
        Assert.Equal(400 * (0.5 - 0.1) / 0.8, g.TieY, 9);
        // Biela da estaca 1 parte de (0,1; 0,1): braço √(0,7² + 0,4²); a da estaca 3 de (−0,1; 0): braço 0,8.
        Assert.Equal(0.8 / Math.Sqrt(0.7 * 0.7 + 0.4 * 0.4), g.TanTheta[0], 9);
        Assert.Equal(1.0, g.TanTheta[2], 9);
        Assert.Throws<ArgumentException>(() => PileCapGeneral.Design(piles, [400, 400, -10], 0.4, 0.4, 0.8, 0.1, C));
    }
}
