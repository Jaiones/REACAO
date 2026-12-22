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

        // Ponta e talão como balanços sob a pressão trapezoidal σ(x) = V/B + 12·V·e·(B/2 − x)/B³ (x da ponta), em conta
        // fechada: ∫(σ − 25·hb)(a − x) dx de 0 a a = 0,6 e ∫(γ·H + q + 25·hb − σ)(x − 0,85) dx de 0,85 a 2,25.
        double s0 = v / 2.25 + 12 * v * e * 1.125 / Math.Pow(2.25, 3), k = -12 * v * e / Math.Pow(2.25, 3);
        // σ = s0 + k·x; ∫0^a (s0 + k x − w)(a − x) dx = (s0 − w)a²/2 + k a³/6.
        var toe = 1.4 * ((s0 - 10) * 0.36 / 2 + k * 0.216 / 6);
        Assert.Equal(toe, r.ToeMd, 6);
        // ∫ de x0 a B de (p − s0 − k x)(x − x0) dx com L = B − x0: (p − s0 − k x0)L²/2 − k L³/3.
        double p0 = 18 * 3 + 10 + 10, x0 = 0.85, l = 1.4;
        var heel = 1.4 * ((p0 - s0 - k * x0) * l * l / 2 - k * l * l * l / 3);
        Assert.Equal(heel, r.HeelMd, 6);
        Assert.Equal(RectangularBeamFlexure.Design(1, 0.4, 0.355, 0.045, heel, new ConcreteDesignParameters(25)).As, r.HeelSteel, 12);

        // Cortante na face do fuste contra VRd1 sem estribos (19.4.1): fuste γf·(Ka·γ·H²/2 + Ka·q·H); ponta
        // ∫(σ − 25·hb) dx = (s0 − w)·a + k·a²/2; talão ∫(p − σ) dx = (p − s0 − k·x0)·L − k·L²/2.
        var c25 = new ConcreteDesignParameters(25);
        Assert.Equal(1.4 * (18 * 9 / 6.0 + 10 * 3 / 3.0), r.StemVd, 9);
        Assert.Equal(Reacao.Codes.Concrete.Slabs.SlabShear.VRd1(1, 0.205, r.StemSteel, c25), r.StemVRd1, 9);
        Assert.Equal(1.4 * ((s0 - 10) * 0.6 + k * 0.36 / 2), r.ToeVd, 6);
        Assert.Equal(1.4 * ((p0 - s0 - k * x0) * l - k * l * l / 2), r.HeelVd, 6);
        Assert.Equal(Reacao.Codes.Concrete.Slabs.SlabShear.VRd1(1, 0.355, r.HeelSteel, c25), r.HeelVRd1, 9);
        Assert.Equal(r.StemVd <= r.StemVRd1 && r.ToeVd <= r.ToeVRd1 && r.HeelVd <= r.HeelVRd1, r.ShearOk);
    }
}
