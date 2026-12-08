using Reacao.Codes.Nbr;

namespace Reacao.Codes.Tests;

/// <summary>
/// Quarta parte da v0.4: alma esbelta de I monossimétrico e caixão (Anexo E), cantoneira de abas desiguais com
/// flexo-torção, cortante de todas as seções (5.4.3), torção (5.5.2), área líquida (5.2.4), enrijecedores (5.4.3.1.3),
/// FLT com M_cr de análise (D.2.1 e D.2.8-k), k_ℓ da Tabela 9 da NBR 14762, e viga mista com M_cr da distorção
/// (L.6.5.3 a L.6.5.6), flecha, treliça mista, laje alveolar e pré-laje. Valores calculados à mão, à parte, pelas
/// expressões citadas (NBR 8800:2024 e NBR 14762:2010), MR250, E = 200 GPa, γ_a1 = 1,10.
/// </summary>
public class SteelDesignRemainingTests
{
    private static readonly SteelGrade Mr250 = new(250e3, 400e3);
    private static readonly ISection W460 = new(0.450, 0.152, 0.0108, 0.0076, 0.404, 66.6e-4, 21370e-8, 634e-8, 21.79e-8, 950e-6, 1096e-6);

    /// <summary>
    /// I soldado monossimétrico de alma esbelta (E.6): d = 1300, mesas 350 × 20 (comprimida) e 250 × 16, alma 6,3 mm;
    /// h_c/t_w = 168,3 &gt; 161,2; k_pg = 0,9955. Contido: FLM 2215,9 e escoamento da mesa tracionada 1632,4 kN·m.
    /// Caixão 400 × 1000, mesas de 16 e almas de 5 mm (h/t_w = 193,6): k_pg = 0,9704, FLM de E.6.4 com k_c = 4 →
    /// 1700,2 kN·m.
    /// </summary>
    [Fact]
    public void SlenderWebMonoAndBox()
    {
        var mono = Nbr8800FlexureShapes.MonoSymmetricI(new MonoISection(1.3, 0.35, 0.02, 0.25, 0.016, 0.0063), Mr250, 0);
        Assert.Equal(0.9955, mono.Trail.Find("nbr8800.flexao.kpg")!.Value, 4);
        Assert.Equal(1632.41, mono.Resistance, 2);
        Assert.Equal("Escoamento da mesa tracionada", mono.Governing);
        Assert.Equal(2215.86, mono.States.Single(s => s.Name == "FLM").Resistance, 2);

        var box = Nbr8800FlexureShapes.Box(new BoxSection(0.4, 1.0, 0.016, 0.005, Tube: false), Mr250, 0);
        Assert.Equal(1700.19, box.Resistance, 2);
        Assert.Equal("FLM", box.Governing);
    }

    /// <summary>
    /// Cantoneira de abas desiguais 100 × 65 × 4 mm (b/t = 25 &gt; 0,71·√(E/f_y)), 1,2 m: as inércias principais somam as
    /// centrais (invariante) e a flexo-torção pela cúbica de 5.3.5.3 fica abaixo de N_e de cada modo isolado.
    /// </summary>
    [Fact]
    public void UnequalSingleAngleFlexuralTorsional()
    {
        var a = new BuiltUpSections.Angle(6.44e-4, 0, 0, 0.0154, 0.0337, (0.1 + 0.065 - 0.004) * Math.Pow(0.004, 3) / 3, 0.1, 0.065, 0.004, 0.0141);
        var (principal, _) = Nbr8800Compression.AnglePrincipal(a);
        var t = 0.004;
        var area = t * 0.1 + (0.065 - t) * t;
        var xc = (t * 0.1 * t / 2 + (0.065 - t) * t * (t + (0.065 - t) / 2)) / area;
        var yc = (t * 0.1 * 0.05 + (0.065 - t) * t * t / 2) / area;
        var ix = t * Math.Pow(0.1, 3) / 12 + t * 0.1 * Math.Pow(0.05 - yc, 2) + (0.065 - t) * Math.Pow(t, 3) / 12 + (0.065 - t) * t * Math.Pow(t / 2 - yc, 2);
        var iy = 0.1 * Math.Pow(t, 3) / 12 + t * 0.1 * Math.Pow(t / 2 - xc, 2) + t * Math.Pow(0.065 - t, 3) / 12 + (0.065 - t) * t * Math.Pow(t + (0.065 - t) / 2 - xc, 2);
        Assert.Equal(ix + iy, principal.Ix + principal.Iy, 12);

        var r = Nbr8800Compression.SingleAngle(a with { Iy = iy }, 1.2, Mr250);
        var ft = r.Trail.Find("nbr8800.compressao.neuz")!;
        Assert.Equal("5.3.5.4.4 e 5.3.5.3", ft.Norm!.Item);
        Assert.True(ft.Value < Nbr8800Compression.Euler(200e6, principal.Iy, 1.2));
        Assert.True(r.Ne <= ft.Value + 1e-9);
    }

