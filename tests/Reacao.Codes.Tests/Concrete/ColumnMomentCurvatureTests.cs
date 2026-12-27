using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Columns;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Pilar-padrão acoplado ao diagrama M, N, 1/r (ABNT NBR 6118:2023, 15.3.1, 15.8.3.3.4 e 15.8.4): ponto B da Figura
/// 15.1, rigidez secante adimensional comparada com o κ aproximado de 15.8.3.3.3 e amplificação 1/(1 − Nd·ℓe²/(10·EI)).
/// </summary>
public class ColumnMomentCurvatureTests
{
    private static readonly ConcreteDesignParameters C25 = new(25);
    private const double Phi20 = 3.14159e-4;

    // 40 × 20 cm (h = 20 na direção da flexão), 4 φ 20 a 4 cm das faces.
    private static RectangularColumnSection Section() => new(0.40, 0.20,
        [new(-0.16, -0.06, Phi20), new(0.16, -0.06, Phi20), new(-0.16, 0.06, Phi20), new(0.16, 0.06, Phi20)], C25);

    [Fact]
    public void SecantPointIsMrdOverGammaF3()
    {
        var s = Section();
        var mRd = s.Resistance(700, Math.PI / 2)!.Value.Mx;
        var ei = s.SecantStiffness(700)!.Value;
        // Em B: M(κB) com Nd/1,1 e 1,10·fcd vale MRd/1,1, e κB = (MRd/1,1)/(EI)sec.
        Assert.Equal(mRd / 1.1, s.MomentAtCurvature(700 / 1.1, mRd / 1.1 / ei)!.Value, 1);
        Assert.Equal(0, s.MomentAtCurvature(300, 0)!.Value, 6);
    }

    [Fact]
    public void SecantStiffnessIsNearTheApproximateKappa()
    {
        // κsec = (EI)sec/(Ac·h²·fcd) contra κaprox = 32·(1 + 5·M/(h·Nd))·ν com M = MRd: mesma ordem (15.8.3.3.3 é a
        // aproximação de 15.3.1 para seção retangular).
        var s = Section();
        var (nd, fcd) = (700.0, 25_000 / 1.4);
        var mRd = s.Resistance(nd, Math.PI / 2)!.Value.Mx;
        var kSec = s.SecantStiffness(nd)!.Value / (0.08 * 0.04 * fcd);
        var nu = nd / (0.08 * fcd);
        var kApprox = 32 * (1 + 5 * mRd / (0.20 * nd)) * nu;
        Assert.InRange(kSec / kApprox, 0.6, 1.6);
    }

    [Fact]
    public void DiagramMethodAmplifiesAndRequiresCreepAbove90()
    {
        var s = Section();
        var ei = s.SecantStiffness(500)!.Value;
        // ℓe = 4 m: λ = 69,3 > λ1 = 35; M1d,A = M1d,mín = 500·0,021 = 10,5 kN·m.
        var r = ColumnSecondOrder.DesignWithDiagram(s, 4.0, 500, 0, 0);
        Assert.True(r.SecondOrderConsidered);
        Assert.Equal(10.5 / (1 - 500 * 16 / (10 * ei)), r.MdTotal, 6);

        // ℓe = 6 m: λ = 103,9 exige a fluência; Nd = 200 e ecc = 0,01 m: M1d,A = 200·0,021 + 200·0,01 = 6,2.
        Assert.Throws<ArgumentException>(() => ColumnSecondOrder.DesignWithDiagram(s, 6.0, 500, 0, 0));
        var withCreep = ColumnSecondOrder.DesignWithDiagram(s, 6.0, 200, 0, 0, creepEccentricity: 0.01);
        Assert.Equal(200 * 0.021 + 2, withCreep.M1dA, 9);
        Assert.Throws<ArgumentOutOfRangeException>(() => ColumnSecondOrder.DesignWithDiagram(s, 9.0, 200, 0, 0, 0.01));
    }

    [Fact]
    public void GeneralMethodAgreesWithTheCoupledStandardColumnAndAppliesGammaN1()
    {
        // λ = 100 (ℓe = 5,77 m), Nd = 200 kN, M1 = 6 kN·m nas duas pontas, ecc = 1 cm: o método geral (15.8.3.2) e o
        // pilar-padrão acoplado (15.8.3.3.4) são o mesmo modelo de seção, então ficam próximos (±25 %).
        var s = Section();
        var le = 100 * 0.20 / Math.Sqrt(12);
        var general = ColumnSecondOrder.GeneralMethod(s, le, 200, 6, 6, 0.01);
        var coupled = ColumnSecondOrder.DesignWithDiagram(s, le, 200, 6, 6, 0.01, alphaBIsOne: true);
        Assert.Equal(8.0, general.M1dA, 9);
        Assert.InRange(general.MdTotal / coupled.MdTotal, 0.75, 1.25);
        Assert.True(general.MdTotal > general.M1dA);

        // Curvatura reversa pouco acima de M1d,mín (4,2 kN·m): αb = 0,4 não deixa o total abaixo da envoltória mínima com 2ª ordem (15.3.2).
        Assert.True(ColumnSecondOrder.DesignWithDiagram(s, le, 200, 5, -5, 0.01).MdTotal
            >= ColumnSecondOrder.DesignWithDiagram(s, le, 200, 0, 0, 0.01).MdTotal - 1e-9);
        Assert.True(ColumnSecondOrder.GeneralMethod(s, le, 200, 5, -5, 0.01).MdTotal
            >= ColumnSecondOrder.GeneralMethod(s, le, 200, 0, 0, 0.01).MdTotal - 1e-9);

        // γn1 = 1 + (λ − 140)/140 (15.8.1): 1,25 em λ = 175.
        Assert.Equal(1.25, ColumnSecondOrder.GammaN1(175), 12);
        Assert.Equal(1.0, ColumnSecondOrder.GammaN1(120), 12);
        var slender = ColumnSecondOrder.GeneralMethod(s, 160 * 0.20 / Math.Sqrt(12), 100, 3, 3, 0.01);
        Assert.True(slender.MdTotal > slender.M1dA);

        // Carga alta demais para λ = 160: perde estabilidade.
        Assert.Throws<InvalidOperationException>(() => ColumnSecondOrder.GeneralMethod(s, 160 * 0.20 / Math.Sqrt(12), 900, 3, 3, 0.01));
        Assert.Throws<ArgumentException>(() => ColumnSecondOrder.GeneralMethod(s, le, 200, 6, 6));
    }
}
