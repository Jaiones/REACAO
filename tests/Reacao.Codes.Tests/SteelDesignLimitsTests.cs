using Reacao.Codes.Methods;
using Reacao.Codes.Nbr;

namespace Reacao.Codes.Tests;

/// <summary>
/// Segunda parte da v0.4 (limitações atacadas no PR #133): tração, flexocompressão, cantoneira simples, alma esbelta,
/// NBR 14762 (distorcional, MSE, seção assimétrica), viga mista (semicompacta, contínua, fôrma de aço, cisalhamento
/// da laje) e flambagem lateral da viga alveolar. Valores calculados à mão pelas expressões dos itens citados da
/// NBR 8800:2024 e da NBR 14762:2010; a viga do Pfeil é a do Problema 10.5.1 (8. ed., LTC, 2009).
/// </summary>
public class SteelDesignLimitsTests
{
    private static readonly SteelGrade Mr250 = new(250e3, 400e3);
    private static readonly BuiltUpSections.Angle L64 = BuiltUpSections.Angle.EqualLegs(0.064, 0.0063, 7.68e-4, 7.68e-4 * 0.0195 * 0.0195, 0.0183, 0.0124);
    private static readonly ISection W460 = new(0.450, 0.152, 0.0108, 0.0076, 0.404, 66.6e-4, 21370e-8, 634e-8, 21.79e-8, 950e-6, 1096e-6);

    /// <summary>
    /// 5.2.2: A_g = 7,68 cm², A_n = 6,5 cm², C_t = 1 − 1,83/10 = 0,817 (5.2.5-c, acima de A_c/A_g = 0,525):
    /// escoamento 7,68·25/1,10 = 174,5 kN; ruptura 0,817·6,5·40/1,35 = 157,4 kN.
    /// Chapa com soldas longitudinais (5.2.5-d), ℓ_c = 200, b = 100, t = 10 mm: 3·0,04/0,13·(1 − 0,025) = 0,900.
    /// Tubo (5.2.5-e), e_c/ℓ_c = 0,5: (1 + 0,5^3,2)^−10 = 0,356. Barra rosqueada Ø 16 (5.2.7): 0,75·2,011·40/1,35 = 44,7 kN.
    /// </summary>
    [Fact]
    public void Tension()
    {
        var ct = Nbr8800Tension.CtOpenSection(0.0183, 0.10, 0.064 * 0.0063, 7.68e-4);
        Assert.Equal(0.817, ct, 3);
        var r = Nbr8800Tension.Resistance(7.68e-4, 6.5e-4, ct, Mr250, force: 150);
        Assert.Equal(174.5, r.Yield, 1);
        Assert.Equal(0.817 * 6.5e-4 * 400e3 / 1.35, r.Rupture, 9);
        Assert.Equal(r.Rupture, r.Resistance);
        Assert.True(r.Trail.Verdict!.Ok);
        Assert.Equal(0.525, Nbr8800Tension.CtOpenSection(0.08, 0.10, 0.064 * 0.0063, 7.68e-4), 3); // mínimo A_c/A_g

        Assert.Equal(0.900, Nbr8800Tension.CtPlate(0.2, 0.1, 0.01), 3);
        Assert.Equal(0.356, Nbr8800Tension.CtTube(0.05, 0.10), 3);
        Assert.Equal(0.5, Nbr8800Tension.CtTransverseWelds(5e-4, 1e-3), 12);

        var rod = Nbr8800Tension.ThreadedRod(0.016, Mr250);
        Assert.Equal(0.75 * Math.PI * 0.016 * 0.016 / 4 * 400e3 / 1.35, rod.Resistance, 9);
        Assert.Equal("5.2.7 e 6.3.3.1", rod.Trail.Norm!.Item);

        // Chapa com pino (5.2.6.1): b = 120, t = 16, d_p = 40, a = 60 mm → b_ef = min(48; 40) = 40 mm.
        var pin = Nbr8800Tension.PinConnectedPlate(0.12, 0.016, 0.04, 0.06, Mr250);
        Assert.Equal(Math.Min(2 * 0.016 * 0.04 * 400e3 / 1.35, 0.6 * 2 * 0.016 * 0.08 * 400e3 / 1.35), pin.Rupture, 9);
        Assert.True(pin.Trail.Verdict!.Ok);
        Assert.False(Nbr8800Tension.PinConnectedPlate(0.12, 0.016, 0.04, 0.05, Mr250).Trail.Verdict!.Ok); // a < 1,33·b_ef
    }

