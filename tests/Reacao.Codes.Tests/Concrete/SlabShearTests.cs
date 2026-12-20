using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Slabs;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>Cortante em laje sem estribo, ABNT NBR 6118:2023, 19.4.1, em conta fechada.</summary>
public class SlabShearTests
{
    [Fact]
    public void VRd1ByHand()
    {
        // C25: fct,m = 0,3·25^(2/3) MPa; τRd = 0,25·0,7·fct,m/1,4; k = 1,6 − 0,10 = 1,5; ρ1 = 3 cm²/(100·10) = 0,003.
        var tauRd = 0.25 * 0.7 * 300 * Math.Pow(25, 2.0 / 3) / 1.4;
        var expected = tauRd * 1.5 * (1.2 + 40 * 0.003) * 1.0 * 0.10;
        var c = new ConcreteDesignParameters(25);
        Assert.Equal(expected, SlabShear.VRd1(1.0, 0.10, 3e-4, c), 9);
        Assert.Equal(expected / 1.5, SlabShear.VRd1(1.0, 0.10, 3e-4, c, halfBottomSteelReachesSupport: false), 9);
        // σcp soma 0,15·σcp·bw·d; ρ1 para em 0,02.
        Assert.Equal(expected + 0.15 * 1000 * 0.10, SlabShear.VRd1(1.0, 0.10, 3e-4, c, sigmaCp: 1000), 9);
        Assert.Equal(SlabShear.VRd1(1.0, 0.10, 2e-3, c), SlabShear.VRd1(1.0, 0.10, 5e-3, c), 9);
    }

    [Fact]
    public void TauRdStopsAtC60()
    {
        // fct,m de C60 = 2,12·ln(1 + 0,1·68) MPa (8.2.5); o γc é o da combinação.
        var tauRd = 0.25 * 0.7 * 2120 * Math.Log(7.8) / 1.4;
        Assert.Equal(tauRd * 1.5 * 1.2 * 0.10, SlabShear.VRd1(1.0, 0.10, 0, new ConcreteDesignParameters(80)), 9);
    }
}
