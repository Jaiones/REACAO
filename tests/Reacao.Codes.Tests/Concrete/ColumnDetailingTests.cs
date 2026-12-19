using Reacao.Codes.Concrete.Columns;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Limites de armadura e detalhamento de pilares (ABNT NBR 6118:2023, 17.3.5.3, 18.4.2 e 18.4.3) e excentricidade de
/// fluência (15.8.4), em conta fechada.
/// </summary>
public class ColumnDetailingTests
{
    [Fact]
    public void MinimumAndMaximumSteel()
    {
        // 20 × 40 cm: 0,004·Ac = 3,2 cm²; com Nd = 1500 kN, 0,15·1500/434 783 = 5,175 cm² governa.
        Assert.Equal(3.2e-4, ColumnDetailing.MinimumSteel(500, 0.08), 9);
        Assert.Equal(5.175e-4, ColumnDetailing.MinimumSteel(1500, 0.08), 7);
        Assert.Equal(6.4e-3, ColumnDetailing.MaximumSteel(0.08), 12);
    }

    [Fact]
    public void BarAndStirrupLimits()
    {
        Assert.Equal((0.010, 0.025), ColumnDetailing.LongitudinalDiameter(0.20));
        Assert.Equal(0.0228, ColumnDetailing.MinClearSpacing(0.016, 0.019), 12); // 1,2·19 mm
        Assert.Equal(0.40, ColumnDetailing.MaxAxisSpacing(0.25));
        Assert.Equal(0.30, ColumnDetailing.MaxAxisSpacing(0.15), 12);
        Assert.Equal(0.005, ColumnDetailing.MinStirrupDiameter(0.016));
        Assert.Equal(0.00625, ColumnDetailing.MinStirrupDiameter(0.025), 12);
        Assert.Equal(0.192, ColumnDetailing.MaxStirrupSpacing(0.20, 0.016), 12);     // 12·16 mm
        Assert.Equal(0.20, ColumnDetailing.MaxStirrupSpacing(0.25, 0.016, 250_000)); // 24·16 = 384 mm > 200 mm
    }

    [Fact]
    public void CreepEccentricityFollowsTheExponential()
    {
        // 40 × 20 cm, Ic = 0,4·0,2³/12 = 2,667e-4 m⁴, ℓe = 6 m: Ne = 10·25 GPa·2,667e-4/36 = 1851,9 kN;
        // Nsg = 300 kN, φ = 2: e^(600/1551,9) − 1 = 0,4720; ecc = (15/300 + 0,01)·0,4720 = 0,0283 m.
        var ecc = ColumnSecondOrder.CreepEccentricity(15, 300, 0.01, 2, 25e6, 0.40 * 0.20 * 0.20 * 0.20 / 12, 6);
        Assert.Equal(0.06 * (Math.Exp(2 * 300 / (25e6 * 0.40 * 0.008 / 12 * 10 / 36 - 300)) - 1), ecc, 12);
        Assert.Equal(0.0283, ecc, 4);
        Assert.Throws<ArgumentException>(() => ColumnSecondOrder.CreepEccentricity(15, 2000, 0.01, 2, 25e6, 2.6667e-4, 6));
    }
}
