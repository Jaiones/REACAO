using Reacao.Codes.Methods;
using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;

namespace Reacao.Codes.Tests;

/// <summary>
/// Dimensionamento em aço da v0.4: barra composta comprimida (NBR 8800:2024 e NBR 14762:2010), flexão e cortante
/// (NBR 8800:2024, Anexo D e 5.4.3), viga mista (Anexo L) e viga alveolar (método próprio, ADR 0053).
/// Exemplos de Pfeil, W.; Pfeil, M. Estruturas de aço: dimensionamento prático, 8. ed., LTC, 2009 ("Pfeil");
/// os demais valores foram calculados à mão pelas expressões citadas em cada teste.
/// </summary>
public class SteelDesignTests
{
    private static readonly SteelGrade Mr250 = new(250e3, 400e3);

    /// <summary>Cantoneira L 64 × 64 × 6,3 (Pfeil, Tabela A6.4): A = 7,68 cm², r_x = 1,95 cm, r_min = 1,24 cm, x̄ = 1,83 cm.</summary>
    private static readonly BuiltUpSections.Angle L64 = BuiltUpSections.Angle.EqualLegs(0.064, 0.0063, 7.68e-4, 7.68e-4 * 0.0195 * 0.0195, 0.0183, 0.0124);

    /// <summary>W 460 × 52,0 (Pfeil, Tabela A6.8): d = 450, bf = 152, tf = 10,8, tw = 7,6, h = 404 mm.</summary>
    private static readonly ISection W460 = new(0.450, 0.152, 0.0108, 0.0076, 0.404, 66.6e-4, 21370e-8, 634e-8, 21.79e-8, 950e-6, 1096e-6);

    /// <summary>
    /// Pfeil, Problema 5.8.9a (p. 148-149): diagonal de 3 m com duas L 64 × 6,3 e chapas de 9,5 mm soldadas,
    /// MR250. O livro acha N_d,res = 101,3 kN com flambagem em x (λ0 = 1,74, χ de tabela). Pela 2024 sem
    /// arredondamento: N_ex = π²·E·2·I_x1/L² = 128,1 kN, λ0 = 1,731, χ = 0,877/λ0² = 0,2926, N_c,Rd = 102,1 kN;
    /// a flexo-torção (N_eyz = 290 kN) não governa. Presilhas a 0,75 m: ℓ/r_min = 60,5 ≤ 3/4·154 = 115 (5.3.6.1).
    /// </summary>
    [Fact]
    public void DoubleAngleMatchesPfeil589a()
    {
        var section = BuiltUpSections.DoubleAngleT(L64, 0.0095);
        var builtUp = new BuiltUpMember(BuiltUpKind.TwoAnglesT, BuiltUpConnection.WeldedOrPretensioned, 0.75, 0.0124, 3);
        var r = Nbr8800Compression.Resistance(section, new UnbracedLengths(3, 3, 3), Mr250, builtUp, axialForce: 90);

        Assert.Equal(128.1, r.Trail.Find("nbr8800.compressao.nex")!.Value, 1);
        Assert.Equal("flexão em x", r.Mode);
        Assert.Equal(102.1, r.Resistance, 1);
        Assert.InRange(r.Resistance / 101.3, 0.99, 1.02);
        Assert.Equal(section.Area, r.EffectiveArea, 12); // b/t = 10,2 abaixo de 0,45·√(E/fy) = 12,7
        Assert.True(r.BuiltUp!.Ok);
        Assert.Equal(0.75 * 300 / 1.95 * 0.0124, r.BuiltUp.MaxSpacing, 3);
        Assert.True(r.Trail.Verdict!.Ok);
        Assert.Equal("5.3.6.3-b)", r.Trail.Find("nbr8800.compressao.composta.nem")!.Norm!.Item);
    }

