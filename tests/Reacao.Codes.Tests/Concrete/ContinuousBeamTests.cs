using Reacao.Codes.Concrete.Beams;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>Correções da viga contínua (ABNT NBR 6118:2023, 14.6.6.1), em conta fechada.</summary>
public class ContinuousBeamTests
{
    [Fact]
    public void EndSupportByStiffness()
    {
        // Viga 20 × 50 de 6 m (I = 2,083e-3), pilares 20 × 40 de 3 m em cima e embaixo (I = 1,067e-3), Meng = 90 kN·m.
        var iv = 0.20 * Math.Pow(0.50, 3) / 12;
        var ip = 0.20 * Math.Pow(0.40, 3) / 12;
        var (rv, rp) = (iv / 6, ip / 1.5);
        var m = ContinuousBeam.EndSupport(90, iv, 6, ip, 3, ip, 3);
        Assert.Equal(90 * 2 * rp / (rv + 2 * rp), m.Beam, 9);
        Assert.Equal(90 * rp / (rv + 2 * rp), m.UpperColumn, 9);
        Assert.Equal(m.UpperColumn, m.LowerColumn, 12);
        Assert.Equal(m.Beam, m.UpperColumn + m.LowerColumn, 9); // equilíbrio do nó
        Assert.Equal(0, ContinuousBeam.EndSupport(90, iv, 6, ip, 3).UpperColumn); // cobertura: só o tramo inferior
    }

    [Fact]
    public void MinimumMomentsByFixedEnds()
    {
        Assert.Equal(60, ContinuousBeam.PositiveMoment(45, 60));
        Assert.Equal(90, ContinuousBeam.InteriorNegativeMoment(-70, -90, 0.80, 3.0));
        Assert.Equal(70, ContinuousBeam.InteriorNegativeMoment(-70, -90, 0.60, 3.0));
    }
}
