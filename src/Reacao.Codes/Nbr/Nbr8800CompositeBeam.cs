using Reacao.Codes.Trail;
using static Reacao.Codes.Nbr.Nbr8800Compression;

namespace Reacao.Codes.Nbr;

/// <summary>Tipo de laje da viga mista.</summary>
public enum SlabKind
{
    /// <summary>Laje maciça moldada no local (ou com pré-laje).</summary>
    Solid,

    /// <summary>Fôrma de aço incorporada com nervuras perpendiculares ao perfil: o concreto abaixo do topo da fôrma é desprezado (L.6.6.2).</summary>
    DeckPerpendicular,

    /// <summary>Fôrma de aço incorporada com nervuras paralelas ao perfil; o concreto das nervuras é desprezado, a favor da segurança (L.6.6.3).</summary>
    DeckParallel,

    /// <summary>Laje alveolar pré-moldada (L.6.8): t_c é a altura total com o capeamento; R_g = 0,90 (L.8.2.1.2-b).</summary>
    HollowCore,

    /// <summary>Laje moldada sobre pré-laje (L.6.7): t_c acima da pré-laje e h_F a espessura da pré-laje.</summary>
    PrecastPlank,
}

/// <summary>Laje de concreto da viga mista (kN e m).</summary>
/// <param name="Thickness">Espessura tc: total na laje maciça; acima da fôrma ou da pré-laje nos demais casos.</param>
/// <param name="Fck">Resistência característica à compressão (kN/m²).</param>
/// <param name="Ec">Módulo de elasticidade do concreto (kN/m²), conforme a ABNT NBR 6118.</param>
/// <param name="FormHeight">Altura da fôrma de aço ou espessura da pré-laje, hF (0 na laje maciça).</param>
/// <param name="Kind">Tipo de laje.</param>
/// <param name="Density">Massa específica do concreto ρ_c (kg/m³), para η do cisalhamento longitudinal (L.5.3.4).</param>
public sealed record CompositeSlab(double Thickness, double Fck, double Ec, double FormHeight = 0, SlabKind Kind = SlabKind.Solid, double Density = 2400)
{
    /// <summary>Verdadeiro com fôrma de aço incorporada.</summary>
    public bool HasDeck => Kind is SlabKind.DeckPerpendicular or SlabKind.DeckParallel;

    /// <summary>ηc = (40/fck)^(1/3) ≤ 1, com fck em MPa (L.5.3.4).</summary>
    public double EtaC => Math.Min(1.0, Math.Pow(40.0 / (Fck / 1000.0), 1.0 / 3.0));
}

/// <summary>Conector tipo pino com cabeça (L.8.2.1).</summary>
/// <param name="Diameter">Diâmetro do fuste (m).</param>
/// <param name="Fu">Resistência à ruptura do aço do conector (kN/m²).</param>
/// <param name="Rg">Coeficiente de grupo (L.8.2.1.2); 1,0 para conectores soldados direto no perfil.</param>
/// <param name="Rp">Coeficiente de posição (L.8.2.1.3); 0,75 para conectores soldados direto no perfil.</param>
public sealed record StudConnector(double Diameter, double Fu, double Rg = 1.0, double Rp = 0.75)
{
    /// <summary>γcs para combinações normais, especiais ou de construção (L.8.2.1.1).</summary>
    public const double GammaCs = 1.25;

    /// <summary>Área do fuste.</summary>
    public double Area => Math.PI * Diameter * Diameter / 4;

    /// <summary>
    /// R_g e R_p para conectores em laje com fôrma de aço (L.8.2.1.2 e L.8.2.1.3). Nervuras perpendiculares: R_g = 1,00
    /// com um conector por nervura, 0,85 com dois e 0,70 com três ou mais; R_p = 0,75 com e_mh ≥ 50 mm e 0,60 abaixo.
    /// Nervuras paralelas: R_g = 1,00 com b_F/h_F ≥ 1,5 e 0,85 abaixo; R_p = 0,75.
    /// </summary>
    /// <param name="kind">Tipo de laje.</param>
    /// <param name="studsPerRib">Conectores por nervura (perpendicular).</param>
    /// <param name="emh">e_mh, da borda do fuste à alma da nervura, a meia altura (m) (perpendicular).</param>
    /// <param name="ribWidthOverHeight">b_F/h_F (paralela).</param>
    public static (double Rg, double Rp) DeckFactors(SlabKind kind, int studsPerRib = 1, double emh = 0.05, double ribWidthOverHeight = 1.5) => kind switch
    {
        SlabKind.Solid or SlabKind.PrecastPlank => (1.0, 0.75),
        SlabKind.HollowCore => (0.90, 0.75),
        SlabKind.DeckPerpendicular => (studsPerRib <= 1 ? 1.0 : studsPerRib == 2 ? 0.85 : 0.70, emh >= 0.05 - 1e-9 ? 0.75 : 0.60),
        _ => (ribWidthOverHeight >= 1.5 ? 1.0 : 0.85, 0.75),
    };
}

/// <summary>Viga mista biapoiada de alma cheia com perfil I duplamente simétrico (Anexo L).</summary>
/// <param name="Steel">Perfil de aço.</param>
/// <param name="Grade">Aço do perfil.</param>
/// <param name="Slab">Laje.</param>
/// <param name="Span">
/// Vão entre linhas de centro dos apoios (m); nas vigas contínuas e semicontínuas, a distância entre pontos de momento
/// nulo do trecho de momento positivo (<see cref="Nbr8800CompositeBeam.EquivalentSpan"/>, L.6.2.2).
/// </param>
/// <param name="LeftWidth">Metade da distância à viga adjacente de um lado, ou a distância à borda do balanço (m).</param>
/// <param name="RightWidth">O mesmo do outro lado (m).</param>
/// <param name="Stud">Conector.</param>
/// <param name="StudsPerHalfSpan">Conectores entre a seção de momento máximo e o apoio.</param>
/// <param name="Shored">Verdadeiro para construção escorada.</param>
public sealed record CompositeBeam(ISection Steel, SteelGrade Grade, CompositeSlab Slab, double Span, double LeftWidth, double RightWidth, StudConnector Stud, int StudsPerHalfSpan, bool Shored)
{
    /// <summary>β_vm: 1,00 para vigas biapoiadas e contínuas; 0,85 a 0,95 nas semicontínuas (L.6.3.1.1.1 e Anexo O).</summary>
    public double BetaVm { get; init; } = 1.0;

    /// <summary>
    /// Perfil I monossimétrico no lugar de <see cref="Steel"/> no momento positivo (L.6.3.1.1): a mesa comprimida
    /// (<c>Bfc</c>, <c>Tfc</c>) fica em cima, junto da laje, e a mesa inferior pode ter até três vezes a área da superior
    /// (L.6.3.1.1.2). Use <see cref="Nbr8800CompositeBeam.Monosymmetric"/> para montar a viga.
    /// </summary>
    public MonoISection? Monosymmetric { get; init; }
}

/// <summary>Resultado da viga mista.</summary>
/// <param name="EffectiveWidth">Largura efetiva b (m).</param>
/// <param name="StudResistance">QRd de um conector (kN).</param>
/// <param name="ConnectorForce">ΣQRd no meio vão (kN).</param>
/// <param name="FullInteractionForce">Fhd (kN).</param>
/// <param name="Interaction">Grau de interação ηi = ΣQRd/Fhd, limitado a 1.</param>
/// <param name="MinimumInteraction">Grau mínimo exigido (só para interação parcial); 0 com interação completa.</param>
/// <param name="Resistance">Momento fletor resistente de cálculo positivo (kN·m).</param>
/// <param name="Case">Caso de L.6.3.1.1.1 (a, b ou c).</param>
/// <param name="EffectiveInertia">Ief para cargas de curta duração (m⁴).</param>
/// <param name="EffectiveInertiaLongTerm">Ief com αE triplicado, para ações permanentes e quase permanentes (m⁴).</param>
/// <param name="EffectiveModulus">Wef inferior, para a tensão na mesa inferior (m³).</param>
/// <param name="Trail">Trilha.</param>
public sealed record CompositeBeamResult(
    double EffectiveWidth, double StudResistance, double ConnectorForce, double FullInteractionForce, double Interaction, double MinimumInteraction,
    double Resistance, char Case, double EffectiveInertia, double EffectiveInertiaLongTerm, double EffectiveModulus, CalcStep Trail)
{
    /// <summary>Verdadeiro quando o grau de interação atende ao mínimo.</summary>
    public bool InteractionOk => Interaction + 1e-12 >= MinimumInteraction;
}

