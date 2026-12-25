using Reacao.Codes.Nbr;
using Reacao.Codes.Stability;

namespace Reacao.Codes.Tests;

/// <summary>
/// Sexta parte da v0.4: NBR 14762:2010 além da compressão (tração 9.6, flexão 9.8, flexão composta 9.9), faixas finitas
/// sob flexão, forças localizadas (NBR 8800:2024, 5.7) e barras de seção variável (Anexo G). Valores calculados à mão,
/// à parte, pelas expressões dos itens citados; as faixas finitas sob flexão são conferidas com k_ℓ da Tabela 12.
/// </summary>
public class ColdFormedAndLocalForcesTests
{
    private static readonly SteelGrade Mr250 = new(250e3, 400e3);
    private static readonly ISection W460 = new(0.450, 0.152, 0.0108, 0.0076, 0.404, 66.6e-4, 21370e-8, 634e-8, 21.79e-8, 950e-6, 1096e-6);

    /// <summary>
    /// Tração (9.6.2): A = 5 cm², A_n0 = 4,8 cm², A_n = 4,2 cm², C_t = 0,8 → min(113,6; 142,2; 81,45) = 81,45 kN.
    /// Área líquida com dois furos de 14,5 mm em chapa de 2 mm e uma diagonal s = 40, g = 50: 0,9·(5 − 0,58 + 0,16) = 4,122 cm².
    /// C_t de chapa com dois parafusos Ø 12 e g = 50: 0,5 + 1,25·0,24 = 0,80.
    /// </summary>
    [Fact]
    public void ColdFormedTension()
    {
        Assert.Equal(0.8 * 4.2e-4 * 400e3 / 1.65, Nbr14762Members.Tension(5e-4, 4.8e-4, 4.2e-4, 0.8, Mr250).Value, 9);
        Assert.Equal(4.122e-4, Nbr14762Members.NetArea(5e-4, 2, 0.0145, 0.002, (0.04, 0.05)), 12);
        Assert.Equal(0.80, Nbr14762Members.CtBoltedPlate(2, 0.012, 0.05), 12);
        Assert.Equal(0.87, Nbr14762Members.CtWeldedPlate(0.16, 0.1), 12);
        Assert.Equal(0.9, Nbr14762Members.CtProfile(0.01, 0.2), 12);
        Assert.Throws<ArgumentException>(() => Nbr14762Members.CtProfile(0.1, 0.15));
    }

    /// <summary>
    /// k_ℓ da Tabela 12, U enrijecido com η = 0,375 e μ = 0,1: a = 27,01 (b = 0), entre os valores da Tabela 13 para
    /// η = 0,3 e 0,4 (29,3 e 24,8). Faixas finitas sob flexão no U 200 × 75 × 20 × 2 (linha média): o mínimo local fica a
    /// menos de 5 % de k_ℓ·π²·E/(12·(1 − ν²))·(t/b_w)².
    /// </summary>
    [Fact]
    public void FlexuralLocalBuckling()
    {
        var kl = Nbr14762Members.LocalCoefficient(FlexuralLocalCase.LippedChannelOrZ, 0.375, 0.1);
        Assert.Equal(27.01, kl, 2);
        Assert.InRange(kl, 24.8, 29.3);
        Assert.Equal(Math.Pow(0.5, -1.843), Nbr14762Members.LocalCoefficient(FlexuralLocalCase.PlainChannelOrZ, 0.5), 12);

        var section = StripSection.LippedChannel(0.2, 0.075, 0.02, 0.002);
        var (bending, wc) = section.BendingAboutX();
        var sig = FiniteStrip.Signature(bending, 0.02, 3, points: 40);
        var table = kl * Math.PI * Math.PI * 200e6 / (12 * 0.91) * Math.Pow(0.002 / 0.2, 2);
        Assert.InRange(sig.Local!.CriticalStress / table, 0.95, 1.05);
        Assert.NotNull(sig.Distortional);
        var step = FiniteStrip.BendingMoments(section, 0.02, 3);
        Assert.Equal(sig.Distortional!.CriticalStress * wc, step.Value, 0);
    }