    /// <summary>
    /// Cortante (5.4.3): tubo 200 × 100 × 6,4 (k_v = 5, h = 180,8 mm, A_w = 2·h·t) → 315,6 kN; T 200 × 150 × 10 × 8
    /// (k_v = 1,2, A_w = d·t_w) → 218,2 kN; W 460 × 52 em y (h = b_f/2, A_w = 2·b_f·t_f) → 447,7 kN; tubo circular
    /// 168,3 × 6,4 com L_v = 2 m: τ_cr = 0,60·f_y, V_Rd = 0,5·150·32,55/1,10 = 221,9 kN.
    /// </summary>
    [Fact]
    public void ShearAllSections()
    {
        Assert.Equal(0.6 * 2 * 0.1808 * 0.0064 * 250e3 / 1.1, Nbr8800Shear.Box(BoxSection.RectangularTube(0.1, 0.2, 0.0064), Mr250).Resistance, 6);
        Assert.Equal(218.18, Nbr8800Shear.Tee(new TeeSection(0.2, 0.15, 0.01, 0.008), Mr250).Resistance, 2);
        Assert.Equal(0.6 * 2 * 0.152 * 0.0108 * 250e3 / 1.1, Nbr8800Shear.MinorAxis(W460, Mr250).Resistance, 6);
        Assert.Equal(221.94, Nbr8800Shear.CircularTube(0.1683, 0.0064, 2, Mr250).Resistance, 2);
        var l64 = BuiltUpSections.Angle.EqualLegs(0.064, 0.0063, 7.68e-4, 7.68e-4 * 0.0195 * 0.0195, 0.0183, 0.0124);
        Assert.Equal("5.4.3.4", Nbr8800Shear.DoubleAngle(l64, Mr250).Trail.Norm!.Item);
    }

    /// <summary>
    /// Torção (5.5.2.1): tubo circular 168,3 × 6,4, L = 3 m → W_T = 263,5 cm³, T_Rd = 0,60·W_T·f_y/γ_a1 = 35,93 kN·m;
    /// tubo 200 × 100 × 6,4 → h/t = 28,25 ≤ 2,45·√(E/f_y), W_T = 230,9 cm³, T_Rd = 31,49 kN·m. Interação (5.5.2.2):
    /// T_Sd/T_Rd = 0,5 → 0,2 + 0,3 + (0,2 + 0,5)² = 0,99; abaixo de 0,20 volta a 5.5.1.
    /// </summary>
    [Fact]
    public void Torsion()
    {
        Assert.Equal(35.93, Nbr8800Torsion.CircularTube(0.1683, 0.0064, 3, Mr250).Value, 2);
        Assert.Equal(31.49, Nbr8800Torsion.RectangularTube(0.1, 0.2, 0.0064, Mr250).Value, 2);
        var i = Nbr8800Torsion.Interaction(20, 100, 30, 100, 20, 100, 10, 20);
        Assert.Equal(0.99, i.Value, 9);
        Assert.Equal("5.5.2.2", i.Norm!.Item);
        Assert.Equal("nbr8800.flexocompressao", Nbr8800Torsion.Interaction(20, 100, 30, 100, 20, 100, 1, 20).Id);
        var stress = Nbr8800Torsion.Stresses(200e3, 50e3, Mr250);
        Assert.Equal(200e3 / (250e3 / 1.1), stress.Value, 9);
    }