/// <summary>
/// Vigas mistas de aço e concreto pela NBR 8800:2024, Anexo L, com perfil I duplamente simétrico e alma cheia:
/// largura efetiva (também de vigas contínuas), conectores pino com cabeça (laje maciça ou com fôrma de aço), momento
/// positivo com alma compacta (plástico, interação completa ou parcial) ou semicompacta (elástico), grau mínimo de
/// interação, momento negativo com a armadura e flambagem lateral com distorção, momento de inércia efetivo,
/// construção não escorada, cisalhamento longitudinal da laje e disposição dos conectores. Os itens seguem a numeração impressa do anexo (L.5 a L.8; o texto
/// da norma se refere a eles como L.1 a L.4). Unidades: kN e m.
/// </summary>
public static class Nbr8800CompositeBeam
{
    /// <summary>Viga mista com perfil I monossimétrico (mesa superior <c>Bfc</c> × <c>Tfc</c>, inferior <c>Bft</c> × <c>Tft</c>).</summary>
    public static CompositeBeam Monosymmetric(MonoISection steel, SteelGrade grade, CompositeSlab slab, double span, double leftWidth, double rightWidth, StudConnector stud, int studsPerHalfSpan, bool shored)
    {
        ArgumentNullException.ThrowIfNull(steel);
        var proxy = new ISection(steel.D, steel.Bfc, steel.Tfc, steel.Tw, steel.H, steel.Area, steel.Ix, steel.Iy, steel.J, steel.Wt, steel.Zx, steel.Welded);
        return new CompositeBeam(proxy, grade, slab, span, leftWidth, rightWidth, stud, studsPerHalfSpan, shored) { Monosymmetric = steel };
    }

    /// <summary>Geometria do perfil para a viga mista: mesa superior (junto da laje), alma e mesa inferior.</summary>
    internal sealed record Plates(double D, double Bft, double Tft, double Bfb, double Tfb, double Tw, double Area, double Ix, double WBottom, double CentroidFromBottom, double WebH)
    {
        /// <summary>Altura da alma entre as mesas, para as áreas (sem raios).</summary>
        public double H => D - Tft - Tfb;

        public static Plates Of(ISection s) => new(s.D, s.Bf, s.Tf, s.Bf, s.Tf, s.Tw, s.Area, s.Ix, s.Wx, s.D / 2, s.H);

        public static Plates Of(MonoISection m) => new(m.D, m.Bfc, m.Tfc, m.Bft, m.Tft, m.Tw, m.Area, m.Ix, m.Wt, m.Centroid, m.H);

        public static Plates Of(CompositeBeam beam) => beam.Monosymmetric is { } m ? Of(m) : Of(beam.Steel);
    }

