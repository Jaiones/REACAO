using Reacao.Codes.Nbr;
using Reacao.Codes.Stability;

namespace Reacao.Codes.Tests;

/// <summary>
/// Sétima parte da v0.4: NBR 14762:2010 pelo método da largura efetiva na flexão (9.2.2 e 9.2.3), shear lag (9.4),
/// terças com painel (Anexo F) e vigas mistas de perfis formados a frio (Anexo G); conector em perfil U (NBR 8800,
/// L.8.2.2) e fadiga (NBR 8800, Anexo H). Valores calculados à mão, à parte, pelas expressões citadas.
/// </summary>
public class ColdFormedSpecialAndFatigueTests
{
    private static readonly SteelGrade Mr250 = new(250e3, 400e3);

    /// <summary>
    /// MLE na flexão, U enrijecido 200 × 75 × 20 × 2 (linha média): com 6 mm a seção é toda efetiva (W_ef = W bruto);
    /// com 2 mm, M_Rd pelo MLE fica a menos de 5 % do MSE com M_ℓ da Tabela 12 (10,64 contra 10,96 kN·m). Alma com
    /// ψ = −1: k = 4 + 2·2 + 2·8 = 24.
    /// </summary>
    [Fact]
    public void EffectiveWidthFlexure()
    {
        Assert.Equal(24, Nbr14762EffectiveWidth.WebCoefficient(-1), 12);
        var thick = Nbr14762EffectiveWidth.ChannelBending(0.2, 0.075, 0.02, 0.006, 250e3);
        Assert.Equal(Nbr14762EffectiveWidth.GrossModulus(0.2, 0.075, 0.02, 0.006), thick.Modulus, 12);

        var w = Nbr14762EffectiveWidth.GrossModulus(0.2, 0.075, 0.02, 0.002);
        var mle = Nbr14762EffectiveWidth.Flexure(0.2, 0.075, 0.02, 0.002, Mr250);
        var mse = Nbr14762Members.Flexure(w, w, Nbr14762Members.LocalMoment(27.01, 0.2, 0.002, w), null, null, Mr250);
        Assert.InRange(mle.Resistance / mse.Resistance, 0.95, 1.05);
        Assert.True(mle.Resistance < w * 250e3 / 1.1);

        var flt = Nbr14762EffectiveWidth.Flexure(0.2, 0.075, 0.02, 0.002, Mr250, lateralMoment: 8);
        Assert.Equal("FLT", flt.Governing);
        var lp = 100 / (0.95 * Math.Sqrt(4 * 200e6 / 250e3));
        Assert.Equal(0.2 * (1 - 0.22 / lp) / lp, Nbr14762EffectiveWidth.Width(0.2, 0.002, 4, 250e3), 12);
    }

    /// <summary>
    /// Shear lag (Tabela 7): L/b_f0 = 11 → 0,755; terça U 200 × 60 × 2 (Anexo F, biapoiada, 165 &lt; b_w ≤ 216 → R = 0,65)
    /// e Z 250 (R = 0,50); fora das condições, recusa.
    /// </summary>
    [Fact]
    public void ShearLagAndPurlin()
    {
        Assert.Equal(0.755, Nbr14762Special.ShearLagFactor(11, 1), 12);
        Assert.Equal(1.0, Nbr14762Special.ShearLagFactor(40, 1), 12);
        var u = Nbr14762Special.PurlinWithPanel(0.2, 0.06, 0.05, 0.002, 3e-5, PurlinShape.Channel, false, 6, Mr250);
        Assert.Equal(0.65 * 3e-5 * 250e3 / 1.1, u.Value, 9);
        Assert.Equal(0.5 * 4e-5 * 250e3 / 1.1, Nbr14762Special.PurlinWithPanel(0.25, 0.075, 0.065, 0.002, 4e-5, PurlinShape.Z, false, 6, Mr250).Value, 9);
        Assert.Throws<NotSupportedException>(() => Nbr14762Special.PurlinWithPanel(0.3, 0.075, 0.065, 0.002, 4e-5, PurlinShape.Z, false, 6, Mr250));
    }