    /// <summary>
    /// Área líquida (5.2.4.1): chapa 200 × 10 com furos de 21,5 mm (largura 23,5 mm). Reta com 2 furos: 153,0 mm;
    /// zigue-zague com 3 furos e duas diagonais s = 50, g = 60: 200 − 70,5 + 2·50²/240 = 150,3 mm, que governa.
    /// </summary>
    [Fact]
    public void NetArea()
    {
        var dh = Nbr8800Tension.HoleWidth(0.0215);
        Assert.Equal(0.0235, dh, 12);
        var an = Nbr8800Tension.NetArea(0.2, 0.01, dh, (2, Array.Empty<(double, double)>()), (3, new[] { (0.05, 0.06), (0.05, 0.06) }));
        Assert.Equal((0.2 - 3 * 0.0235 + 2 * 0.05 * 0.05 / 0.24) * 0.01, an, 12);
    }

    /// <summary>
    /// Enrijecedores (5.4.3.1.3): a = 1,5 m, h = 1,2 m, t_w = 6,3 mm → j = 0,5, mínimo 1,875·10⁻⁷ m⁴; par de 100 × 8 →
    /// I = 0,008·206,3³/12 = 5,853·10⁻⁶ m⁴. FLT com M_cr = 300 kN·m de análise (D.2.1): λ_LT = 0,956, χ_FLT = 0,728,
    /// M_Rd = 181,3 kN·m.
    /// </summary>
    [Fact]
    public void StiffenersAndChiFlt()
    {
        var st = Nbr8800Flexure.Stiffeners(1.5, 1.2, 0.0063, 0.1, 0.008, pair: true, Mr250);
        Assert.Equal(5.8534e-6, st.Value, 9);
        Assert.True(st.Verdict!.Ok);
        Assert.False(Nbr8800Flexure.Stiffeners(1.5, 1.2, 0.0063, 0.2, 0.008, pair: true, Mr250).Verdict!.Ok); // b/t = 25

        var r = Nbr8800Flexure.Resistance(W460, Mr250, 3, criticalMoment: 300);
        Assert.Equal(181.27, r.States.Single(s => s.Name == "FLT").Resistance, 2);
        Assert.Equal("D.2.1", r.States.Single(s => s.Name == "FLT").Reference.Item);
    }

    /// <summary>NBR 14762, Tabela 9: U enrijecido com η = 0,5 → k_ℓ = 6,8 − 2,9 + 2,3 − 0,75 = 5,45; fora do intervalo recusa.</summary>
    [Fact]
    public void ColdFormedLocalCoefficient()
    {
        Assert.Equal(5.45, Nbr14762.LocalCoefficient(LocalBucklingCase.LippedChannelZOrHat, 0.5, 0.2), 9);
        Assert.Equal(4.0 + 3.4 + 21.8 - 174.3 + 319.9 - 237.6 + 63.6, Nbr14762.LocalCoefficient(LocalBucklingCase.PlainChannelOrZ, 1.0), 9);
        Assert.Throws<ArgumentOutOfRangeException>(() => Nbr14762.LocalCoefficient(LocalBucklingCase.Rack, 0.5, 0.2, 0.5));
    }

    /// <summary>
    /// Distorção com M_cr do mecanismo U invertido (L.6.5.3 a L.6.5.6): W 460 × 52, L = 9 m, vigas a 2,8 m, laje de 10 cm
    /// com (EI)₂ = 21,287·10⁶·0,1³/12 = 1774 kN·m²/m, viga interna (α = 3), 10 cm² de armadura a 5 cm, C_dist = 1,65:
    /// k1 = 1900,6, k2 = 54,9, k_r = 53,4, η_b = 53,6, n = 2, κ_g = 1,112, M_cr = 775,7 kN·m. M_Rk⁻ (γ = 1) = 372,0 kN·m,
    /// λ_dist = 0,693, χ = 0,818, M_dist,Rd = 0,818·335,3 = 274,3 kN·m.
    /// </summary>
    [Fact]
    public void CompositeDistortionalByMcr()
    {
        var mcr = Nbr8800CompositeBeam.CriticalDistortionalMoment(W460, Mr250, 9, 2.8, 21.287e6 * 0.001 / 12, interior: true, 10e-4, 0.05, 1.65);
        Assert.Equal(775.66, mcr.Value, 2);
        var rd = Nbr8800CompositeBeam.NegativeMoment(W460, Mr250, 10e-4, 500e3, 0.05, 500);
        var rk = Nbr8800CompositeBeam.NegativeMoment(W460, Mr250, 10e-4, 500e3, 0.05, 500, characteristic: true);
        Assert.Equal(372.03, rk.Value, 2);
        var fld = Nbr8800CompositeBeam.DistortionalBuckling(rd, rk, mcr, moment: 250);
        Assert.Equal(274.33, fld.Value, 2);
        Assert.True(fld.Verdict!.Ok);
    }