    /// <summary>Calcula a viga mista.</summary>
    /// <param name="beam">Dados da viga.</param>
    /// <param name="moment">MSd positivo (kN·m): entra no grau mínimo de interação (c_r) e na conclusão.</param>
    public static CompositeBeamResult Resistance(CompositeBeam beam, double? moment = null)
    {
        ArgumentNullException.ThrowIfNull(beam);
        var s = Plates.Of(beam);
        var g = beam.Grade;
        var slab = beam.Slab;
        Nbr8800.Positive(beam.Span, slab.Thickness, slab.Fck, slab.Ec, beam.Stud.Diameter, beam.Stud.Fu);
        if (s.Bfb * s.Tfb > 3 * s.Bft * s.Tft + 1e-12)
            throw new ArgumentException("A mesa inferior não pode ter mais de três vezes a área da superior (L.6.3.1.1.2).", nameof(beam));
        var limit = 3.76 * g.RootEOverFy;
        var semicompact = s.WebH / s.Tw > limit;
        if (s.WebH / s.Tw > 5.70 * g.RootEOverFy)
            throw new NotSupportedException($"h/tw = {s.WebH / s.Tw:0.#} acima de 5,70·√(E/fy): o Anexo L não trata viga mista de alma esbelta.");

        var root = new CalcStep
        {
            Id = "nbr8800.mista",
            Title = "Viga mista biapoiada: momento fletor resistente de cálculo positivo",
            Unit = "kN·m",
            Norm = Nbr8800.Ref("L.6.3.1.1.1"),
            Comment = "A laje trabalha como mesa comprimida do perfil; os conectores transmitem o cisalhamento entre os dois.",
        };

        // Largura efetiva (L.6.2.1.1): de cada lado, o menor entre L/8 e a metade da distância à viga vizinha (ou o balanço).
        var side = beam.Span / 8;
        var b = Math.Min(side, beam.LeftWidth) + Math.Min(side, beam.RightWidth);
        root.Add(new CalcStep
        {
            Id = "nbr8800.mista.b",
            Title = "Largura efetiva da laje",
            Formula = "b = Σ lados min(L/8; metade da distância à viga adjacente; balanço)",
            Symbols = new[] { S("L", beam.Span, "m", "vão"), S("b_1", beam.LeftWidth, "m", "um lado"), S("b_2", beam.RightWidth, "m", "outro lado") },
            Value = b,
            Unit = "m",
            Norm = Nbr8800.Ref("L.6.2.1.1"),
        });

        var stud = beam.Stud;
        var qConcrete = 0.5 * stud.Area * Math.Sqrt(slab.Fck * slab.Ec) / StudConnector.GammaCs;
        var qSteel = stud.Rg * stud.Rp * stud.Area * stud.Fu / StudConnector.GammaCs;
        var qrd = Math.Min(qConcrete, qSteel);
        root.Add(new CalcStep
        {
            Id = "nbr8800.mista.qrd",
            Title = "Força resistente de cálculo de um conector pino com cabeça",
            Formula = "Q_Rd = min(0,5 · A_cs · √(f_ck · E_c) / γ_cs; R_g · R_p · A_cs · f_ucs / γ_cs)",
            Symbols = new[] { S("A_cs", stud.Area, "m²", "área do conector"), S("f_ck", slab.Fck, "kN/m²", "concreto"), S("E_c", slab.Ec, "kN/m²", "módulo do concreto"), S("f_ucs", stud.Fu, "kN/m²", "ruptura do conector"), S("R_g", stud.Rg, "", "grupo"), S("R_p", stud.Rp, "", "posição"), S("γ_cs", StudConnector.GammaCs, "", "ponderação") },
            Value = qrd,
            Unit = "kN",
            Norm = Nbr8800.Ref("L.8.2.1.1"),
            Comment = qConcrete <= qSteel ? "Governa o esmagamento do concreto em volta do conector." : "Governa a ruptura do aço do conector.",
        });

        var fyd = g.Fy / Nbr8800.GammaA1;
        var fcd = slab.Fck / Nbr8800.GammaC;
        var eta = slab.EtaC;
        var aa = s.Area;
        var tc = slab.Thickness;
        var hf = slab.FormHeight;
        var d = s.D;
        var ccdMax = 0.85 * eta * fcd * b * tc;
        var tadMax = aa * fyd;
        var sumQ = beam.StudsPerHalfSpan * qrd;
        var fhd = Math.Min(tadMax, ccdMax);
        var interaction = Math.Min(1.0, sumQ / fhd);

        double mrd;
        char kind;
        var aaf = s.Bft * s.Tft;
        var aaw = s.H * s.Tw;
        if (sumQ >= tadMax && ccdMax >= tadMax)
        {
            kind = 'a';
            var a = tadMax / (0.85 * eta * fcd * b);
            mrd = beam.BetaVm * tadMax * (d - s.CentroidFromBottom + hf + tc - a / 2);
            root.Formula = "M_Rd = β_vm · T_ad · (d1 + h_F + t_c − a/2), a = T_ad / (0,85 · η_c · f_cd · b)";
            root.Symbols = new[] { S("T_ad", tadMax, "kN", "A_a · f_yd"), S("a", a, "m", "altura comprimida da laje"), S("d1", d - s.CentroidFromBottom, "m", "centro do perfil à face superior") };
        }
        else
        {
            var full = sumQ >= ccdMax && tadMax >= ccdMax;
            kind = full ? 'b' : 'c';
            var ccd = full ? ccdMax : sumQ;
            var cad = 0.5 * (tadMax - ccd);
            var (yp, yc, yt) = PlasticAxis(s, cad, fyd);
            var a = ccd / (0.85 * eta * fcd * b);
            mrd = full
                ? beam.BetaVm * (cad * (d - yt - yc) + ccd * (tc / 2 + hf + d - yt))
                : beam.BetaVm * (cad * (d - yt - yc) + ccd * (tc - a / 2 + hf + d - yt));
            root.Formula = full
                ? "M_Rd = β_vm · [C_ad · (d − y_t − y_c) + C_cd · (t_c/2 + h_F + d − y_t)]"
                : "M_Rd = β_vm · [C_ad · (d − y_t − y_c) + C_cd · (t_c − a/2 + h_F + d − y_t)], C_cd = ΣQ_Rd";
            root.Symbols = new[] { S("C_cd", ccd, "kN", "compressão na laje"), S("C_ad", cad, "kN", "compressão no perfil"), S("y_p", yp, "m", "linha neutra plástica a partir do topo do perfil"), S("y_c", yc, "m", "centro da parte comprimida do perfil"), S("y_t", yt, "m", "centro da parte tracionada do perfil"), S("a", a, "m", "espessura efetiva da laje") };
        }

        // Momento de inércia efetivo (L.5.2.2.1) e módulos efetivos (L.6.3.1.2-b).
        var alphaE = g.E / slab.Ec;
        var (itr, witr, wtop) = Homogenized(s, b, tc, hf, alphaE);
        var (itrLong, witrLong, wtopLong) = Homogenized(s, b, tc, hf, 3 * alphaE);
        var factor = Math.Sqrt(Math.Min(1.0, sumQ / fhd));
        var wef = s.WBottom + factor * (witr - s.WBottom);
        if (semicompact)
        {
            kind = 'e';
            var wefLong = s.WBottom + factor * (witrLong - s.WBottom);
            var shortTerm = Math.Min(wef * fyd, alphaE * wtop * 0.85 * fcd);
            var longTerm = Math.Min(wefLong * fyd, 3 * alphaE * wtopLong * 0.85 * fcd);
            mrd = Math.Min(shortTerm, longTerm);
            root.Formula = "M_Rd = min(W_ef,i · f_yd; α_E · (W_tr)_s · 0,85 · f_cd), com α_E e 3·α_E";
            root.Symbols = new[] { S("W_ef,i", wef, "m³", "módulo efetivo inferior"), S("(W_tr)_s", wtop, "m³", "módulo homogeneizado na face superior da laje"), S("α_E", alphaE, "", "razão modular"), S("f_yd", fyd, "kN/m²", "f_y/γ_a1"), S("f_cd", fcd, "kN/m²", "f_ck/γ_c") };
            root.Comment = "Alma semicompacta: as tensões vêm da análise elástica da seção homogeneizada; a fluência entra pelo menor dos dois valores.";
        }

        root.Title += kind == 'e' ? " (alma semicompacta, elástico)" : $" (caso {kind})";
        root.Value = mrd;
        root.Norm = Nbr8800.Ref(kind == 'e' ? "L.6.3.1.2" : $"L.6.3.1.1.1-{kind})");
        root.Verdict = moment is { } m ? Nbr8800.Verdict(m, mrd) : null;

        // Grau mínimo de interação (L.6.3.1.1.2), só com interação parcial.
        var minimum = 0.0;
        var interactionStep = root.Add(new CalcStep
        {
            Id = "nbr8800.mista.interacao",
            Title = "Grau de interação",
            Formula = "η_i = ΣQ_Rd / F_hd",
            Symbols = new[] { S("ΣQ_Rd", sumQ, "kN", $"{beam.StudsPerHalfSpan} conectores entre o momento máximo e o apoio"), S("F_hd", fhd, "kN", "min(A_a·f_yd; 0,85·η_c·f_cd·b·t_c)") },
            Value = interaction,
            Norm = Nbr8800.Ref("L.6.3.1.1.2"),
        });
        if (sumQ < fhd)
        {
            var cp = beam.Shored ? 1.0 : 0.85;
            var cr = Math.Max(0.7, moment is { } mm ? Math.Abs(mm) / mrd : 1.0);
            var rho = 0.5 * (s.Bfb * s.Tfb / (s.Bft * s.Tft) - 1); // parâmetro de assimetria: 0 no perfil duplamente simétrico
            var eta0 = 1 - g.E / (580 * g.Fy) * (0.75 - 0.45 * rho - (0.030 - 0.015 * rho) * beam.Span);
            var etaLim = 0.4 * cr * (1 + 0.8 * rho);
            minimum = Math.Min(1.0, Math.Max(cp * cr * cr * eta0, etaLim));
            interactionStep.Add(new CalcStep
            {
                Id = "nbr8800.mista.interacao.minima",
                Title = "Grau mínimo de interação",
                Formula = "η_i ≥ c_p · c_r² · η0 ≥ η_lim, η0 = 1 − E/(580·f_y) · [0,75 − 0,45ρ − (0,030 − 0,015ρ)·L_e], η_lim = 0,4 · c_r · (1 + 0,8ρ)",
                Symbols = new[] { S("c_p", cp, "", beam.Shored ? "escorada" : "não escorada"), S("c_r", cr, "", "M_Sd/M_Rd, no mínimo 0,7"), S("η0", eta0, "", "grau básico"), S("η_lim", etaLim, "", "limite inferior"), S("ρ", rho, "", "½·(A_fb/A_ft − 1)"), S("L_e", beam.Span, "m", "trecho de momento positivo") },
                Value = minimum,
                Norm = Nbr8800.Ref("L.6.3.1.1.2"),
            });
            interactionStep.Verdict = new TrailVerdict(interaction + 1e-12 >= minimum, minimum / interaction);
        }

        var ief = s.Ix + factor * (itr - s.Ix);
        var iefLong = s.Ix + factor * (itrLong - s.Ix);
        root.Add(new CalcStep
        {
            Id = "nbr8800.mista.ief",
            Title = "Momento de inércia efetivo (cargas de curta duração)",
            Formula = "I_ef = I_a + √(ΣQ_Rd / F_hd) · (I_tr − I_a)",
            Symbols = new[] { S("I_a", s.Ix, "m⁴", "perfil isolado"), S("I_tr", itr, "m⁴", "seção homogeneizada com α_E = E/E_c, sem concreto tracionado"), S("α_E", alphaE, "", "razão modular") },
            Value = ief,
            Unit = "m⁴",
            Norm = Nbr8800.Ref("L.5.2.2.1"),
            Comment = $"Para ações permanentes e quase permanentes, α_E é multiplicado por 3 (L.5.2.1): I_ef = {iefLong:0.000e+0} m⁴.",
        });

        return new CompositeBeamResult(b, qrd, sumQ, fhd, interaction, minimum, mrd, kind, ief, iefLong, wef, root);
    }

    /// <summary>
    /// Construção não escorada, mesa inferior em serviço (L.6.3.2-b): M_Ga,S/W_a + M_L,S/W_ef ≤ f_y, com os momentos
    /// das combinações raras antes e depois de o concreto atingir 0,75·fck.
    /// </summary>
    public static CalcStep UnshoredServiceStress(CompositeBeamResult r, ISection s, SteelGrade g, double momentBefore, double momentAfter)
    {
        var stress = momentBefore / s.Wx + momentAfter / r.EffectiveModulus;
        return new CalcStep
        {
            Id = "nbr8800.mista.naoescorada",
            Title = "Construção não escorada: tensão na mesa inferior em serviço",
            Formula = "M_Ga,S / W_a + M_L,S / W_ef ≤ f_y",
            Symbols = new[] { S("M_Ga,S", momentBefore, "kN·m", "antes de 0,75·f_ck"), S("M_L,S", momentAfter, "kN·m", "depois de 0,75·f_ck"), S("W_a", s.Wx, "m³", "perfil"), S("W_ef", r.EffectiveModulus, "m³", "seção mista efetiva, inferior") },
            Value = stress,
            Unit = "kN/m²",
            Norm = Nbr8800.Ref("L.6.3.2-b)"),
            Verdict = Nbr8800.Verdict(stress, g.Fy),
        };
    }

    /// <summary>
    /// Disposições dos conectores pino com cabeça: espaçamento longitudinal entre 6·d (4·d com fôrma de aço) e
    /// 8·(espessura total da laje), até 915 mm com nervuras perpendiculares (L.8.3.3 e L.8.3.4), e diâmetro até 2,5·tf
    /// quando fora da alma (L.8.4.1).
    /// </summary>
    public static CalcStep StudLayout(CompositeBeam beam, double spacing, bool overWeb = false)
    {
        var d = beam.Stud.Diameter;
        var max = 8 * (beam.Slab.Thickness + beam.Slab.FormHeight);
        if (beam.Slab.Kind == SlabKind.DeckPerpendicular)
            max = Math.Min(max, 0.915);
        var min = (beam.Slab.HasDeck ? 4 : 6) * d;
        var diameterOk = overWeb || d <= 2.5 * beam.Steel.Tf;
        var ok = spacing >= min && spacing <= max && diameterOk;
        return new CalcStep
        {
            Id = "nbr8800.mista.conectores.disposicao",
            Title = "Disposição dos conectores",
            Formula = beam.Slab.HasDeck ? "4·d ≤ s ≤ min(8·h_laje; 915 mm com nervuras perpendiculares); d ≤ 2,5·t_f (fora da alma)" : "6·d ≤ s ≤ 8·h_laje; d ≤ 2,5·t_f (fora da alma)",
            Symbols = new[] { S("s", spacing, "m", "espaçamento ao longo do vão"), S("s_min", min, "m", "mínimo"), S("s_max", max, "m", "máximo"), S("2,5·t_f", 2.5 * beam.Steel.Tf, "m", "diâmetro máximo") },
            Value = spacing,
            Unit = "m",
            Norm = Nbr8800.Ref("L.8.3.3, L.8.3.4 e L.8.4.1"),
            Verdict = new TrailVerdict(ok, ok ? Math.Max(min / spacing, spacing / max) : double.PositiveInfinity),
        };
    }