    /// <summary>
    /// Ne,m de 5.3.6.3-b) com ℓ/r_min = 60,5 &gt; 40 e K_i = 0,50: N_ey,m = N_ey·(L/r)0²/[(L/r)0² + (0,5·60,5)²],
    /// com (L/r)0 = L/r_y. Presilhas espaçadas demais (2 m) passam de 3/4·(L/r)0 e reprovam a barra composta.
    /// </summary>
    [Fact]
    public void BuiltUpModifiedSlendernessAndSpacingLimit()
    {
        var section = BuiltUpSections.DoubleAngleT(L64, 0.0095);
        var builtUp = new BuiltUpMember(BuiltUpKind.TwoAnglesT, BuiltUpConnection.WeldedOrPretensioned, 0.75, 0.0124, 3);
        var r = Nbr8800Compression.Resistance(section, new UnbracedLengths(3, 3, 3), Mr250, builtUp);
        var ney = Nbr8800Compression.Euler(Mr250.E, section.Iy, 3);
        var overall = 3 / section.Ry;
        var expected = ney * overall * overall / (overall * overall + Math.Pow(0.5 * 0.75 / 0.0124, 2));
        Assert.Equal(expected, r.Trail.Find("nbr8800.compressao.composta.nem")!.Value, 6);

        var loose = Nbr8800Compression.Resistance(section, new UnbracedLengths(3, 3, 3), Mr250, builtUp with { Spacing = 2.0 });
        Assert.False(loose.BuiltUp!.SpacingOk);
        Assert.False(loose.Trail.Find("nbr8800.compressao.composta.espacamento")!.Verdict!.Ok);

        // Parafusos só apertados (5.3.6.3-a) sempre reduzem, sem o patamar de 40.
        var snug = Nbr8800Compression.Resistance(section, new UnbracedLengths(3, 3, 3), Mr250, builtUp with { Connection = BuiltUpConnection.SnugBolts });
        Assert.Equal(ney * overall * overall / (overall * overall + Math.Pow(0.75 / 0.0124, 2)), snug.Trail.Find("nbr8800.compressao.composta.nem")!.Value, 6);
    }

    /// <summary>
    /// A mesma dupla cantoneira pela NBR 14762 (K = 1): N_ex = 128,1 kN, χ = 0,2926 e γ = 1,20 →
    /// N_c,Rd = 0,2926·15,36e-4·250e3/1,20 = 93,6 kN; b/t = 10,2 com k = 0,43 dá λp = 0,623 ≤ 0,673 (9.2.2.1),
    /// sem redução. Presilhas a 0,75 m: 60,5 &lt; ½·154 = 77 (9.7.5-a); a 1,0 m, 80,6 não atende.
    /// </summary>
    [Fact]
    public void ColdFormedDoubleAngle()
    {
        var section = BuiltUpSections.DoubleAngleT(L64, 0.0095);
        var spacers = new ColdFormedBuiltUp(ColdFormedBuiltUpKind.Spacers, 0.75, 0.0124);
        var r = Nbr14762.Compression(section, new UnbracedLengths(3, 3, 3), Mr250, spacers);
        Assert.Equal(0.2926, r.Chi, 4);
        Assert.Equal(0.2926 * 15.36e-4 * 250e3 / 1.20, r.Resistance, 0);
        Assert.Equal(section.Area, r.EffectiveArea, 12);
        Assert.True(r.SlendernessOk);
        Assert.True(r.BuiltUpOk);
        Assert.False(Nbr14762.Compression(section, new UnbracedLengths(3, 3, 3), Mr250, spacers with { Spacing = 1.0 }).BuiltUpOk);
        Assert.Equal("9.7.5-a)", r.Trail.Find("nbr14762.compressao.composta")!.Norm!.Item);

        var lacing = new ColdFormedBuiltUp(ColdFormedBuiltUpKind.Lacing, 1.0, 0.0124, LacingSlenderness: 150);
        Assert.False(Nbr14762.Compression(section, new UnbracedLengths(3, 3, 3), Mr250, lacing).BuiltUpOk); // travejamento ≥ 140
    }

    /// <summary>
    /// MLE (9.2.2.1): mesa AL de 100 × 2 mm sob σ = 250 MPa, k = 0,43: λp = 50/(0,95·√(0,43·200000/250)) = 2,838,
    /// b_ef = 100·(1 − 0,22/2,838)/2,838 = 32,5 mm. Tração (9.6.3): L/r = 300 no limite, perfil componente a 310 não.
    /// </summary>
    [Fact]
    public void ColdFormedEffectiveWidthAndTension()
    {
        var plate = new PlateElement("aba", 0.100, 0.002, PlateGroup.AL3);
        var lp = 50 / (0.95 * Math.Sqrt(0.43 * 200e6 / 250e3));
        Assert.Equal(0.100 * (1 - 0.22 / lp) / lp, Nbr14762.EffectiveWidth(plate, 250e3, Mr250), 9);
        Assert.Equal(0.0325, Nbr14762.EffectiveWidth(plate, 250e3, Mr250), 4);
        Assert.True(Nbr14762.TensionSlenderness(3, 0.01).Verdict!.Ok);
        Assert.False(Nbr14762.TensionSlenderness(3, 0.02, 3.1, 0.01).Verdict!.Ok);
    }