    /// <summary>5.5.1.2: N/N_R = 0,25 → 0,25 + 8/9·0,5 = 0,694; N/N_R = 0,10 → 0,05 + 0,5 = 0,55.</summary>
    [Fact]
    public void CombinedInteraction()
    {
        var a = Nbr8800Combined.Interaction(100, 400, 50, 200, 25, 100);
        Assert.Equal(0.25 + 8.0 / 9.0 * 0.5, a.Value, 9);
        Assert.Equal("5.5.1.2-a", a.Norm!.Item); // sem o ")" da alínea: entre parênteses saía "(5.5.1.2-a))"
        var b = Nbr8800Combined.Interaction(40, 400, 100, 200);
        Assert.Equal(0.55, b.Value, 9);
        Assert.Equal("5.5.1.2-b", b.Norm!.Item);
        Assert.False(Nbr8800Combined.Interaction(300, 400, 100, 200).Verdict!.Ok);
    }

    /// <summary>
    /// Cantoneira simples L 64 × 6,3 de 1,5 m, treliça plana (5.3.5.4.2-a): L/r_x1 = 76,9 ≤ 80 →
    /// L_x1,eq = 72·1,95 + 0,75·150 = 252,9 cm; N_ex = π²·E·I_x1/L_eq² = 90,1 kN; λ0 = 1,460, χ = 0,410,
    /// N_c,Rd = 0,410·7,68·25/1,10 = 71,6 kN. Com b/t acima de 0,71·√(E/f_y), entra a flexo-torção (5.3.5.4.4).
    /// </summary>
    [Fact]
    public void SingleAngle()
    {
        var r = Nbr8800Compression.SingleAngle(L64, 1.5, Mr250);
        Assert.Equal(90.13, r.Ne, 2);
        Assert.Equal(71.56, r.Resistance, 2);
        Assert.Equal("5.3.5.4.2", r.Trail.Find("nbr8800.compressao.ne")!.Norm!.Item);

        // Treliça espacial (5.3.5.4.3), L/r > 75: L_eq = 45·r + L.
        var space = Nbr8800Compression.SingleAngle(L64, 2.0, Mr250, spaceTruss: true);
        Assert.Equal(Nbr8800Compression.Euler(200e6, L64.Iy, 45 * 0.0195 + 2.0), space.Ne, 6);

        // Cantoneira fina (100 × 4 mm, b/t = 25 > 20,1): a flexo-torção é calculada e não passa da flexão.
        var thin = BuiltUpSections.Angle.EqualLegs(0.100, 0.004, 7.84e-4, 7.84e-4 * 0.0313 * 0.0313, 0.0268, 0.0199);
        var t = Nbr8800Compression.SingleAngle(thin, 1.0, Mr250);
        Assert.NotNull(t.Trail.Find("nbr8800.compressao.neuz"));
        Assert.True(t.Ne <= Nbr8800Compression.Euler(200e6, thin.Iy, 72 * 0.0313 + 0.75));
        Assert.Throws<NotSupportedException>(() => Nbr8800Compression.SingleAngle(L64 with { HorizontalLeg = 0.12 }, 1.5, Mr250));
    }