    /// <summary>Região da viga contínua para a largura efetiva (L.6.2.2).</summary>
    public enum ContinuousRegion
    {
        /// <summary>Momento positivo em vão extremo: 4/5 do vão.</summary>
        EndSpan,

        /// <summary>Momento positivo em vão interno: 7/10 do vão.</summary>
        InteriorSpan,

        /// <summary>Momento negativo no apoio: 1/4 da soma dos vãos adjacentes.</summary>
        Support,
    }

    /// <summary>
    /// Distância simplificada entre pontos de momento nulo de viga contínua ou semicontínua (L.6.2.2), para usar no lugar
    /// do vão na largura efetiva e no grau mínimo de interação.
    /// </summary>
    /// <param name="region">Região.</param>
    /// <param name="span">Vão entre apoios (m).</param>
    /// <param name="adjacentSpan">Vão do outro lado do apoio (só para <see cref="ContinuousRegion.Support"/>).</param>
    public static double EquivalentSpan(ContinuousRegion region, double span, double adjacentSpan = 0) => region switch
    {
        ContinuousRegion.EndSpan => 0.8 * span,
        ContinuousRegion.InteriorSpan => 0.7 * span,
        _ => 0.25 * (span + adjacentSpan),
    };

    /// <summary>
    /// Limites da laje com fôrma de aço incorporada (L.6.6.1): h_F ≤ 75 mm, b_F ≥ 50 mm, conector de até 19 mm,
    /// projeção do conector acima da fôrma ≥ 40 mm e cobrimento acima da fôrma ≥ 50 mm.
    /// </summary>
    /// <param name="beam">Viga.</param>
    /// <param name="ribWidth">b_F, largura média da nervura sobre o perfil (m).</param>
    /// <param name="studHeight">Altura do conector instalado (m).</param>
    /// <param name="studsPerRib">Conectores por nervura sobre o perfil: com h_F ≥ 40 mm, b_F cresce 4·d por pino além do primeiro (L.6.6.1-c).</param>
    public static CalcStep DeckLimits(CompositeBeam beam, double ribWidth, double studHeight, int studsPerRib = 1)
    {
        var slab = beam.Slab;
        var minRib = 0.05 + (slab.FormHeight >= 0.04 - 1e-9 ? 4 * beam.Stud.Diameter * Math.Max(0, studsPerRib - 1) : 0);
        var checks = new (string Name, bool Ok)[]
        {
            ("h_F ≤ 75 mm", slab.FormHeight <= 0.075 + 1e-9),
            ($"b_F ≥ {minRib * 1000:0} mm", ribWidth >= minRib - 1e-9),
            ("d ≤ 19 mm", beam.Stud.Diameter <= 0.019 + 1e-9),
            ("projeção ≥ 40 mm", studHeight - slab.FormHeight >= 0.04 - 1e-9),
            ("cobrimento ≥ 50 mm", slab.Thickness >= 0.05 - 1e-9),
        };
        return Checklist("nbr8800.mista.forma", "Laje com fôrma de aço incorporada: limites", "L.6.6.1", checks,
            S("h_F", slab.FormHeight, "m", "altura da nervura"), S("b_F", ribWidth, "m", "largura média da nervura"), S("h_cs", studHeight, "m", "altura do conector"), S("t_c", slab.Thickness, "m", "concreto acima da fôrma"));
    }

    /// <summary>
    /// Disposições da laje alveolar pré-moldada (L.6.8): altura até 265 mm e capeamento de 50 mm; apoio mínimo de 60 mm
    /// ou h/2; garganta mínima (80 mm com h &lt; 200, 100 mm com h ≥ 200, 160 mm com fila dupla); alvéolos preenchidos
    /// em 650 mm; armadura transversal de 600 mm nos alvéolos; pinos de 19 mm por 125 mm, espaçados de 120 a 300 mm
    /// ao longo e 80 mm transversalmente, em fila dupla nos perfis compostos.
    /// </summary>
    public static CalcStep HollowCoreLimits(double slabHeight, double topping, double bearing, double gap, double filledLength, double transverseBarLength,
        double studDiameter, double studLength, double longitudinalSpacing, double transverseSpacing, bool doubleRow, bool builtUpBeam = false)
    {
        var minGap = doubleRow ? 0.16 : slabHeight < 0.2 ? 0.08 : 0.10;
        var checks = new (string Name, bool Ok)[]
        {
            ("h ≤ 265 mm", slabHeight <= 0.265 + 1e-9),
            ("capeamento ≥ 50 mm", topping >= 0.05 - 1e-9),
            ("apoio ≥ max(60 mm; h/2)", bearing >= Math.Max(0.06, slabHeight / 2) - 1e-9),
            ($"garganta ≥ {minGap * 1000:0} mm", gap >= minGap - 1e-9),
            ("alvéolos preenchidos ≥ 650 mm", filledLength >= 0.65 - 1e-9),
            ("armadura transversal ≥ 600 mm nos alvéolos", transverseBarLength >= 0.6 - 1e-9),
            ("pino de 19 mm", Math.Abs(studDiameter - 0.019) < 1e-6),
            ("pino ≥ 125 mm", studLength >= 0.125 - 1e-9),
            ("espaçamento longitudinal de 120 a 300 mm", longitudinalSpacing >= 0.12 - 1e-9 && longitudinalSpacing <= 0.3 + 1e-9),
            ("espaçamento transversal ≥ 80 mm", !doubleRow || transverseSpacing >= 0.08 - 1e-9),
            ("fila dupla em perfil composto", !builtUpBeam || doubleRow),
        };
        return Checklist("nbr8800.mista.alveolar", "Laje alveolar pré-moldada: disposições", "L.6.8", checks,
            S("h", slabHeight, "m", "altura da laje alveolar"), S("g", gap, "m", "garganta de concretagem"), S("a", bearing, "m", "apoio da laje"));
    }

    /// <summary>
    /// Disposições da pré-laje de concreto (L.6.7): pré-laje de até 75 mm e, com cobrimento lateral de 20 mm, a largura
    /// da mesa no mínimo igual à espessura da pré-laje mais d + 40 mm, ou 140 mm. A cabeça do pino acima da armadura de
    /// costura é informada.
    /// </summary>
    public static CalcStep PrecastPlankLimits(CompositeBeam beam, bool studHeadAboveRebar)
    {
        var plank = beam.Slab.FormHeight;
        var minWidth = Math.Max(plank + beam.Stud.Diameter + 0.04, 0.14);
        var checks = new (string Name, bool Ok)[]
        {
            ("pré-laje ≤ 75 mm", plank <= 0.075 + 1e-9),
            ("cabeça do pino acima da armadura de costura", studHeadAboveRebar),
            ($"largura da mesa ≥ {minWidth * 1000:0} mm", beam.Steel.Bf >= minWidth - 1e-9),
        };
        return Checklist("nbr8800.mista.prelaje", "Pré-laje de concreto: disposições", "L.6.7", checks, S("h_F", plank, "m", "espessura da pré-laje"));
    }

    private static CalcStep Checklist(string id, string title, string item, (string Name, bool Ok)[] checks, params TrailSymbol[] symbols)
    {
        var failed = checks.Where(c => !c.Ok).Select(c => c.Name).ToArray();
        return new CalcStep
        {
            Id = id,
            Title = title,
            Formula = string.Join("; ", checks.Select(c => c.Name)),
            Symbols = symbols,
            Norm = Nbr8800.Ref(item),
            Verdict = new TrailVerdict(failed.Length == 0, failed.Length == 0 ? 0 : double.PositiveInfinity),
            Comment = failed.Length == 0 ? null : "Não atende: " + string.Join(", ", failed) + ".",
        };
    }

