using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Beams;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Força cortante pelo modelo I da ABNT NBR 6118:2023 (17.4.2.2), resolvida à mão, no mesmo roteiro de
/// R. C. Carvalho e J. R. Figueiredo Filho, <i>Cálculo e Detalhamento de Estruturas Usuais de Concreto Armado</i>,
/// 4ª ed., EdUFSCar, 2014, cap. 4 (VRd2, Vc e Asw/s).
/// </summary>
public class BeamShearTests
{
    private static readonly ConcreteDesignParameters C25 = new(25);

    [Fact]
    public void ModelIWithVerticalStirrups()
    {
        // 20 × 50, d = 45 cm, C25, CA-50, VSd = 150 kN.
        var r = BeamShear.ModelI(0.20, 0.45, 150, C25);
        // VRd2 = 0,27·(1 − 25/250)·(25 000/1,4)·0,20·0,45 = 390,5 kN.
        Assert.Equal(390.54, r.VRd2, 2);
        // fctd = 0,7·0,3·25^(2/3)/1,4 = 1,2825 MPa; Vc = 0,6·fctd·bw·d = 69,25 kN.
        Assert.Equal(69.25, r.Vc, 2);
        // Asw/s = (150 − 69,25)/(0,9·0,45·434 783) = 4,59 cm²/m.
        Assert.Equal(4.586e-4, r.AswPerS, 6);
        Assert.True(r.CrushingOk);
    }

    [Fact]
    public void LowShearGetsMinimumStirrups()
    {
        // ρsw,mín = 0,2·2,565/500 = 0,1026 % → 2,05 cm²/m em bw = 20 cm.
        var r = BeamShear.ModelI(0.20, 0.45, 50, C25);
        Assert.Equal(2.052e-4, r.AswPerSMin, 6);
        Assert.Equal(r.AswPerSMin, r.AswPerS);
    }

    [Fact]
    public void InclinedStirrupsNeedLessSteel()
    {
        var vertical = BeamShear.ModelI(0.20, 0.45, 200, C25).AswPerS;
        var at45 = BeamShear.ModelI(0.20, 0.45, 200, C25, alphaDeg: 45).AswPerS;
        Assert.Equal(vertical / Math.Sqrt(2), at45, 9); // sen 45° + cos 45° = √2
    }

    [Fact]
    public void FlagsDiagonalCrushing() =>
        Assert.False(BeamShear.ModelI(0.20, 0.45, 400, C25).CrushingOk);

    [Fact]
    public void Ca60StirrupStressCappedAt435MPa()
    {
        var ca50 = BeamShear.ModelI(0.20, 0.45, 150, C25, fywk: 500_000).AswPerS;
        var ca60 = BeamShear.ModelI(0.20, 0.45, 150, C25, fywk: 600_000).AswPerS;
        // 600/1,15 = 521,7 MPa, limitado a 435 MPa: quase o mesmo do CA-50 (434,8 MPa).
        Assert.Equal(ca50 * 434.7826 / 435, ca60, 9);
    }
}

/// <summary>Modelo II e decalagem aℓ (ABNT NBR 6118:2023, 17.4.2.3 e 17.4.2.2 c), resolvidos à mão.</summary>
public class BeamShearModelIITests
{
    private static readonly ConcreteDesignParameters C25 = new(25);

    [Fact]
    public void At45DegreesCrushingMatchesModelI() =>
        Assert.Equal(BeamShear.ModelI(0.20, 0.45, 150, C25).VRd2, BeamShear.ModelII(0.20, 0.45, 150, C25, 45).VRd2, 9);

    [Fact]
    public void VcDecreasesLinearlyWithShear()
    {
        // Vc1 = 69,25·(390,54 − 150)/(390,54 − 69,25) = 51,85 kN; Asw/s = (150 − 51,85)/(0,9·0,45·434 783) = 5,57 cm²/m.
        var r = BeamShear.ModelII(0.20, 0.45, 150, C25, 45);
        Assert.Equal(51.85, r.Vc, 2);
        Assert.Equal(5.574e-4, r.AswPerS, 6);
        Assert.Equal(69.25, BeamShear.ModelII(0.20, 0.45, 50, C25, 45).Vc, 2);
    }

    [Fact]
    public void At30DegreesStrutIsWeakerAndStirrupsLighter()
    {
        var r30 = BeamShear.ModelII(0.20, 0.45, 150, C25, 30);
        // VRd2 = 0,54·0,9·17 857·0,20·0,45·sen²30°·cotg 30° = 338,2 kN.
        Assert.Equal(338.2, r30.VRd2, 1);
        Assert.True(r30.AswPerS < BeamShear.ModelII(0.20, 0.45, 150, C25, 45).AswPerS);
        Assert.Throws<ArgumentOutOfRangeException>(() => BeamShear.ModelII(0.20, 0.45, 150, C25, 25));
    }

    [Fact]
    public void TensionChordShift()
    {
        // Modelo I, estribo a 90°: aℓ = 0,45·150/(2·(150 − 69,25)) = 0,418 m.
        Assert.Equal(0.418, BeamShear.Shift(0.45, 150, 69.25), 3);
        Assert.Equal(0.45, BeamShear.Shift(0.45, 60, 69.25), 9);           // VSd ≤ Vc: aℓ = d
        Assert.Equal(0.2 * 0.45, BeamShear.Shift(0.45, 1e9, 1, alphaDeg: 45), 6);     // estribo a 45°: mínimo 0,2·d
    }
}
