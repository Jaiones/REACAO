using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Beams;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Torção em viga retangular cheia pela ABNT NBR 6118:2023 (17.5.1 e 17.7.2), resolvida à mão no roteiro de
/// R. C. Carvalho e J. R. Figueiredo Filho, <i>Cálculo e Detalhamento de Estruturas Usuais de Concreto Armado</i>,
/// 4ª ed., EdUFSCar, 2014, cap. 6.
/// </summary>
public class BeamTorsionTests
{
    private static readonly ConcreteDesignParameters C25 = new(25);

    [Fact]
    public void ThinSectionUsesCornerBarAxes()
    {
        // 20 × 50, c1 = 4 cm: A/u = 0,1/1,4 = 7,14 cm < 2·c1 → Ae = 12 × 42 cm, ue = 1,08 m.
        var r = BeamTorsion.Design(0.20, 0.50, 0.04, 15, C25);
        Assert.Equal(0.07143, r.He, 5);
        Assert.Equal(0.0504, r.Ae, 9);
        Assert.Equal(1.08, r.Ue, 9);
        // TRd2 = 0,5·0,9·17 857·0,0504·0,07143 = 28,93 kN·m.
        Assert.Equal(28.93, r.TRd2, 2);
        // A90/s = 15/(434 783·2·0,0504) = 3,42 cm²/m; Asl = 15·1,08/(2·0,0504·434 783) = 3,70 cm².
        Assert.Equal(3.4226e-4, r.A90PerS, 7);
        Assert.Equal(3.6965e-4, r.Asl, 7);
        Assert.True(r.CrushingOk);
    }

    [Fact]
    public void ThickSectionUsesAOverU()
    {
        // 30 × 60, c1 = 4 cm: he = A/u = 10 cm; Ae = 20 × 50 cm; ue = 1,4 m.
        var r = BeamTorsion.Design(0.30, 0.60, 0.04, 30, C25);
        Assert.Equal(0.10, r.He, 9);
        Assert.Equal(0.10, r.Ae, 9);
        Assert.Equal(1.4, r.Ue, 9);
    }

    [Fact]
    public void SmallTorsionGetsMinimumSteel()
    {
        // ρmín = 0,2·2,565/500 = 0,1026 %: longitudinal 0,1026 %·he·ue; estribo 0,1026 %·bw na soma dos ramos com a cortante.
        var r = BeamTorsion.Design(0.20, 0.50, 0.04, 0.5, C25);
        Assert.Equal(0.001026 * 0.20, BeamShear.ModelI(0.20, 0.45, 10, C25).Hoops(2, r.A90PerS), 6);
        // Cortante e torção calculadas acima da mínima: somam, sem a mínima no meio.
        var (v, t) = (BeamShear.ModelI(0.20, 0.45, 150, C25), BeamTorsion.Design(0.20, 0.50, 0.04, 15, C25));
        Assert.True(v.Required > v.AswPerSMin);
        Assert.Equal(v.AswPerS + 2 * t.A90PerS, v.Hoops(2, t.A90PerS), 12);
        Assert.Equal(0.001026 * r.He * r.Ue, r.Asl, 6);
    }

    [Fact]
    public void FlatterStrutsTradeStirrupsForBars()
    {
        var r45 = BeamTorsion.Design(0.30, 0.60, 0.04, 60, C25);
        var r30 = BeamTorsion.Design(0.30, 0.60, 0.04, 60, C25, thetaDeg: 30);
        Assert.Equal(r45.A90PerS / Math.Sqrt(3), r30.A90PerS, 9);  // cotg 30° = √3
        Assert.Equal(r45.Asl * Math.Sqrt(3), r30.Asl, 9);          // 1/tg 30° = √3
        Assert.Equal(r45.TRd2 * Math.Sin(Math.PI / 3), r30.TRd2, 6);
    }

    [Fact]
    public void ShearAndTorsionShareTheStrut()
    {
        var v = BeamShear.ModelI(0.20, 0.45, 150, C25);
        var t = BeamTorsion.Design(0.20, 0.50, 0.04, 15, C25);
        // 150/390,54 + 15/28,93 = 0,384 + 0,518 = 0,903 ≤ 1.
        Assert.Equal(0.903, BeamTorsion.StrutUtilization(150, v.VRd2, 15, t.TRd2), 3);
        Assert.False(BeamTorsion.Design(0.20, 0.50, 0.04, 40, C25).CrushingOk);
    }

    [Fact]
    public void TeeSectionSharesTorqueByStiffness()
    {
        // 17.5.1.4.2: bf = 80, hf = 10, bw = 20, h = 50 cm. Alma 0,2³·0,5 = 4,0e-3; cada aba 0,1³·0,3 = 3,0e-4;
        // Σ = 4,6e-3. TSd = 20 kN·m: alma 17,391 e abas 1,304 cada.
        var rects = BeamTorsion.TeeRectangles(0.80, 0.10, 0.20, 0.50);
        var shares = BeamTorsion.Share(20, rects);
        Assert.Equal(3, shares.Length);
        Assert.Equal(17.391, shares[0], 3);
        Assert.Equal(1.304, shares[1], 3);
        Assert.Equal(20, shares.Sum(), 9);
        Assert.Equal([20.0], BeamTorsion.Share(20, BeamTorsion.TeeRectangles(0.20, 0.10, 0.20, 0.50)));
    }
}