    /// <summary>
    /// Construção não escorada com alma semicompacta (L.6.3.2-c): M_Ga,Sd/W_a + M_L,Sd/W_ef ≤ f_yd, com os momentos das
    /// combinações últimas normais antes e depois de o concreto atingir 0,75·f_ck.
    /// </summary>
    public static CalcStep UnshoredSemicompactStress(CompositeBeamResult r, ISection s, SteelGrade g, double momentBefore, double momentAfter)
    {
        var step = UnshoredServiceStress(r, s, g, momentBefore, momentAfter);
        var fyd = g.Fy / Nbr8800.GammaA1;
        step.Id = "nbr8800.mista.naoescorada.semicompacta";
        step.Title = "Construção não escorada, alma semicompacta: tensão de cálculo na mesa inferior";
        step.Formula = "M_Ga,Sd / W_a + M_L,Sd / W_ef ≤ f_yd";
        step.Norm = Nbr8800.Ref("L.6.3.2-c)");
        step.Verdict = Nbr8800.Verdict(step.Value, fyd);
        return step;
    }

    /// <summary>
    /// Momento fletor resistente de cálculo negativo (L.6.4): perfil de aço mais a armadura longitudinal dentro da largura
    /// efetiva, M_Rd⁻ = T_ds·d3 + A_at·f_yd·d4 + A_ac·f_yd·d5, com T_ds = A_sℓ·f_sd. Exige b_f/(2t_f) ≤ 0,38·√(E/f_y) e
    /// h_p/t_w ≤ 3,76·√(E/f_y), com h_p o dobro da altura comprimida da alma (L.6.4.1.1), e ΣQ_Rd ≥ T_ds (L.6.4.2).
    /// </summary>
    /// <param name="steel">Perfil.</param>
    /// <param name="grade">Aço do perfil.</param>
    /// <param name="rebarArea">A_sℓ, armadura longitudinal dentro da largura efetiva (m²).</param>
    /// <param name="rebarFy">f_ys da armadura (kN/m²).</param>
    /// <param name="rebarHeight">Altura do centro da armadura acima da face superior do perfil (m).</param>
    /// <param name="connectorForce">ΣQ_Rd entre o apoio e o ponto de momento nulo (kN).</param>
    /// <param name="moment">M_Sd⁻ em módulo (kN·m).</param>
    /// <param name="characteristic">Verdadeiro para o valor característico M_Rk⁻ (todos os γ iguais a 1,00), usado em λ_dist (L.6.5.2).</param>
    public static CalcStep NegativeMoment(ISection steel, SteelGrade grade, double rebarArea, double rebarFy, double rebarHeight, double connectorForce, double? moment = null, bool characteristic = false)
    {
        Nbr8800.Positive(rebarArea, rebarFy, rebarHeight);
        var fyd = grade.Fy / (characteristic ? 1.0 : Nbr8800.GammaA1);
        var tds = rebarArea * rebarFy / (characteristic ? 1.0 : Nbr8800.GammaS);
        var aaf = steel.Bf * steel.Tf;
        var aaw = (steel.D - 2 * steel.Tf) * steel.Tw;
        var plates = 2 * aaf + aaw;
        var compressed = 0.5 * (plates * fyd + tds); // A_ac·f_yd: equilíbrio T_ds + A_at·f_yd = A_ac·f_yd
        if (compressed >= plates * fyd)
            throw new ArgumentException("Armadura grande demais: a linha neutra sai do perfil.");
        var (yp, yc, yt) = PlasticAxis(steel, compressed, fyd, aaf, aaw); // medido a partir da mesa inferior (comprimida)
        var d3 = steel.D + rebarHeight - yp;
        var d4 = steel.D - yt - yp;
        var d5 = yp - yc;
        var tension = plates * fyd - compressed;
        var mrd = tds * d3 + tension * d4 + compressed * d5;

        var hp = 2 * Math.Max(0, yp - steel.Tf);
        var flangeOk = steel.Bf / (2 * steel.Tf) <= 0.38 * grade.RootEOverFy;
        var webOk = hp / steel.Tw <= 3.76 * grade.RootEOverFy;
        var studsOk = connectorForce >= tds;
        var ok = flangeOk && webOk && studsOk && (moment is not { } m || Math.Abs(m) <= mrd);
        var problems = new List<string>();
        if (!flangeOk) problems.Add("mesa comprimida acima de 0,38·√(E/f_y)");
        if (!webOk) problems.Add("h_p/t_w acima de 3,76·√(E/f_y)");
        if (!studsOk) problems.Add("ΣQ_Rd abaixo de T_ds (L.6.4.2)");
        return new CalcStep
        {
            Id = "nbr8800.mista.negativo",
            Title = "Momento fletor resistente de cálculo negativo",
            Formula = "M_Rd⁻ = T_ds · d3 + A_at · f_yd · d4 + A_ac · f_yd · d5, T_ds = A_sℓ · f_sd",
            Symbols = new[] { S("T_ds", tds, "kN", "tração na armadura"), S("A_ac·f_yd", compressed, "kN", "compressão no perfil"), S("A_at·f_yd", tension, "kN", "tração no perfil"), S("d3", d3, "m", "armadura à LNP"), S("d4", d4, "m", "LNP ao centro da parte tracionada"), S("d5", d5, "m", "LNP ao centro da parte comprimida"), S("ΣQ_Rd", connectorForce, "kN", "conectores na região negativa") },
            Value = mrd,
            Unit = "kN·m",
            Norm = Nbr8800.Ref("L.6.4.1.3"),
            Verdict = new TrailVerdict(ok, moment is { } mm ? Math.Abs(mm) / mrd : 0),
            Comment = problems.Count == 0 ? null : "Não atende: " + string.Join("; ", problems) + ".",
        };
    }

    /// <summary>
    /// Flambagem lateral com distorção na região de momento negativo (L.6.5), pelo λ_dist simplificado de perfil
    /// duplamente simétrico (L.6.5.7) e a curva χ de 5.3.3: M_dist,Rd = χ_dist·M_Rd⁻. C_dist vem das Tabelas L.1 a L.3.
    /// </summary>
    /// <param name="negative">Passo de <see cref="NegativeMoment"/>.</param>
    /// <param name="steel">Perfil.</param>
    /// <param name="grade">Aço.</param>
    /// <param name="cdist">C_dist (Tabelas L.1, L.2 ou L.3).</param>
    /// <param name="moment">γ_n·M_Sd⁻ em módulo (kN·m).</param>
    public static CalcStep DistortionalBuckling(CalcStep negative, ISection steel, SteelGrade grade, double cdist, double? moment = null)
    {
        ArgumentNullException.ThrowIfNull(negative);
        Nbr8800.Positive(cdist);
        var ho = steel.Ho;
        var lambda = 2.0 * Math.Pow(1 + steel.Tw * ho / (4 * steel.Bf * steel.Tf), 0.5)
            * Math.Pow(Math.Pow(grade.Fy / (grade.E * cdist), 2) * Math.Pow(ho / steel.Tw, 3) * (steel.Tf / steel.Bf), 0.25);
        var chi = lambda <= 0.4 ? 1.0 : Chi(lambda);
        var resistance = chi * negative.Value;
        return new CalcStep
        {
            Id = "nbr8800.mista.distorcional",
            Title = "Flambagem lateral com distorção (momento negativo)",
            Formula = "M_dist,Rd⁻ = χ_dist · M_Rd⁻; λ_dist = 2,0 · (1 + t_w·h_o/(4·b_f·t_f))^0,5 · [(f_y/(E·C_dist))² · (h_o/t_w)³ · (t_f/b_f)]^0,25",
            Symbols = new[] { S("C_dist", cdist, "", "Tabelas L.1 a L.3"), S("λ_dist", lambda, "", "esbeltez reduzida"), S("χ_dist", chi, "", "curva de 5.3.3"), S("M_Rd⁻", negative.Value, "kN·m", "seção transversal", negative.Id) },
            Value = resistance,
            Unit = "kN·m",
            Norm = Nbr8800.Ref("L.6.5.2 e L.6.5.7"),
            Verdict = moment is { } m ? Nbr8800.Verdict(m, resistance) : null,
        };
    }