    /// <summary>
    /// Alma esbelta (Anexo E): soldado 1238 × 300 × 19 × 6,3 mm, h/tw = 190,5 &gt; 5,70·√(E/f_y) = 161,2.
    /// a_r = 1200·6,3/(300·19) = 1,326; k_pg = 1 − 1,326/1597,9·(190,5 − 161,2) = 0,9757. Contido lateralmente,
    /// a mesa é compacta e governa a FLM no patamar: k_pg·f_y·W/γ_a1 = 1842 kN·m, abaixo do escoamento da mesa
    /// tracionada (1888 kN·m).
    /// </summary>
    [Fact]
    public void SlenderWebGirder()
    {
        var s = ISection.Welded3Plates(1.238, 0.3, 0.019, 0.0063);
        var r = Nbr8800Flexure.Resistance(s, Mr250, 0);
        Assert.Equal(0.9757, r.Trail.Find("nbr8800.flexao.kpg")!.Value, 4);
        Assert.Equal(1842.3, r.Resistance, 0);
        Assert.Equal("FLM", r.Governing);
        Assert.Equal("E.6", r.Trail.Norm!.Item);
        Assert.True(Nbr8800Flexure.Resistance(s, Mr250, 8).Resistance < r.Resistance);
        Assert.Throws<NotSupportedException>(() => Nbr8800Flexure.Resistance(ISection.Welded3Plates(1.6, 0.3, 0.019, 0.0050), Mr250, 0)); // h/tw = 312
    }

    /// <summary>
    /// NBR 14762, 9.7.3: A = 5 cm², N_dist = 100 kN → λ_dist = 1,118, χ_dist = (1 − 0,25/1,118^1,2)/1,118^1,2 = 0,6834,
    /// N_c,Rd = 0,6834·125/1,20 = 71,2 kN. Tabela 11 em (b_f/b_w = 0,9; b_w/t = 150): 0,0817 por interpolação dupla.
    /// MSE (9.7.2-b) e seção assimétrica (9.7.2.3) passam pela mesma compressão.
    /// </summary>
    [Fact]
    public void ColdFormedDistortionalMseAndAsymmetric()
    {
        Assert.Equal(71.19, Nbr14762.Distortional(5e-4, 100, Mr250).Value, 2);
        Assert.Equal(250e3 * 5e-4 / 1.2, Nbr14762.Distortional(5e-4, 1000, Mr250).Value, 9); // λ_dist ≤ 0,561
        Assert.Equal(0.12, Nbr14762.DistortionalExemptionRatio(1.0, 100)!.Value, 9);
        Assert.Equal(0.08167, Nbr14762.DistortionalExemptionRatio(0.9, 150)!.Value, 4);
        Assert.Null(Nbr14762.DistortionalExemptionRatio(2.5, 100));

        var section = BuiltUpSections.DoubleAngleT(L64, 0.0095);
        var mse = new EffectiveSectionData(0.43, 0.064, 0.0063);
        var r = Nbr14762.Compression(section, new UnbracedLengths(3, 3, 3), Mr250, mse: mse);
        var nl = 0.43 * Math.PI * Math.PI * 200e6 / (12 * 0.91 * Math.Pow(0.064 / 0.0063, 2)) * section.Area;
        var lp = Math.Sqrt(r.Chi * section.Area * 250e3 / nl);
        Assert.Equal(lp <= 0.776 ? section.Area : section.Area * (1 - 0.15 / Math.Pow(lp, 0.8)) / Math.Pow(lp, 0.8), r.EffectiveArea, 12);

        var asym = new CompressionSection(section.Area, section.Ix, section.Iy, section.J, 0, SectionSymmetry.None, 0.005, section.Y0);
        var a = Nbr14762.Compression(asym, new UnbracedLengths(3, 3, 3), Mr250);
        Assert.Equal("9.7.2.3", a.Trail.Find("nbr14762.compressao.ne")!.Norm!.Item);
        Assert.True(a.Ne <= Math.Min(Nbr8800Compression.Euler(200e6, section.Ix, 3), Nbr8800Compression.Euler(200e6, section.Iy, 3)));
    }