    /// <summary>Seção toda tracionada não flamba: a curva, resolvida em paralelo, devolve o erro da conta, não um AggregateException.</summary>
    [Fact]
    public void Curva_sem_flambagem_devolve_o_erro_da_conta()
    {
        var section = StripSection.LippedChannel(0.2, 0.075, 0.02, 0.002);
        var tension = section with { Stresses = section.Nodes.Select(_ => -1.0).ToArray() };
        Assert.Throws<InvalidOperationException>(() => FiniteStrip.Signature(tension, 0.02, 3));
    }

    /// <summary>
    /// Flexão pelo MSE (9.8.2): W = W_c = 46 cm³, M_ℓ = 12, M_e = 8, M_dist = 10 kN·m, f_y = 250 MPa.
    /// Escoamento: λp = 0,979, W_ef = W·(1 − 0,22/λp)/λp → 8,279 kN·m. FLT: λ0 = 1,199, χ_FLT = 0,666, λp = 0,799 →
    /// 6,318 kN·m. Distorcional: λ_dist = 1,072 → 7,749 kN·m. Governa a FLT.
    /// </summary>
    [Fact]
    public void ColdFormedFlexure()
    {
        var r = Nbr14762Members.Flexure(4.6e-5, 4.6e-5, 12, 8, 10, Mr250, moment: 6);
        Assert.Equal(6.318, r.Resistance, 3);
        Assert.Equal("FLT", r.Governing);
        Assert.Equal(8.279, r.Trail.Find("nbr14762.flexao.escoamento")!.Value, 3);
        Assert.Equal(7.749, r.Trail.Find("nbr14762.flexao.distorcional")!.Value, 3);
        Assert.True(r.Trail.Verdict!.Ok);

        // M_e de seção duplamente simétrica: C_b·r0·√(N_ey·N_ez); Z: metade; caixão: C_b·√(N_ey·G·J).
        var s = new CompressionSection(10e-4, 500e-8, 50e-8, 0.2e-8, 1e-9);
        var ney = Nbr8800Compression.Euler(200e6, 50e-8, 3);
        var nez = Nbr8800Compression.Torsional(s, Mr250, 3);
        Assert.Equal(s.R0 * Math.Sqrt(ney * nez), Nbr14762Members.ElasticLateralMoment(s, 3, 3, Mr250, LateralBucklingShape.Symmetric), 9);
        Assert.Equal(0.5 * s.R0 * Math.Sqrt(ney * nez), Nbr14762Members.ElasticLateralMoment(s, 3, 3, Mr250, LateralBucklingShape.PointSymmetricZ), 9);
        Assert.Equal(Math.Sqrt(ney * 77e6 * 0.2e-8), Nbr14762Members.ElasticLateralMoment(s, 3, 3, Mr250, LateralBucklingShape.Closed), 9);

        Assert.Equal(0.12, Nbr14762Members.DistortionalExemptionRatio(0.4, 100)!.Value, 12);
        Assert.Equal(0.075, Nbr14762Members.DistortionalExemptionRatio(1.0, 162.5)!.Value, 12);
    }

    /// <summary>
    /// Cortante (9.8.3): h = 192, t = 2 mm, h/t = 96 &gt; 1,4·√(E·k_v/f_y) = 88,5 → 0,905·E·k_v·t³/h/1,10 = 34,28 kN.
    /// Interação (9.8.4), momento de inércia efetivo (9.8.5), ligação de dois U (9.8.6) e flexão composta (9.9).
    /// </summary>
    [Fact]
    public void ColdFormedShearAndInteractions()
    {
        Assert.Equal(34.28, Nbr14762Members.Shear(0.192, 0.002, Mr250).Value, 2);
        Assert.Equal(0.6 * 0.6 + 0.5 * 0.5, Nbr14762Members.MomentShear(6, 10, 5, 10).Value, 12);
        Assert.Equal((0.6 * 0.8 + 0.9) / 1.3, Nbr14762Members.MomentShear(8, 10, 9, 10, stiffened: true).Value, 12);
        var l = Math.Sqrt(9.0 / 5);
        Assert.Equal(400e-8 * (1 - 0.22 / l) / l, Nbr14762Members.EffectiveInertia(400e-8, 9, 5), 15);
        Assert.Equal(Math.Min(2 * 0.2 * 5 / (0.03 * 3 * 4), 6.0 / 6), Nbr14762Members.BuiltUpMaxSpacing(0.2, 5, 0.03, 3 * 4, 6), 12);
        Assert.Equal(0.3 + 0.4 + 0.2, Nbr14762Members.Combined(30, 100, 4, 10, 1, 5).Value, 12);
    }