    /// <summary>
    /// Momento crítico da flambagem lateral com distorção pelo mecanismo U invertido (L.6.5.3 a L.6.5.6), para duas ou
    /// mais vigas paralelas ligadas à mesma laje, com a mesa inferior contida nos apoios e t_f/t_w ≤ 3,5:
    /// M_cr = C_dist·κ_g/h_o·{G·J + E·I_af,y·h_o²/L²·[(nπ)² + (η_b/(nπ))²]}.
    /// </summary>
    /// <param name="steel">Perfil.</param>
    /// <param name="grade">Aço.</param>
    /// <param name="length">L entre apoios verticais (m).</param>
    /// <param name="beamSpacing">a, distância entre as vigas (m).</param>
    /// <param name="slabStiffness">(EI)₂, rigidez à flexão da laje por metro de viga, sem concreto tracionado (kN·m²/m).</param>
    /// <param name="interior">Verdadeiro para viga interna (α = 3; 4 com quatro ou mais vigas, <paramref name="fourOrMoreBeams"/>); falso para borda (α = 2).</param>
    /// <param name="rebarArea">Armadura da laje na largura efetiva (m²), para I_x e ȳ de κ_g.</param>
    /// <param name="rebarHeight">Altura da armadura acima do topo do perfil (m).</param>
    /// <param name="cdist">C_dist (Tabelas L.1 a L.3).</param>
    /// <param name="fourOrMoreBeams">Quatro ou mais vigas internas semelhantes: α = 4.</param>
    public static CalcStep CriticalDistortionalMoment(ISection steel, SteelGrade grade, double length, double beamSpacing, double slabStiffness, bool interior,
        double rebarArea, double rebarHeight, double cdist, bool fourOrMoreBeams = false)
    {
        Nbr8800.Positive(length, beamSpacing, slabStiffness, rebarArea, rebarHeight, cdist);
        if (steel.Tf / steel.Tw > 3.5)
            throw new NotSupportedException("t_f/t_w acima de 3,5: o mecanismo U invertido não se aplica (L.6.5.3).");
        var e = grade.E;
        var ho = steel.Ho;
        var alpha = interior ? (fourOrMoreBeams ? 4.0 : 3.0) : 2.0;
        var k1 = alpha * slabStiffness / beamSpacing;
        var k2 = e * Math.Pow(steel.Tw, 3) / (4 * ho * (1 - 0.3 * 0.3));
        var kr = k1 * k2 / (k1 + k2);
        var iafy = steel.Tf * Math.Pow(steel.Bf, 3) / 12;
        var etaB = Math.Sqrt(kr * Math.Pow(length, 4) / (e * iafy * ho * ho));
        var nid = Math.Sqrt(etaB) / Math.PI;
        var n1 = Math.Max(1, Math.Floor(nid));
        var n2 = Math.Max(1, Math.Ceiling(nid));
        var n = nid <= Math.Sqrt(n1 * n2) ? n1 : n2;
        var yr = steel.D + rebarHeight;
        var yc = (steel.Area * steel.D / 2 + rebarArea * yr) / (steel.Area + rebarArea);
        var ybar = yc - steel.D / 2;
        var ix = steel.Ix + steel.Area * ybar * ybar + rebarArea * Math.Pow(yr - yc, 2);
        var kg = (0.31 + 0.69 * Math.Pow(0.05, ybar / ho)) * ix / steel.Ix;
        var mcr = cdist * kg / ho * (grade.G * steel.J + e * iafy * ho * ho / (length * length) * (Math.Pow(n * Math.PI, 2) + Math.Pow(etaB / (n * Math.PI), 2)));
        return new CalcStep
        {
            Id = "nbr8800.mista.mcrdist",
            Title = "Momento crítico da flambagem lateral com distorção (mecanismo U invertido)",
            Formula = "M_cr = C_dist·κ_g/h_o·{G·J + E·I_af,y·h_o²/L²·[(nπ)² + (η_b/(nπ))²]}; k_r = k1·k2/(k1 + k2), η_b = √(k_r·L⁴/(E·I_af,y·h_o²))",
            Symbols = new[] { S("k1", k1, "kN·m/m", "α·(EI)₂/a"), S("k2", k2, "kN·m/m", "E·t_w³/(4·h_o·(1 − ν²))"), S("k_r", kr, "kN·m/m", "rigidez rotacional"), S("η_b", etaB, "", "rigidez do mecanismo U"), S("n", n, "", "semiondas (L.6.5.6)"), S("κ_g", kg, "", "geometria da seção mista"), S("C_dist", cdist, "", "Tabelas L.1 a L.3") },
            Value = mcr,
            Unit = "kN·m",
            Norm = Nbr8800.Ref("L.6.5.3 a L.6.5.6"),
        };
    }

    /// <summary>
    /// Flambagem lateral com distorção com o M_cr calculado (L.6.5.2): λ_dist = √(M_Rk⁻/M_cr), χ_dist da curva de 5.3.3
    /// (1,00 com λ_dist ≤ 0,4) e M_dist,Rd⁻ = χ_dist·M_Rd⁻.
    /// </summary>
    /// <param name="negative">M_Rd⁻ (<see cref="NegativeMoment"/>).</param>
    /// <param name="characteristic">M_Rk⁻ (<see cref="NegativeMoment"/> com <c>characteristic</c>).</param>
    /// <param name="critical">M_cr (<see cref="CriticalDistortionalMoment"/>, ou análise de estabilidade).</param>
    /// <param name="moment">γ_n·M_Sd⁻ (kN·m).</param>
    public static CalcStep DistortionalBuckling(CalcStep negative, CalcStep characteristic, CalcStep critical, double? moment = null)
    {
        ArgumentNullException.ThrowIfNull(negative);
        ArgumentNullException.ThrowIfNull(characteristic);
        ArgumentNullException.ThrowIfNull(critical);
        var lambda = Math.Sqrt(characteristic.Value / critical.Value);
        var chi = lambda <= 0.4 ? 1.0 : Chi(lambda);
        var resistance = chi * negative.Value;
        return new CalcStep
        {
            Id = "nbr8800.mista.distorcional",
            Title = "Flambagem lateral com distorção (momento negativo)",
            Formula = "M_dist,Rd⁻ = χ_dist · M_Rd⁻; λ_dist = √(M_Rk⁻/M_cr)",
            Symbols = new[] { S("M_Rk⁻", characteristic.Value, "kN·m", "característico", characteristic.Id), S("M_cr", critical.Value, "kN·m", "crítico", critical.Id), S("λ_dist", lambda, "", "esbeltez reduzida"), S("χ_dist", chi, "", "curva de 5.3.3") },
            Value = resistance,
            Unit = "kN·m",
            Norm = Nbr8800.Ref("L.6.5.2"),
            Verdict = moment is { } m ? Nbr8800.Verdict(m, resistance) : null,
        };
    }

    /// <summary>
    /// Flecha da viga mista biapoiada sob carga uniforme, pela análise elástica com os momentos de inércia efetivos
    /// (L.5.2.3): δ = 5·L⁴/(384·E)·[w_a/I_a + w_c/I_ef + w_ℓ/I_ef,ℓ], com w_a as cargas antes de o concreto atingir
    /// 0,75·f_ck (perfil isolado, só na construção não escorada), w_c as de curta duração e w_ℓ as permanentes e quase
    /// permanentes depois do endurecimento. O limite vem do Anexo C (L/350 para vigas de piso).
    /// </summary>
    public static CalcStep Deflection(CompositeBeam beam, CompositeBeamResult r, double constructionLoad, double shortTermLoad, double longTermLoad, double limitRatio = 350)
    {
        ArgumentNullException.ThrowIfNull(beam);
        ArgumentNullException.ThrowIfNull(r);
        var l = beam.Span;
        var e = beam.Grade.E;
        var k = 5 * Math.Pow(l, 4) / (384 * e);
        var steelPart = beam.Shored ? 0 : constructionLoad / beam.Steel.Ix;
        var longPart = (beam.Shored ? constructionLoad + longTermLoad : longTermLoad) / r.EffectiveInertiaLongTerm;
        var delta = k * (steelPart + shortTermLoad / r.EffectiveInertia + longPart);
        var limit = l / limitRatio;
        return new CalcStep
        {
            Id = "nbr8800.mista.flecha",
            Title = "Flecha da viga mista biapoiada",
            Formula = "δ = 5·L⁴/(384·E)·(w_a/I_a + w_c/I_ef + w_ℓ/I_ef,ℓ) ≤ L/" + limitRatio.ToString("0"),
            Symbols = new[] { S("w_a", constructionLoad, "kN/m", beam.Shored ? "antes de 0,75·f_ck (escorada: entra na seção mista)" : "antes de 0,75·f_ck, perfil isolado"), S("w_c", shortTermLoad, "kN/m", "curta duração"), S("w_ℓ", longTermLoad, "kN/m", "longa duração"), S("I_ef", r.EffectiveInertia, "m⁴", "curta duração"), S("I_ef,ℓ", r.EffectiveInertiaLongTerm, "m⁴", "longa duração") },
            Value = delta,
            Unit = "m",
            Norm = Nbr8800.Ref("L.5.2.3 e Anexo C"),
            Verdict = Nbr8800.Verdict(delta, limit),
        };
    }

