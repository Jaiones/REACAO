using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Walls;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Muro de arrimo em balanço em conta fechada: empuxo ativo de Rankine (W. J. M. Rankine, "On the stability of loose
/// earth", Phil. Trans. R. Soc., 1857) e equilíbrio de corpo rígido do muro por metro.
/// </summary>
public class RetainingWallTests
{
    [Fact]
    public void Cantilever_wall_stability_and_stem_steel()
    {
        // Fuste 3 m × 0,25, ponta 0,6, talão 1,4, base 0,4 (B = 2,25 m, Ht = 3,4 m); solo γ = 18, φ = 30° (Ka = 1/3),
        // μ = 0,5, σadm = 200 kPa, q = 10 kPa.
        var g = new RetainingWallGeometry(3, 0.25, 0.6, 1.4, 0.4);
        var r = RetainingWall.Check(g, new RetainingSoil(18, 30, 0.5, 200, 10), new ConcreteDesignParameters(25));
        Assert.Equal(1 / 3.0, r.Ka, 12);
        double pa = 18 * 3.4 * 3.4 / 6, pq = 10 * 3.4 / 3;
        var mo = pa * 3.4 / 3 + pq * 1.7;
        double ws = 25 * 0.25 * 3, wb = 25 * 2.25 * 0.4, we = 18 * 3 * 1.4;
        var mr = ws * 0.725 + wb * 1.125 + we * 1.55;
        var v = ws + wb + we;
        Assert.Equal(mr / mo, r.Overturning, 9);
        Assert.Equal(0.5 * v / (pa + pq), r.Sliding, 9);
        var e = 1.125 - (mr - mo) / v;
        Assert.True(Math.Abs(e) <= 2.25 / 6);
        Assert.Equal(v / 2.25 * (1 + 6 * Math.Abs(e) / 2.25), r.MaxPressure, 9);
        var md = 1.4 * (18 * 27 / 18.0 + 10 * 9 / 6.0);
        Assert.Equal(md, r.StemMd, 9);
        Assert.Equal(RectangularBeamFlexure.Design(1, 0.25, 0.205, 0.045, md, new ConcreteDesignParameters(25)).As, r.StemSteel, 12);
    }
}