    /// <summary>
    /// W 460 × 52 travado (fase de construção do Pfeil, Problema 10.5.1, p. 293): M_Rd = Z_x·f_y/γ_a1 =
    /// 1096·25/1,10 = 249 kN·m. Com L_b = 3 m (Anexo D, FLT): λ = 97,2, λp = 49,8, λr = 147,9;
    /// M_Rd = [274 − (274 − 166,25)·(97,2 − 49,8)/(147,9 − 49,8)]/1,10 = 201,7 kN·m. C_b de carga uniforme = 1,136.
    /// </summary>
    [Fact]
    public void RolledBeamFlexureAndShear()
    {
        Assert.Equal(249.1, Nbr8800Flexure.Resistance(W460, Mr250, 0).Resistance, 1);
        var flt = Nbr8800Flexure.Resistance(W460, Mr250, 3);
        Assert.Equal("FLT", flt.Governing);
        Assert.Equal(201.7, flt.Resistance, 1);
        Assert.Equal(12.5 / 11, Nbr8800Flexure.Cb(1, 0.75, 1, 0.75), 9);

        // Cortante (5.4.3.1): h/tw = 53,2 ≤ 1,10·√(5,34·E/fy) = 71,9 → V_Rd = 0,6·0,45·0,0076·250e3/1,10 = 466 kN.
        Assert.Equal(0.6 * 0.45 * 0.0076 * 250e3 / 1.10, Nbr8800Flexure.Shear(W460, Mr250).Resistance, 6);
    }

    /// <summary>
    /// Pfeil, Problema 10.5.1 (p. 290-293): vigas a 2,8 m, vão 9 m, laje de 10 cm, f_ck = 20 MPa, W 460 × 52,
    /// interação completa. b = 2·min(9/8; 1,4) = 2,25 m; T_ad = 66,6·25/1,10 = 1513 kN &lt; C_cd = 2732 kN (caso a);
    /// a = 5,54 cm; M_Rd = 1513·(22,5 + 10 − 2,77) = 450 kN·m. Conector Ø 15,9 (f_u = 415 MPa, E_c = 21287 MPa):
    /// o livro (edição de 2008) usa 0,5·A_cs·√(f_ck·E_c)/γ_cs = 51,7 kN; na 2024 governa R_g·R_p·A_cs·f_u/γ_cs =
    /// 0,75·1,99·41,5/1,25 = 49,4 kN (L.8.2.1.1).
    /// </summary>
    [Fact]
    public void CompositeBeamMatchesPfeil1051()
    {
        var beam = new CompositeBeam(W460, Mr250, new CompositeSlab(0.10, 20e3, 21.287e6), 9, 1.4, 1.4, new StudConnector(0.0159, 415e3), 31, Shored: false);
        var r = Nbr8800CompositeBeam.Resistance(beam, moment: 306);
        Assert.Equal(2.25, r.EffectiveWidth, 9);
        Assert.Equal(49.4, r.StudResistance, 1);
        var concrete = r.Trail.Find("nbr8800.mista.qrd")!;
        Assert.Equal(51.8, 0.5 * beam.Stud.Area * Math.Sqrt(20e3 * 21.287e6) / 1.25, 1);
        Assert.Contains("ruptura do aço", concrete.Comment);
        Assert.Equal('a', r.Case);
        Assert.Equal(1.0, r.Interaction);
        Assert.Equal(450, r.Resistance, 0);
        Assert.True(r.Trail.Verdict!.Ok);
        Assert.Equal("L.6.3.1.1.1-a)", r.Trail.Norm!.Item);
        Assert.True(r.EffectiveInertia > W460.Ix && r.EffectiveInertiaLongTerm < r.EffectiveInertia);
    }

    /// <summary>
    /// Interação parcial (L.6.3.1.1.1-c) com 20 conectores: C_cd = 20·49,44 = 988,8 kN; C_ad = (1513,6 − 988,8)/2 =
    /// 262,4 kN, linha neutra na mesa (y_p = 7,6 mm); a = 3,62 cm; y_t = 17,76 cm a partir da base;
    /// M_Rd = 262,4·(0,45 − 0,1776 − 0,0038) + 988,8·(0,10 − 0,0181 + 0,45 − 0,1776) = 420,9 kN·m.
    /// Grau η_i = 988,8/1513,6 = 0,653; mínimo (L.6.3.1.1.2) com c_r = 306/420,9 = 0,727, não escorada:
    /// max(0,85·0,727²·0,338; 0,4·0,727) = 0,291. A 30 conectores, C_cd chega quase ao total e M_Rd se aproxima de 450.
    /// </summary>
    [Fact]
    public void CompositeBeamPartialInteraction()
    {
        var beam = new CompositeBeam(W460, Mr250, new CompositeSlab(0.10, 20e3, 21.287e6), 9, 1.4, 1.4, new StudConnector(0.0159, 415e3), 20, Shored: false);
        var r = Nbr8800CompositeBeam.Resistance(beam, moment: 306);
        Assert.Equal('c', r.Case);
        Assert.Equal(420.9, r.Resistance, 1);
        Assert.Equal(0.653, r.Interaction, 3);
        Assert.Equal(0.291, r.MinimumInteraction, 3);
        Assert.True(r.InteractionOk);

        var near = Nbr8800CompositeBeam.Resistance(beam with { StudsPerHalfSpan = 30 });
        Assert.InRange(near.Resistance, 440, 450);

        // Disposição: 8·10 cm = 80 cm máximo, 6·15,9 = 9,5 cm mínimo, Ø ≤ 2,5·10,8 = 27 mm.
        Assert.True(Nbr8800CompositeBeam.StudLayout(beam, 0.15).Verdict!.Ok);
        Assert.False(Nbr8800CompositeBeam.StudLayout(beam, 0.90).Verdict!.Ok);
        Assert.False(Nbr8800CompositeBeam.StudLayout(beam, 0.05).Verdict!.Ok);
    }

