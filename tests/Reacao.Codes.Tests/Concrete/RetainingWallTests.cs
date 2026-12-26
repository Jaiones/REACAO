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
        // Com os 14 kN/m de sobrecarga sobre o talão (a 1,55 m da ponta) a excentricidade cai e a pressão também.
        Assert.True(((mr - mo) + 14 * 1.55) / (v + 14) > (mr - mo) / v);
        Assert.Equal(v / 2.25 * (1 + 6 * Math.Abs(e) / 2.25), r.MaxPressure, 9);
        var md = 1.4 * (18 * 27 / 18.0 + 10 * 9 / 6.0);
        Assert.Equal(md, r.StemMd, 9);
        Assert.Equal(RectangularBeamFlexure.Design(1, 0.25, 0.205, 0.045, md, new ConcreteDesignParameters(25)).As, r.StemSteel, 12);

        // Ponta: governa tudo majorado, com a sobrecarga sobre o talão. Pressão trapezoidal σ(x) = s0 + k·x (x da ponta), em
        // conta fechada: ∫(σ − w)(a − x) dx de 0 a a = 0,6 é (s0 − w)a²/2 + k·a³/6, com w = 1,4·25·hb.
        double n = 1.4 * (v + 14), en = 1.125 - 1.4 * (mr + 14 * 1.55 - mo) / n;
        Assert.True(en <= 2.25 / 6);
        double s0 = n / 2.25 + 12 * n * en * 1.125 / Math.Pow(2.25, 3), k = -12 * n * en / Math.Pow(2.25, 3);
        Assert.Equal((s0 - 14) * 0.36 / 2 + k * 0.216 / 6, r.ToeMd, 6);
        // Talão: governa o peso favorável (γg = 1) com a sobrecarga 1,4·q em cima: ∫(p − σ)(x − 0,85) dx em L = 1,4, com
        // p = 18·3 + 25·0,4 + 14 = 78, é (p − s0 − 0,85·k)L²/2 − k·L³/3.
        double nh = v + 1.4 * 14, eh = 1.125 - (mr + 1.4 * 14 * 1.55 - 1.4 * mo) / nh;
        Assert.True(eh <= 2.25 / 6);
        double h0 = nh / 2.25 + 12 * nh * eh * 1.125 / Math.Pow(2.25, 3), kh = -12 * nh * eh / Math.Pow(2.25, 3);
        var heel = (78 - h0 - 0.85 * kh) * 1.4 * 1.4 / 2 - kh * 1.4 * 1.4 * 1.4 / 3;
        Assert.Equal(heel, r.HeelMd, 6);
        Assert.Equal(RectangularBeamFlexure.Design(1, 0.4, 0.355, 0.045, r.HeelMd, new ConcreteDesignParameters(25)).As, r.HeelSteel, 12);

        // Cortante na face do fuste contra VRd1 sem estribos (19.4.1): fuste γf·(Ka·γ·H²/2 + Ka·q·H); ponta
        // ∫(σ − w) dx = (s0 − w)·a + k·a²/2; talão ∫(p − σ) dx = (p − s0 − k·x0)·L − k·L²/2, os dois com tudo majorado.
        var c25 = new ConcreteDesignParameters(25);
        Assert.Equal(1.4 * (18 * 9 / 6.0 + 10 * 3 / 3.0), r.StemVd, 9);
        Assert.Equal(Reacao.Codes.Concrete.Slabs.SlabShear.VRd1(1, 0.205, r.StemSteel, c25), r.StemVRd1, 9);
        Assert.Equal((s0 - 14) * 0.6 + k * 0.36 / 2, r.ToeVd, 6);
        Assert.Equal((1.4 * (64 + 10) - s0 - k * 0.85) * 1.4 - k * 1.4 * 1.4 / 2, r.HeelVd, 6);
        Assert.Equal(Reacao.Codes.Concrete.Slabs.SlabShear.VRd1(1, 0.355, r.HeelSteel, c25), r.HeelVRd1, 9);
        Assert.Equal(r.StemVd <= r.StemVRd1 && r.ToeVd <= r.ToeVRd1 && r.HeelVd <= r.HeelVRd1, r.ShearOk);
    }

    [Fact]
    public void Surcharge_over_a_long_heel_raises_the_base_pressure()
    {
        // Muro em L sem ponta, B = 4 m com talão de 3,7 m, fuste 3 × 0,30, base 0,40, solo γ = 18 e φ = 35°, q = 20 kPa: a
        // resultante fica do lado do talão, e a sobrecarga sobre ele aumenta a pressão máxima.
        var g = new RetainingWallGeometry(3, 0.30, 0, 3.7, 0.4);
        var r = RetainingWall.Check(g, new RetainingSoil(18, 35, 0.5, 200, 20), new ConcreteDesignParameters(25));
        var ka = Math.Pow(Math.Tan(27.5 * Math.PI / 180), 2);
        var mo = ka * (18 * Math.Pow(3.4, 3) / 6 + 20 * 3.4 * 3.4 / 2);
        double Pressure(double q)
        {
            double ws = 22.5, wb = 40, we = 18 * 3 * 3.7 + q * 3.7;
            var w = ws + wb + we;
            var e = 2 - (ws * 0.15 + wb * 2 + we * 2.15 - mo) / w;
            Assert.True(Math.Abs(e) <= 4 / 6.0);
            return w / 4 * (1 + 6 * Math.Abs(e) / 4);
        }

        Assert.Equal(Pressure(20), r.MaxPressure, 6);
        Assert.True(Pressure(20) > 1.1 * Pressure(0));
    }
}
