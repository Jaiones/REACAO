using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Slabs;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Momentos de dimensionamento de Wood e Armer (R. H. Wood, Concrete, v. 2, n. 2, 1968), em conta fechada pelas
/// regras do método: m* = m ± |mxy| e, quando uma direção troca de sinal, zera-se essa e a outra recebe mxy²/|m|.
/// </summary>
public class WoodArmerTests
{
    [Fact]
    public void WithoutTwistTheMomentsPassThrough()
    {
        Assert.Equal(new SlabDesignMoments(10, 5, 0, 0), WoodArmer.Moments(10, 5, 0));
        Assert.Equal(new SlabDesignMoments(0, 0, -10, -5), WoodArmer.Moments(-10, -5, 0));
    }

    [Fact]
    public void GeneralRules()
    {
        // mx = 10, my = 5, mxy = 3: inferior (13, 8); superior: mx − 3 = 7 > 0 → 0 e my − 9/10 = 4,1 > 0 → nada.
        Assert.Equal(new SlabDesignMoments(13, 8, 0, 0), WoodArmer.Moments(10, 5, 3));

        // mx = −2, my = 8, mxy = 4: inferior (2, 12); superior: my − 4 = 4 > 0 → 0 e mx − 16/8 = −4.
        Assert.Equal(new SlabDesignMoments(2, 12, -4, 0), WoodArmer.Moments(-2, 8, -4));

        // mx = −10, my = 4, mxy = 2: inferior mx + 2 < 0 → 0 e my + 4/10 = 4,4; superior ty > 0 → 0 e mx − 4/4 = −11.
        var m = WoodArmer.Moments(-10, 4, 2);
        Assert.Equal(0, m.BottomX);
        Assert.Equal(4.4, m.BottomY, 12);
        Assert.Equal(-11, m.TopX, 12);
        Assert.Equal(0, m.TopY);
    }

    [Fact]
    public void SteelPerMeterUsesOneMeterStrip()
    {
        // h = 12 cm, d = 9 cm, C25, md = 10 kN·m/m: igual à viga retangular de 1 m.
        var c25 = new ConcreteDesignParameters(25);
        var expected = Reacao.Codes.Concrete.Beams.RectangularBeamFlexure.Design(1.0, 0.12, 0.09, 0.03, 10, c25).AsRequired;
        Assert.Equal(expected, WoodArmer.SteelPerMeter(-10, 0.12, 0.09, c25), 12);
        Assert.Equal(0, WoodArmer.SteelPerMeter(0, 0.12, 0.09, c25));
    }
}