    /// <summary>
    /// Viga mista de perfil formado a frio (Anexo G da 14762): I de dois U 250 × 85 × 3, laje 10 cm, f_ck 25; processo
    /// elástico com α_E e 3·α_E pela mesma seção homogeneizada da NBR 8800; alma com b_ef = b exigida. Conector em U
    /// laminado 75 × 40 (t_f = 7,5; t_w = 5; L = 150 mm): Q_Rd = 0,3·(7,5 + 2,5)·150·√(25·24 000)/1,25 = 278,9 kN.
    /// </summary>
    [Fact]
    public void ColdFormedComposite()
    {
        var steel = ISection.Welded3Plates(0.25, 0.17, 0.003, 0.006);
        var slab = new CompositeSlab(0.1, 25e3, 24e6);
        var r = Nbr14762Special.CompositePositive(steel, Mr250, 0.244, 0.003, slab, 1.5);
        Assert.True(r.Value > steel.Wx * 250e3 / 1.1);
        Assert.Throws<NotSupportedException>(() => Nbr14762Special.CompositePositive(steel, Mr250, 0.244, 0.0012, slab, 1.5));
        Assert.True(Nbr14762Special.NegativeDistortionalCheck(30e-4, 3000, Mr250).Verdict!.Ok);  // λ_dist = √(750/3000) = 0,50
        Assert.False(Nbr14762Special.NegativeDistortionalCheck(30e-4, 1000, Mr250).Verdict!.Ok); // 0,87

        Assert.Equal(278.85, Nbr8800CompositeBeam.ChannelConnector(0.0075, 0.005, 0.15, slab).Value, 2);
        Assert.False(Nbr8800CompositeBeam.ChannelConnector(0.003, 0.003, 0.15, slab, coldFormed: true).Verdict!.Ok);
    }

    /// <summary>
    /// Fadiga (Anexo H), N = 2·10⁶: A → (329·250·10⁸/N)^0,333 = 159,4 MPa, abaixo de σ_TH = 165 (vale 165; com 10⁶ ciclos, 200,8 MPa); E → 56,3 MPa; F → (11·10⁴·160·10¹⁰/N)^0,167 =
    /// 67,3 MPa. Penetração parcial com t_p = 20, 2a = 5, w = 6 mm: R_PJP = 0,752 → 67,1 MPa; par de filetes w = 6:
    /// R_FIL = 0,288 → 25,7 MPa. Área efetiva de parafuso M20 passo 2,5: 244,8 mm². Dispensas de H.6.5 e H.6.6.
    /// </summary>
    [Fact]
    public void Fatigue()
    {
        Assert.Equal(165, Nbr8800Fatigue.AllowableRange(FatigueCategory.A, 2e6) / 1000, 9); // 159,4 < σ_TH
        Assert.Equal(200.79, Nbr8800Fatigue.AllowableRange(FatigueCategory.A, 1e6) / 1000, 2);
        Assert.Equal(56.33, Nbr8800Fatigue.AllowableRange(FatigueCategory.E, 2e6) / 1000, 2);
        Assert.Equal(67.26, Nbr8800Fatigue.AllowableRange(FatigueCategory.F, 2e6) / 1000, 2);
        Assert.Equal(18, Nbr8800Fatigue.AllowableRange(FatigueCategory.EPrime, 1e12) / 1000, 9); // não cai abaixo de σ_TH
        Assert.Equal(67.06, Nbr8800Fatigue.PartialPenetrationRange(2e6, 0.02, 0.005, 0.006) / 1000, 2);
        Assert.Equal(25.70, Nbr8800Fatigue.FilletPairRange(2e6, 0.02, 0.006) / 1000, 2);
        Assert.Equal(244.79e-6, Nbr8800Fatigue.BoltEffectiveArea(0.02, 0.0025), 8);

        Assert.True(Nbr8800Fatigue.Check(150e3, FatigueCategory.A, 2e6, Mr250).Verdict!.Ok);
        Assert.False(Nbr8800Fatigue.Check(70e3, FatigueCategory.E, 2e6, Mr250).Verdict!.Ok);
        Assert.Equal("H.6.6", Nbr8800Fatigue.Check(300e3, FatigueCategory.E, 10000, Mr250).Norm!.Item);
        Assert.Equal("H.6.5", Nbr8800Fatigue.Check(20e3, FatigueCategory.E, 1e7, Mr250).Norm!.Item);
        Assert.False(Nbr8800Fatigue.Check(20e3, FatigueCategory.E, 1e7, Mr250, maxStress: 200e3).Verdict!.Ok); // acima de 0,66·f_y
    }
}