    /// <summary>
    /// Treliça mista biapoiada com interação completa e linha neutra na laje (L.6.3.1.1.1-d e L.5.1.2-i): T_ad = A_bi,g·f_yd,
    /// a = T_ad/(0,85·η_c·f_cd·b) ≤ t_c, M_Rd = T_ad·d2, com T_ad ≤ A_bi,e·f_ud (ductilidade) e ΣQ_Rd ≥ T_ad. I_ef
    /// (L.5.2.2.2): 0,85·I_trel antes de 0,75·f_ck e I_tm − 0,15·I_trel depois.
    /// </summary>
    /// <param name="slab">Laje.</param>
    /// <param name="effectiveWidth">b (m).</param>
    /// <param name="grade">Aço do banzo inferior.</param>
    /// <param name="bottomChordArea">A_bi,g.</param>
    /// <param name="bottomChordNetArea">A_bi,e.</param>
    /// <param name="chordToSlabTop">Do centro do banzo inferior à face superior da laje (m).</param>
    /// <param name="connectorForce">ΣQ_Rd entre o momento máximo e o apoio (kN).</param>
    /// <param name="trussInertia">I_trel, das cordas inferior e superior (m⁴).</param>
    /// <param name="moment">M_Sd (kN·m).</param>
    public static CalcStep CompositeTruss(CompositeSlab slab, double effectiveWidth, SteelGrade grade, double bottomChordArea, double bottomChordNetArea, double chordToSlabTop,
        double connectorForce, double trussInertia, double? moment = null)
    {
        ArgumentNullException.ThrowIfNull(slab);
        Nbr8800.Positive(effectiveWidth, bottomChordArea, bottomChordNetArea, chordToSlabTop, trussInertia, grade.Fu);
        var fyd = grade.Fy / Nbr8800.GammaA1;
        var fud = grade.Fu / Nbr8800.GammaA2;
        var fcd = slab.Fck / Nbr8800.GammaC;
        var tad = bottomChordArea * fyd;
        var a = tad / (0.85 * slab.EtaC * fcd * effectiveWidth);
        var d2 = chordToSlabTop - a / 2;
        var mrd = tad * d2;
        var problems = new List<string>();
        if (a > slab.Thickness) problems.Add("linha neutra fora da laje");
        if (connectorForce < tad) problems.Add("interação parcial (ΣQ_Rd < T_ad)");
        if (tad > bottomChordNetArea * fud) problems.Add("ruptura da seção líquida do banzo antes do escoamento (T_ad > A_bi,e·f_ud)");
        var ok = problems.Count == 0 && (moment is not { } m || Math.Abs(m) <= mrd);

        var alphaE = grade.E / slab.Ec;
        var itm = ChordAndSlabInertia(bottomChordArea, chordToSlabTop, effectiveWidth / alphaE, slab.Thickness);
        var root = new CalcStep
        {
            Id = "nbr8800.mista.trelica",
            Title = "Treliça mista: momento fletor resistente de cálculo",
            Formula = "M_Rd = T_ad · d2, T_ad = A_bi,g · f_yd, a = T_ad/(0,85·η_c·f_cd·b), d2 = (banzo à face da laje) − a/2",
            Symbols = new[] { S("T_ad", tad, "kN", "banzo inferior escoando"), S("a", a, "m", "altura comprimida da laje"), S("d2", d2, "m", "braço de alavanca"), S("ΣQ_Rd", connectorForce, "kN", "conectores") },
            Value = mrd,
            Unit = "kN·m",
            Norm = Nbr8800.Ref("L.6.3.1.1.1-d)"),
            Verdict = new TrailVerdict(ok, moment is { } mm ? Math.Abs(mm) / mrd : 0),
            Comment = problems.Count == 0 ? null : "Não atende: " + string.Join("; ", problems) + ".",
        };
        root.Add(new CalcStep
        {
            Id = "nbr8800.mista.trelica.ief",
            Title = "Momento de inércia efetivo da treliça mista",
            Formula = "I_ef = 0,85·I_trel (antes de 0,75·f_ck); I_ef = I_tm − 0,15·I_trel (depois)",
            Symbols = new[] { S("I_trel", trussInertia, "m⁴", "cordas inferior e superior"), S("I_tm", itm, "m⁴", "corda inferior e laje homogeneizada"), S("I_ef,antes", 0.85 * trussInertia, "m⁴", "antes do endurecimento") },
            Value = itm - 0.15 * trussInertia,
            Unit = "m⁴",
            Norm = Nbr8800.Ref("L.5.2.2.2"),
        });
        return root;
    }

    // Corda inferior (área concentrada) e laje homogeneizada sem concreto tracionado.
    private static double ChordAndSlabInertia(double chordArea, double chordToSlabTop, double transformedWidth, double tc)
    {
        // x: altura comprimida a partir do topo da laje, com b_c·x²/2 = A·(D − x).
        var x = (-chordArea + Math.Sqrt(chordArea * chordArea + 2 * transformedWidth * chordArea * chordToSlabTop)) / transformedWidth;
        var depth = Math.Min(x, tc);
        var ac = transformedWidth * depth;
        var na = (ac * depth / 2 + chordArea * chordToSlabTop) / (ac + chordArea); // a partir do topo
        return transformedWidth * Math.Pow(depth, 3) / 12 + ac * Math.Pow(na - depth / 2, 2) + chordArea * Math.Pow(chordToSlabTop - na, 2);
    }

    /// <summary>Superfície de cisalhamento da laje (L.5.3.5, Figura L.2).</summary>
    /// <param name="Name">Seção (a-a, b-b, c-c, d-d ou e-e).</param>
    /// <param name="ConcreteAreaPerLength">A_cv/s (m²/m).</param>
    /// <param name="CompressedConcreteArea">A_blc, área comprimida entre as seções de cisalhamento (m²).</param>
    public sealed record ShearSurface(string Name, double ConcreteAreaPerLength, double CompressedConcreteArea)
    {
        /// <summary>Seções a-a (laje maciça, por fora da mesa): A_cv/s = 2·t_c, A_blc = b_fs·t_c.</summary>
        public static ShearSurface SectionAA(double slabThickness, double flangeWidth) => new("a-a", 2 * slabThickness, flangeWidth * slabThickness);

        /// <summary>Seções e-e (fôrma com nervuras paralelas, simplificada): A_cv/s = 2·t_c, A_blc = b_fs·(t_c + h_F).</summary>
        public static ShearSurface SectionEE(double slabThickness, double formHeight, double flangeWidth) => new("e-e", 2 * slabThickness, flangeWidth * (slabThickness + formHeight));
    }