    /// <summary>
    /// Construção não escorada (L.6.3.2-b), Pfeil 10.5.1: M_Ga,S = (7,6 + 1,5)·9²/8 = 92,1 kN·m sobre W_a = 950 cm³;
    /// M_L,S = (5,0 + 8,4)·9²/8 = 135,7 kN·m sobre W_ef. A soma fica abaixo de f_y = 250 MPa.
    /// </summary>
    [Fact]
    public void UnshoredServiceStress()
    {
        var beam = new CompositeBeam(W460, Mr250, new CompositeSlab(0.10, 20e3, 21.287e6), 9, 1.4, 1.4, new StudConnector(0.0159, 415e3), 31, Shored: false);
        var r = Nbr8800CompositeBeam.Resistance(beam);
        var step = Nbr8800CompositeBeam.UnshoredServiceStress(r, W460, Mr250, 92.1, 135.7);
        Assert.Equal(92.1 / 950e-6 + 135.7 / r.EffectiveModulus, step.Value, 6);
        Assert.True(step.Verdict!.Ok);
        Assert.True(r.EffectiveModulus > W460.Wx);
    }

    /// <summary>
    /// Viga castelada hexagonal calculada à mão (ADR 0053): d_g = 600, b_f = 150, t_f = 10, t_w = 8 mm,
    /// h_o = 400, abertura de 461 com trecho reto a_0 = 230, passo 690 mm; M = 150 kN·m, V = 100 kN, MR250.
    /// Tê: A_t = 22,2 cm², centro a 21,2 mm da face, z = 557,6 mm; N_t/N_t,Rd = 0,533; cortante 0,458;
    /// Vierendeel 0,533 + 5,75/(38,89 cm³·227,3 MPa) = 1,184 (não atende); montante: V_h = 123,8 kN, razão 0,495;
    /// escora L_e = 0,5·√(229² + 400²) = 230,5 mm, λ0 = 1,123, χ = 0,590, razão 0,504.
    /// </summary>
    [Fact]
    public void CastellatedBeamHandCalculation()
    {
        var s = new CastellatedSection(0.60, 0.15, 0.01, 0.008, OpeningShape.Hexagonal, 0.40, 0.461, 0.23, 0.69);
        var r = CastellatedBeam.Check(s, Mr250, new OpeningForces(150, 100));
        Assert.Equal(0.5576, s.LeverArm, 4);
        Assert.Equal(3.8886e-5, CastellatedBeam.TeePlasticModulus(0.15, 0.01, 0.008, 0.09), 9);
        Assert.Equal(0.533, r.GlobalBending, 3);
        Assert.Equal(0.458, r.Shear, 3);
        Assert.Equal(1.184, r.Vierendeel, 3);
        Assert.Equal(0.495, r.WebPostShear, 3);
        Assert.Equal(0.504, r.WebPostBuckling, 3);
        Assert.False(r.Trail.Verdict!.Ok);
        Assert.Equal("F.2", r.Trail.Norm!.Item);
        Assert.All(r.Trail.All().SelectMany(t => t.Books), b => Assert.NotNull(b.Entry));

        // Celular: o trecho de Vierendeel vira 0,45·D (SCI P355).
        Assert.Equal(0.18, (s with { Shape = OpeningShape.Circular }).VierendeelLength, 12);
    }

    /// <summary>Todas as referências bibliográficas da trilha existem no registro único (bibliografia.json).</summary>
    [Fact]
    public void BibliographyRegisterIsComplete()
    {
        Assert.Contains(Bibliography.All, e => e.Id == "pfeil-2009");
        Assert.All(Bibliography.All, e => Assert.False(string.IsNullOrWhiteSpace(e.Title)));
        Assert.Null(Bibliography.Find("nao-existe"));
    }
}