    /// <summary>
    /// Flecha (L.5.2.3) da viga do Pfeil 10.5.1 não escorada: 9,1 kN/m no perfil isolado, 5,0 kN/m de curta duração com
    /// I_ef e 3,4 kN/m de longa duração com I_ef,ℓ; δ = 5·L⁴/(384·E)·Σ w/I, limite L/350 = 25,7 mm.
    /// Treliça mista (L.6.3.1.1.1-d): banzo de 20 cm² a 80 cm da face da laje, f_ck 20, b = 2,25 m → T_ad = 454,5 kN,
    /// a = 1,66 cm, M_Rd = 359,9 kN·m; I_tm = 1,058·10⁻³ m⁴, I_ef = I_tm − 0,15·I_trel.
    /// </summary>
    [Fact]
    public void CompositeDeflectionAndTruss()
    {
        var slab = new CompositeSlab(0.10, 20e3, 21.287e6);
        var beam = new CompositeBeam(W460, Mr250, slab, 9, 1.4, 1.4, new StudConnector(0.0159, 415e3), 31, false);
        var r = Nbr8800CompositeBeam.Resistance(beam);
        var d = Nbr8800CompositeBeam.Deflection(beam, r, 9.1, 5.0, 3.4);
        var expected = 5 * Math.Pow(9, 4) / (384 * 200e6) * (9.1 / W460.Ix + 5.0 / r.EffectiveInertia + 3.4 / r.EffectiveInertiaLongTerm);
        Assert.Equal(expected, d.Value, 12);
        Assert.Equal(expected / (9.0 / 350), d.Verdict!.Utilization, 9);

        var truss = Nbr8800CompositeBeam.CompositeTruss(slab, 2.25, Mr250, 20e-4, 18e-4, 0.8, 600, 1e-3, moment: 300);
        Assert.Equal(359.86, truss.Value, 2);
        Assert.True(truss.Verdict!.Ok);
        Assert.Equal(1.0582e-3 - 0.15e-3, truss.Find("nbr8800.mista.trelica.ief")!.Value, 7);
        Assert.False(Nbr8800CompositeBeam.CompositeTruss(slab, 2.25, Mr250, 20e-4, 14e-4, 0.8, 600, 1e-3).Verdict!.Ok); // 14·40/1,35 = 414,8 < 454,5
    }

    /// <summary>Laje alveolar (L.6.8), pré-laje (L.6.7), fôrma com dois pinos por nervura (L.6.6.1-c) e R_g da alveolar.</summary>
    [Fact]
    public void SlabProvisions()
    {
        Assert.Equal((0.90, 0.75), StudConnector.DeckFactors(SlabKind.HollowCore));
        Assert.True(Nbr8800CompositeBeam.HollowCoreLimits(0.2, 0.05, 0.1, 0.1, 0.7, 0.6, 0.019, 0.125, 0.2, 0.08, doubleRow: false).Verdict!.Ok);
        Assert.False(Nbr8800CompositeBeam.HollowCoreLimits(0.2, 0.05, 0.1, 0.1, 0.7, 0.6, 0.019, 0.125, 0.2, 0.08, doubleRow: false, builtUpBeam: true).Verdict!.Ok);

        var plank = new CompositeSlab(0.08, 25e3, 24e6, FormHeight: 0.05, Kind: SlabKind.PrecastPlank);
        var beam = new CompositeBeam(W460, Mr250, plank, 9, 1.4, 1.4, new StudConnector(0.019, 415e3), 20, false);
        Assert.True(Nbr8800CompositeBeam.PrecastPlankLimits(beam, studHeadAboveRebar: true).Verdict!.Ok); // b_f = 152 ≥ 140
        var deck = beam with { Slab = new CompositeSlab(0.08, 25e3, 24e6, FormHeight: 0.075, Kind: SlabKind.DeckPerpendicular) };
        Assert.False(Nbr8800CompositeBeam.DeckLimits(deck, 0.10, 0.125, studsPerRib: 2).Verdict!.Ok); // precisa de 50 + 4·19 = 126 mm
    }
}