    /// <summary>
    /// Viga mista com alma semicompacta (L.6.3.1.2): soldado 600 × 200 × 12,5 × 5 mm (h/tw = 115), laje de 10 cm com
    /// b = 2,0 m, f_ck = 25 MPa, E_c = 24 GPa, interação completa. Seção homogeneizada sem concreto tracionado,
    /// calculada à parte: com α_E = 8,33, M_Rd = min(W_tr,i·f_yd; α_E·W_tr,s·0,85·f_cd) = 507,0 kN·m; com 3·α_E (fluência),
    /// 478,8 kN·m, que governa.
    /// </summary>
    [Fact]
    public void CompositeSemicompactWeb()
    {
        var s = ISection.Welded3Plates(0.6, 0.2, 0.0125, 0.005);
        var beam = new CompositeBeam(s, Mr250, new CompositeSlab(0.10, 25e3, 24e6), 8, 1.0, 1.0, new StudConnector(0.019, 415e3), 50, Shored: true);
        var r = Nbr8800CompositeBeam.Resistance(beam);
        Assert.Equal('e', r.Case);
        Assert.Equal(478.8, r.Resistance, 1);
        Assert.Equal("L.6.3.1.2", r.Trail.Norm!.Item);

        var unshored = Nbr8800CompositeBeam.UnshoredSemicompactStress(r, s, Mr250, 100, 300);
        Assert.Equal(100 / s.Wx + 300 / r.EffectiveModulus, unshored.Value, 6);
        Assert.Equal("L.6.3.2-c)", unshored.Norm!.Item);
    }

    /// <summary>
    /// Momento negativo (L.6.4) do W 460 × 52 com 10 cm² de CA-50 a 5 cm acima do perfil: T_ds = 10·50/1,15 = 434,8 kN;
    /// A_ac·f_yd = (A_a·f_yd + T_ds)/2 = 960,5 kN; LNP a 35,1 cm da mesa inferior; M_Rd⁻ = 335,3 kN·m (cálculo à parte
    /// com as chapas, sem os raios). Flambagem com distorção (L.6.5.7) com C_dist = 1,65: λ_dist = 0,732, χ = 0,799,
    /// M_dist,Rd = 268,0 kN·m. Larguras de viga contínua (L.6.2.2): 4/5, 7/10 e 1/4 da soma dos vãos.
    /// </summary>
    [Fact]
    public void CompositeContinuousBeam()
    {
        var neg = Nbr8800CompositeBeam.NegativeMoment(W460, Mr250, 10e-4, 500e3, 0.05, connectorForce: 500, moment: 250);
        Assert.Equal(335.3, neg.Value, 1);
        Assert.True(neg.Verdict!.Ok);
        Assert.False(Nbr8800CompositeBeam.NegativeMoment(W460, Mr250, 10e-4, 500e3, 0.05, connectorForce: 400).Verdict!.Ok); // ΣQ < T_ds

        var fld = Nbr8800CompositeBeam.DistortionalBuckling(neg, W460, Mr250, 1.65, moment: 250);
        Assert.Equal(268.0, fld.Value, 1);
        Assert.Equal("L.6.5.2 e L.6.5.7", fld.Norm!.Item);

        Assert.Equal(7.2, Nbr8800CompositeBeam.EquivalentSpan(Nbr8800CompositeBeam.ContinuousRegion.EndSpan, 9), 12);
        Assert.Equal(6.3, Nbr8800CompositeBeam.EquivalentSpan(Nbr8800CompositeBeam.ContinuousRegion.InteriorSpan, 9), 12);
        Assert.Equal(4.5, Nbr8800CompositeBeam.EquivalentSpan(Nbr8800CompositeBeam.ContinuousRegion.Support, 9, 9), 12);

        var semicontinuous = new CompositeBeam(W460, Mr250, new CompositeSlab(0.10, 20e3, 21.287e6), 9, 1.4, 1.4, new StudConnector(0.0159, 415e3), 31, false) { BetaVm = 0.85 };
        Assert.Equal(0.85 * Nbr8800CompositeBeam.Resistance(semicontinuous with { BetaVm = 1 }).Resistance, Nbr8800CompositeBeam.Resistance(semicontinuous).Resistance, 9);
    }