    /// <summary>
    /// Forças localizadas no W 460 × 52 (5.7): flexão local da mesa 6,25·t_f²·f_y/γ_a1 = 165,7 kN; escoamento local da
    /// alma com k = 21 mm e ℓ_n = 100 mm: 389,5 kN; enrugamento longe da extremidade: 407,1 kN; instabilidade por par
    /// de forças: 167,6 kN; flambagem lateral com ℓ = 3 m não ocorre ((h/t_w)/(ℓ/b_f) = 2,69 &gt; 2,30).
    /// </summary>
    [Fact]
    public void LocalForces()
    {
        Assert.Equal(165.68, Nbr8800LocalForces.FlangeBending(W460, Mr250, 0.1, 1).Value, 2);
        Assert.Equal(165.68 / 2, Nbr8800LocalForces.FlangeBending(W460, Mr250, 0.1, 0.05).Value, 2);
        Assert.Equal(389.5, Nbr8800LocalForces.WebYielding(W460, Mr250, 0.1, 1, 0.021).Value, 6);
        Assert.Equal(407.09, Nbr8800LocalForces.WebCrippling(W460, Mr250, 0.1, 1).Value, 2);
        Assert.Equal(167.63, Nbr8800LocalForces.WebCompressionBuckling(W460, Mr250, 1).Value, 2);
        Assert.Equal("5.7.5.3", Nbr8800LocalForces.WebSidesway(W460, Mr250, 3, true, true).Norm!.Item);
        var r = (0.404 / 0.0076) / (5 / 0.152);
        Assert.Equal(32 * 200e6 * Math.Pow(0.0076, 3) * 0.0108 / (1.1 * 0.404 * 0.404) * (0.94 + 0.37 * Math.Pow(r, 3)), Nbr8800LocalForces.WebSidesway(W460, Mr250, 5, true, true).Value, 6);
        Assert.True(Nbr8800LocalForces.Stiffener(W460, Mr250, 0.07, 0.008, atEnd: true, force: 200).Verdict!.Ok);
        Assert.False(Nbr8800LocalForces.Stiffener(W460, Mr250, 0.03, 0.008, atEnd: true).Verdict!.Ok); // b_s + t_w/2 < b_f/3
        Assert.Equal(Nbr8800Flexure.Shear(W460, Mr250).Resistance, Nbr8800LocalForces.PanelZone(W460, Mr250, 100).Value, 9);
    }

    /// <summary>
    /// Seção variável (Anexo G): soldado com altura de 400 a 700 mm, mesas 200 × 12,5, alma 6,3. Tração e compressão pela
    /// menor seção; flexão com os parâmetros da maior seção e o momento na seção verificada pela mesma tensão na mesa.
    /// </summary>
    [Fact]
    public void Tapered()
    {
        var small = Nbr8800Tapered.At(0.4, 0.7, 0.2, 0.0125, 0.0063, 0);
        var large = Nbr8800Tapered.At(0.4, 0.7, 0.2, 0.0125, 0.0063, 1);
        Assert.Equal(0.4, small.D, 12);
        Assert.Equal(small.Area * 250e3 / 1.1, Nbr8800Tapered.Tension(small, small.Area, 1, Mr250).Yield, 9);
        var c = Nbr8800Tapered.Compression(small, Mr250, 5000, 4000, 3);
        Assert.Equal(Nbr8800Compression.Euler(200e6, small.Iy, 3), c.Ne, 6);
        var mid = Nbr8800Tapered.At(0.4, 0.7, 0.2, 0.0125, 0.0063, 0.5);
        var f = Nbr8800Tapered.Flexure(large, mid, Mr250, 3);
        Assert.Equal(Nbr8800Flexure.Resistance(large, Mr250, 3).Resistance * mid.Wx / large.Wx, f.Resistance, 6);
    }
}