    /// <summary>
    /// Cisalhamento longitudinal da laje (L.5.3.4): v_Sd ≤ v_Rd ≤ v_Rd,max, com a armadura de costura A_s/s e a fôrma
    /// A_F/s, e a armadura mínima de 0,2 % (0,1 % com nervuras transversais) da área de cisalhamento (L.5.3.6).
    /// </summary>
    /// <param name="beam">Viga.</param>
    /// <param name="r">Resultado de <see cref="Resistance"/> (usa b e ΣQ_Rd).</param>
    /// <param name="surface">Superfície de cisalhamento.</param>
    /// <param name="length">L_m, do momento máximo ao momento nulo (m).</param>
    /// <param name="transverseSteel">A_s/s, armadura de costura por metro (m²/m).</param>
    /// <param name="rebarFy">f_ys (kN/m²).</param>
    /// <param name="tensionRebar">A_long, armadura longitudinal tracionada entre as seções (m²); 0 no momento positivo usual.</param>
    /// <param name="negativeRegion">Verdadeiro na região de momento negativo.</param>
    /// <param name="deckAreaPerLength">A_F/s, fôrma contínua com nervuras perpendiculares (m²/m).</param>
    /// <param name="deckFy">f_yF da fôrma (kN/m²).</param>
    public static CalcStep SlabLongitudinalShear(CompositeBeam beam, CompositeBeamResult r, ShearSurface surface, double length, double transverseSteel, double rebarFy,
        double tensionRebar = 0, bool negativeRegion = false, double deckAreaPerLength = 0, double deckFy = 0)
    {
        ArgumentNullException.ThrowIfNull(r);
        ArgumentNullException.ThrowIfNull(surface);
        Nbr8800.Positive(length, rebarFy);
        var slab = beam.Slab;
        var fcd = slab.Fck / Nbr8800.GammaC;
        var fsd = rebarFy / Nbr8800.GammaS;
        var fyFd = deckFy / Nbr8800.GammaA1;
        var fckMpa = slab.Fck / 1000;
        var fctk = 0.21 * Math.Pow(fckMpa, 2.0 / 3.0) * 1000;
        var eta = 0.3 + 0.7 * Math.Min(slab.Density, 2400) / 2400;
        var side = beam.Span / 8;
        var b1 = Math.Max(Math.Min(side, beam.LeftWidth), Math.Min(side, beam.RightWidth));
        var b2 = Math.Min(Math.Min(side, beam.LeftWidth), Math.Min(side, beam.RightWidth));
        var n = 2 * b1 / (b1 + b2);
        var sumQ = Math.Min(r.ConnectorForce, r.FullInteractionForce);
        var vsd = (n * sumQ - tensionRebar * fsd - (negativeRegion ? 0 : 0.85 * slab.EtaC * fcd * surface.CompressedConcreteArea)) / length;
        var acv = surface.ConcreteAreaPerLength;
        var vMax = 0.2 * eta * acv * slab.EtaC * fcd + 1.2 * deckAreaPerLength * fyFd;
        var vrd = Math.Min(vMax, 0.6 * eta * acv * fctk / Nbr8800.GammaC + transverseSteel * fsd + 2 * deckAreaPerLength * fyFd);
        var minimumRatio = slab.Kind == SlabKind.DeckPerpendicular ? 0.001 : 0.002;
        var minimumOk = transverseSteel >= minimumRatio * acv;
        var ok = vsd <= vrd && minimumOk;
        return new CalcStep
        {
            Id = "nbr8800.mista.costura",
            Title = $"Cisalhamento longitudinal da laje, seções {surface.Name}",
            Formula = "v_Sd ≤ v_Rd = 0,6·η·(A_cv/s)·f_ctk,inf/γ_c + (A_s/s)·f_sd + 2·(A_F/s)·f_yFd ≤ 0,2·η·(A_cv/s)·η_c·f_cd + 1,2·(A_F/s)·f_yFd",
            Symbols = new[]
            {
                S("v_Sd", vsd, "kN/m", negativeRegion ? "(n·ΣQ − A_long·f_sd)/L_m" : "(n·ΣQ − A_long·f_sd − 0,85·η_c·f_cd·A_blc)/L_m"),
                S("n", n, "", "assimetria da largura efetiva"), S("η", eta, "", "concreto de densidade normal = 1"), S("f_ctk,inf", fctk, "kN/m²", "0,21·f_ck^(2/3)"),
                S("A_cv/s", acv, "m²/m", "área de cisalhamento"), S("A_s/s", transverseSteel, "m²/m", "armadura de costura"), S("v_Rd,max", vMax, "kN/m", "limite"),
            },
            Value = vrd,
            Unit = "kN/m",
            Norm = Nbr8800.Ref("L.5.3.4 a L.5.3.6"),
            Verdict = new TrailVerdict(ok, vsd / vrd),
            Comment = minimumOk ? null : $"Armadura de costura abaixo do mínimo de {minimumRatio * 100:0.#} % da área de cisalhamento (L.5.3.6).",
        };
    }

    /// <summary>
    /// Conector em perfil U (L.8.2.2): laminado, Q_Rd = 0,3·(t_fcs + 0,5·t_wcs)·L_cs·√(f_ck·E_c)/γ_cs; formado a frio, com
    /// t_fcs = t_wcs = t e as recomendações de L.8.2.2.2 (t ≥ 4,75 mm, altura ≥ max(75 mm; 12,5·t), mesa ≥ max(40 mm; 6·t)).
    /// </summary>
    public static CalcStep ChannelConnector(double flangeThickness, double webThickness, double length, CompositeSlab slab, bool coldFormed = false, double height = 0.075, double flangeWidth = 0.04)
    {
        ArgumentNullException.ThrowIfNull(slab);
        Nbr8800.Positive(flangeThickness, webThickness, length);
        var qrd = 0.3 * (flangeThickness + 0.5 * webThickness) * length * Math.Sqrt(slab.Fck * slab.Ec) / StudConnector.GammaCs;
        var ok = !coldFormed || (flangeThickness >= 0.00475 - 1e-9 && height >= Math.Max(0.075, 12.5 * flangeThickness) - 1e-9 && flangeWidth >= Math.Max(0.04, 6 * flangeThickness) - 1e-9);
        return new CalcStep
        {
            Id = "nbr8800.mista.conectoru",
            Title = coldFormed ? "Conector em perfil U formado a frio" : "Conector em perfil U laminado",
            Formula = "Q_Rd = 0,3·(t_fcs + 0,5·t_wcs)·L_cs·√(f_ck·E_c)/γ_cs",
            Symbols = new[] { S("t_fcs", flangeThickness, "m", "mesa"), S("t_wcs", webThickness, "m", "alma"), S("L_cs", length, "m", "comprimento") },
            Value = qrd,
            Unit = "kN",
            Norm = Nbr8800.Ref(coldFormed ? "L.8.2.2.2" : "L.8.2.2.1"),
            Verdict = new TrailVerdict(ok, ok ? 0 : double.PositiveInfinity),
            Comment = ok ? null : "Fora das recomendações de L.8.2.2.2 para U formado a frio.",
        };
    }

    /// <summary>Linha neutra plástica no perfil (L.6.3.1.1.1-b) e os centros das partes comprimida e tracionada.</summary>
    internal static (double Yp, double Yc, double Yt) PlasticAxis(ISection s, double cad, double fyd, double aaf, double aaw) => PlasticAxis(Plates.Of(s), cad, fyd);

    /// <summary>Mesma conta com a mesa superior e a inferior diferentes (o comprimido parte da mesa superior).</summary>
    internal static (double Yp, double Yc, double Yt) PlasticAxis(Plates s, double cad, double fyd)
    {
        var hw = s.H;
        var aaf = s.Bft * s.Tft;
        var aaw = hw * s.Tw;
        double yp, compressedArea, compressedMoment;
        if (cad <= aaf * fyd)
        {
            yp = cad / (aaf * fyd) * s.Tft;
            compressedArea = s.Bft * yp;
            compressedMoment = compressedArea * yp / 2;
        }
        else
        {
            var webDepth = hw * (cad - aaf * fyd) / (aaw * fyd);
            yp = s.Tft + webDepth;
            compressedArea = aaf + webDepth * s.Tw;
            compressedMoment = aaf * s.Tft / 2 + webDepth * s.Tw * (s.Tft + webDepth / 2);
        }

        var yc = compressedMoment / compressedArea;

        // Parte tracionada: o restante do perfil de chapas, medido a partir da face inferior.
        var afb = s.Bfb * s.Tfb;
        var plateArea = aaf + afb + aaw;
        var totalMomentFromBottom = afb * s.Tfb / 2 + aaw * (s.Tfb + hw / 2) + aaf * (s.D - s.Tft / 2);
        var compressedFromBottom = compressedArea * (s.D - yc);
        var yt = (totalMomentFromBottom - compressedFromBottom) / (plateArea - compressedArea);
        return (yp, yc, yt);
    }

    /// <summary>Seção homogeneizada sem concreto tracionado: inércia e módulo inferior (L.5.2.1).</summary>
    internal static (double I, double WBottom, double WTop) Homogenized(ISection s, double b, double tc, double hf, double alphaE) =>
        Homogenized(Plates.Of(s), b, tc, hf, alphaE);

    internal static (double I, double WBottom, double WTop) Homogenized(Plates s, double b, double tc, double hf, double alphaE)
    {
        var bc = b / alphaE;
        var top = s.D + hf; // face inferior da laje considerada, medida a partir da base do perfil
        var steelY = s.CentroidFromBottom;

        // Linha neutra: tenta toda a laje comprimida; se cair dentro da laje, refaz com a altura comprimida x.
        double y, concreteDepth;
        var aConcrete = bc * tc;
        y = (s.Area * steelY + aConcrete * (top + tc / 2)) / (s.Area + aConcrete);
        concreteDepth = tc;
        if (y > top)
        {
            // x da face superior da laje: bc·x²/2 = A_a·(top + tc − x − steelY)
            var c0 = s.Area * (top + tc - steelY);
            var x = (-s.Area + Math.Sqrt(s.Area * s.Area + 2 * bc * c0)) / bc;
            concreteDepth = Math.Min(x, tc);
            y = top + tc - concreteDepth;
        }

        var ac = bc * concreteDepth;
        var yc = top + tc - concreteDepth / 2;
        var i = s.Ix + s.Area * Math.Pow(y - steelY, 2) + bc * Math.Pow(concreteDepth, 3) / 12 + ac * Math.Pow(yc - y, 2);
        return (i, i / y, i / Math.Max(top + tc - y, 1e-9));
    }
}