    /// <summary>
    /// Fôrma de aço (L.6.6 e L.8.2.1): R_g = 0,85 com dois conectores por nervura perpendicular, R_p = 0,60 com
    /// e_mh &lt; 50 mm; espaçamento máximo 915 mm e mínimo 4·d; limites de L.6.6.1.
    /// </summary>
    [Fact]
    public void CompositeSteelDeck()
    {
        Assert.Equal((0.85, 0.60), StudConnector.DeckFactors(SlabKind.DeckPerpendicular, 2, 0.03));
        Assert.Equal((0.70, 0.75), StudConnector.DeckFactors(SlabKind.DeckPerpendicular, 3, 0.06));
        Assert.Equal((0.85, 0.75), StudConnector.DeckFactors(SlabKind.DeckParallel, ribWidthOverHeight: 1.2));

        var (rg, rp) = StudConnector.DeckFactors(SlabKind.DeckPerpendicular, 1, 0.06);
        var slab = new CompositeSlab(0.08, 25e3, 24e6, FormHeight: 0.075, Kind: SlabKind.DeckPerpendicular);
        var beam = new CompositeBeam(W460, Mr250, slab, 9, 1.4, 1.4, new StudConnector(0.019, 415e3, rg, rp), 20, false);
        Assert.True(Nbr8800CompositeBeam.StudLayout(beam, 0.08).Verdict!.Ok); // 4·d = 7,6 cm
        Assert.False(Nbr8800CompositeBeam.StudLayout(beam, 1.0).Verdict!.Ok); // acima de 915 mm
        Assert.True(Nbr8800CompositeBeam.DeckLimits(beam, 0.15, 0.125).Verdict!.Ok);
        Assert.False(Nbr8800CompositeBeam.DeckLimits(beam, 0.15, 0.10).Verdict!.Ok); // projeção de 25 mm
        Assert.True(Nbr8800CompositeBeam.Resistance(beam).Resistance > 0);
    }

    /// <summary>
    /// Cisalhamento longitudinal (L.5.3.4) na viga do Pfeil 10.5.1, seções a-a, L_m = 4,5 m: v_Sd =
    /// (1513,6 − 0,85·14,29·0,0152·10³)/4,5 = 295,3 kN/m; com A_s/s = 5 cm²/m de CA-50, v_Rd = 0,6·0,2·1547/1,4 +
    /// 5·43,48 = 350,0 kN/m ≤ v_Rd,max = 571,4. Com 3,9 cm²/m não atende ao mínimo de 0,2 % (L.5.3.6).
    /// </summary>
    [Fact]
    public void SlabLongitudinalShear()
    {
        var beam = new CompositeBeam(W460, Mr250, new CompositeSlab(0.10, 20e3, 21.287e6), 9, 1.4, 1.4, new StudConnector(0.0159, 415e3), 31, false);
        var r = Nbr8800CompositeBeam.Resistance(beam);
        var surface = Nbr8800CompositeBeam.ShearSurface.SectionAA(0.10, 0.152);
        var ok = Nbr8800CompositeBeam.SlabLongitudinalShear(beam, r, surface, 4.5, 5e-4, 500e3);
        Assert.Equal(0.6 * 0.2 * 1547.29 / 1.4 + 5e-4 * 500e3 / 1.15, ok.Value, 1);
        Assert.Equal(295.35, ok.Verdict!.Utilization * ok.Value, 0);
        Assert.True(ok.Verdict.Ok);
        Assert.False(Nbr8800CompositeBeam.SlabLongitudinalShear(beam, r, surface, 4.5, 3.9e-4, 500e3).Verdict!.Ok);
    }

    /// <summary>
    /// Flambagem lateral da viga alveolar pela seção líquida (ADR 0053): contida, M_Rd = Z·f_y/γ_a1 = A_t·z·f_yd =
    /// 22,2·55,76·22,73 = 281,3 kN·m, igual à flexão global pelos tês do teste da primeira parte; com L_b = 4 m, menor.
    /// </summary>
    [Fact]
    public void CastellatedLateralTorsional()
    {
        var s = new CastellatedSection(0.60, 0.15, 0.01, 0.008, OpeningShape.Hexagonal, 0.40, 0.461, 0.23, 0.69);
        Assert.Equal(2 * s.TeeArea, s.NetSection().Area, 12);
        var braced = CastellatedBeam.LateralTorsional(s, Mr250, 0);
        Assert.Equal(s.TeeArea * s.LeverArm * 250e3 / 1.1, braced.Resistance, 6);
        Assert.True(CastellatedBeam.LateralTorsional(s, Mr250, 4).Resistance < braced.Resistance);
    }
}
