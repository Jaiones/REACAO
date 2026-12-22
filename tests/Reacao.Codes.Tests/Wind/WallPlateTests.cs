using Reacao.Codes.Nbr;

namespace Reacao.Codes.Tests.Wind;

/// <summary>
/// Muros e placas retangulares (7.1, Tabela 23 da ABNT NBR 6123:2023, p. 48): Cf a 90° e no oblíquo, com interpolação
/// linear em ℓ/ha e no afastamento do solo até 0,25·ha.
/// </summary>
public class WallPlateTests
{
    private static readonly Nbr6123Coefficients Code = Nbr6123.Edition2023.Coefficients;

    private static (double Cf, double Alpha, double E) At(IReadOnlyList<PlateForce> f, int i) =>
        (Math.Round(f[i].Cf, 9), Math.Round(f[i].AlphaDegrees, 9), Math.Round(f[i].EccentricityOverLength, 9));

    [Fact]
    public void TableCorners()
    {
        // ℓ/ha = 1, afastado do solo: 1,15 a 90° e 1,8 a 40° com e = 0,4·ℓ.
        var f = Code.WallOrPlate(3, 3, 1, false);
        Assert.Equal((1.15, 90, 0.5), At(f, 0));
        Assert.Equal((1.8, 40, 0.4), At(f, 1));
        // ℓ/ha = 10 no solo: 1,2 a 90° e 1,5 a 50° com e = 0,3·ℓ.
        f = Code.WallOrPlate(20, 2, 0, false);
        Assert.Equal((1.2, 90, 0.5), At(f, 0));
        Assert.Equal((1.5, 50, 0.3), At(f, 1));
    }

    [Fact]
    public void TwoDimensionalFlowHasOnlyThePerpendicularCase()
    {
        var free = Code.WallOrPlate(160, 2, 1, false); // ℓ/ha = 80 ≥ 60
        Assert.Equal((2.0, 90, 0.5), At(free, 0));
        Assert.Single(free);
        var plates = Code.WallOrPlate(20, 2, 0, true); // com placas, ℓ/ha = 10 já é bidimensional
        Assert.Equal((1.2, 90, 0.5), At(plates, 0));
        Assert.Single(plates);
    }

    [Fact]
    public void InterpolatesInRatioAndGap()
    {
        // ℓ/ha = 5,5 afastado: 90° (1,15 + 1,3)/2 = 1,225; oblíquo 1,7 a 45° com e = 0,35·ℓ.
        var f = Code.WallOrPlate(11, 2, 1, false);
        Assert.Equal((1.225, 90, 0.5), At(f, 0));
        Assert.Equal((1.7, 45, 0.35), At(f, 1));
        // ℓ/ha = 1 a 0,125·ha do solo: metade do caminho entre o solo e o afastado.
        f = Code.WallOrPlate(4, 4, 0.5, false);
        Assert.Equal(1.125, f[0].Cf, 9);
        Assert.Equal(1.65, f[1].Cf, 9);
        // ℓ/ha = 35 sem placas, afastado: 90° entre 1,3 e 2,0; o oblíquo fica o de ℓ/ha = 10.
        f = Code.WallOrPlate(70, 2, 1, false);
        Assert.Equal(1.65, f[0].Cf, 9);
        Assert.Equal((1.6, 50, 0.3), At(f, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => Code.WallOrPlate(1, 2, 0, false));
    }
}
