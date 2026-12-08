using Reacao.Codes.Trail;
using static Reacao.Codes.Nbr.Nbr8800Compression;

namespace Reacao.Codes.Nbr;

/// <summary>Laje de concreto da viga mista (kN e m).</summary>
/// <param name="Thickness">Espessura tc: total na laje maciça; acima da fôrma ou da pré-laje nos demais casos.</param>
/// <param name="Fck">Resistência característica à compressão (kN/m²).</param>
/// <param name="Ec">Módulo de elasticidade do concreto (kN/m²), conforme a ABNT NBR 6118.</param>
/// <param name="FormHeight">Altura da fôrma de aço ou espessura da pré-laje, hF (0 na laje maciça).</param>
public sealed record CompositeSlab(double Thickness, double Fck, double Ec, double FormHeight = 0)
{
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
}

/// <summary>Viga mista biapoiada de alma cheia com perfil I duplamente simétrico (Anexo L).</summary>
/// <param name="Steel">Perfil de aço.</param>
/// <param name="Grade">Aço do perfil.</param>
/// <param name="Slab">Laje.</param>
/// <param name="Span">Vão entre linhas de centro dos apoios (m).</param>
/// <param name="LeftWidth">Metade da distância à viga adjacente de um lado, ou a distância à borda do balanço (m).</param>
/// <param name="RightWidth">O mesmo do outro lado (m).</param>
/// <param name="Stud">Conector.</param>
/// <param name="StudsPerHalfSpan">Conectores entre a seção de momento máximo e o apoio.</param>
/// <param name="Shored">Verdadeiro para construção escorada.</param>
public sealed record CompositeBeam(ISection Steel, SteelGrade Grade, CompositeSlab Slab, double Span, double LeftWidth, double RightWidth, StudConnector Stud, int StudsPerHalfSpan, bool Shored)
{
    /// <summary>βvm: 1,00 para vigas biapoiadas (L.6.3.1.1.1).</summary>
    public const double BetaVm = 1.0;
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
/// Vigas mistas de aço e concreto pela NBR 8800:2024, Anexo L, no caso biapoiado de alma cheia compacta
/// (h/tw ≤ 3,76·√(E/fy)) com perfil I duplamente simétrico: largura efetiva, conectores pino com cabeça, momento
/// resistente com interação completa ou parcial, grau mínimo de interação, momento de inércia efetivo, verificação
/// da construção não escorada e força cortante. Os itens seguem a numeração impressa do anexo (L.5 a L.8; o texto
/// da norma se refere a eles como L.1 a L.4). Unidades: kN e m.
/// </summary>
public static class Nbr8800CompositeBeam
{
    /// <summary>Calcula a viga mista.</summary>
    /// <param name="beam">Dados da viga.</param>
    /// <param name="moment">MSd positivo (kN·m): entra no grau mínimo de interação (c_r) e na conclusão.</param>
    public static CompositeBeamResult Resistance(CompositeBeam beam, double? moment = null)
    {
        ArgumentNullException.ThrowIfNull(beam);
        var s = beam.Steel;
        var g = beam.Grade;
        var slab = beam.Slab;
        Nbr8800.Positive(beam.Span, slab.Thickness, slab.Fck, slab.Ec, beam.Stud.Diameter, beam.Stud.Fu);
        var limit = 3.76 * g.RootEOverFy;
        if (s.H / s.Tw > limit)
            throw new NotSupportedException($"h/tw = {s.H / s.Tw:0.#} acima de 3,76·√(E/fy) = {limit:0.#}: viga mista pelas propriedades elásticas (L.6.3.1.2) ainda não implementada.");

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
        var aaf = s.Bf * s.Tf;
        var aaw = (d - 2 * s.Tf) * s.Tw;
        if (sumQ >= tadMax && ccdMax >= tadMax)
        {
            kind = 'a';
            var a = tadMax / (0.85 * eta * fcd * b);
            mrd = CompositeBeam.BetaVm * tadMax * (d / 2 + hf + tc - a / 2);
            root.Formula = "M_Rd = β_vm · T_ad · (d1 + h_F + t_c − a/2), a = T_ad / (0,85 · η_c · f_cd · b)";
            root.Symbols = new[] { S("T_ad", tadMax, "kN", "A_a · f_yd"), S("a", a, "m", "altura comprimida da laje"), S("d1", d / 2, "m", "centro do perfil à face superior") };
        }
        else
        {
            var full = sumQ >= ccdMax && tadMax >= ccdMax;
            kind = full ? 'b' : 'c';
            var ccd = full ? ccdMax : sumQ;
            var cad = 0.5 * (tadMax - ccd);
            var (yp, yc, yt) = PlasticAxis(s, cad, fyd, aaf, aaw);
            var a = ccd / (0.85 * eta * fcd * b);
            mrd = full
                ? CompositeBeam.BetaVm * (cad * (d - yt - yc) + ccd * (tc / 2 + hf + d - yt))
                : CompositeBeam.BetaVm * (cad * (d - yt - yc) + ccd * (tc - a / 2 + hf + d - yt));
            root.Formula = full
                ? "M_Rd = β_vm · [C_ad · (d − y_t − y_c) + C_cd · (t_c/2 + h_F + d − y_t)]"
                : "M_Rd = β_vm · [C_ad · (d − y_t − y_c) + C_cd · (t_c − a/2 + h_F + d − y_t)], C_cd = ΣQ_Rd";
            root.Symbols = new[] { S("C_cd", ccd, "kN", "compressão na laje"), S("C_ad", cad, "kN", "compressão no perfil"), S("y_p", yp, "m", "linha neutra plástica a partir do topo do perfil"), S("y_c", yc, "m", "centro da parte comprimida do perfil"), S("y_t", yt, "m", "centro da parte tracionada do perfil"), S("a", a, "m", "espessura efetiva da laje") };
        }

        root.Title += $" (caso {kind})";
        root.Value = mrd;
        root.Norm = Nbr8800.Ref($"L.6.3.1.1.1-{kind})");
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
        if (kind == 'c')
        {
            var cp = beam.Shored ? 1.0 : 0.85;
            var cr = Math.Max(0.7, moment is { } mm ? Math.Abs(mm) / mrd : 1.0);
            const double rho = 0.0; // perfil duplamente simétrico: A_fb = A_ft
            var eta0 = 1 - g.E / (580 * g.Fy) * (0.75 - 0.45 * rho - (0.030 - 0.015 * rho) * beam.Span);
            var etaLim = 0.4 * cr * (1 + 0.8 * rho);
            minimum = Math.Min(1.0, Math.Max(cp * cr * cr * eta0, etaLim));
            interactionStep.Add(new CalcStep
            {
                Id = "nbr8800.mista.interacao.minima",
                Title = "Grau mínimo de interação",
                Formula = "η_i ≥ c_p · c_r² · η0 ≥ η_lim, η0 = 1 − E/(580·f_y) · [0,75 − 0,45ρ − (0,030 − 0,015ρ)·L_e], η_lim = 0,4 · c_r · (1 + 0,8ρ)",
                Symbols = new[] { S("c_p", cp, "", beam.Shored ? "escorada" : "não escorada"), S("c_r", cr, "", "M_Sd/M_Rd, no mínimo 0,7"), S("η0", eta0, "", "grau básico"), S("η_lim", etaLim, "", "limite inferior"), S("L_e", beam.Span, "m", "trecho de momento positivo") },
                Value = minimum,
                Norm = Nbr8800.Ref("L.6.3.1.1.2"),
            });
            interactionStep.Verdict = new TrailVerdict(interaction + 1e-12 >= minimum, minimum / interaction);
        }

        // Momento de inércia efetivo (L.5.2.2.1) e módulo efetivo (L.6.3.1.2-b).
        var alphaE = g.E / slab.Ec;
        var (itr, witr) = Homogenized(s, b, tc, hf, alphaE);
        var (itrLong, _) = Homogenized(s, b, tc, hf, 3 * alphaE);
        var factor = Math.Sqrt(Math.Min(1.0, sumQ / fhd));
        var ief = s.Ix + factor * (itr - s.Ix);
        var iefLong = s.Ix + factor * (itrLong - s.Ix);
        var wef = s.Wx + factor * (witr - s.Wx);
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
    /// Disposições dos conectores pino com cabeça: espaçamento longitudinal entre 6·d e 8·(espessura total da laje)
    /// (L.8.3.3 e L.8.3.4) e diâmetro até 2,5·tf quando fora da alma (L.8.4.1).
    /// </summary>
    public static CalcStep StudLayout(CompositeBeam beam, double spacing, bool overWeb = false)
    {
        var d = beam.Stud.Diameter;
        var max = 8 * (beam.Slab.Thickness + beam.Slab.FormHeight);
        var min = 6 * d;
        var diameterOk = overWeb || d <= 2.5 * beam.Steel.Tf;
        var ok = spacing >= min && spacing <= max && diameterOk;
        return new CalcStep
        {
            Id = "nbr8800.mista.conectores.disposicao",
            Title = "Disposição dos conectores",
            Formula = "6·d ≤ s ≤ 8·h_laje; d ≤ 2,5·t_f (fora da alma)",
            Symbols = new[] { S("s", spacing, "m", "espaçamento ao longo do vão"), S("6·d", min, "m", "mínimo"), S("8·h_laje", max, "m", "máximo"), S("2,5·t_f", 2.5 * beam.Steel.Tf, "m", "diâmetro máximo") },
            Value = spacing,
            Unit = "m",
            Norm = Nbr8800.Ref("L.8.3.3, L.8.3.4 e L.8.4.1"),
            Verdict = new TrailVerdict(ok, ok ? Math.Max(min / spacing, spacing / max) : double.PositiveInfinity),
        };
    }

    /// <summary>Linha neutra plástica no perfil (L.6.3.1.1.1-b) e os centros das partes comprimida e tracionada.</summary>
    internal static (double Yp, double Yc, double Yt) PlasticAxis(ISection s, double cad, double fyd, double aaf, double aaw)
    {
        var hw = s.D - 2 * s.Tf;
        double yp, compressedArea, compressedMoment;
        if (cad <= aaf * fyd)
        {
            yp = cad / (aaf * fyd) * s.Tf;
            compressedArea = s.Bf * yp;
            compressedMoment = compressedArea * yp / 2;
        }
        else
        {
            var webDepth = hw * (cad - aaf * fyd) / (aaw * fyd);
            yp = s.Tf + webDepth;
            compressedArea = aaf + webDepth * s.Tw;
            compressedMoment = aaf * s.Tf / 2 + webDepth * s.Tw * (s.Tf + webDepth / 2);
        }

        var yc = compressedMoment / compressedArea;

        // Parte tracionada: o restante do perfil de chapas, medido a partir da face inferior.
        var plateArea = 2 * aaf + aaw;
        var totalMomentFromBottom = aaf * s.Tf / 2 + aaw * (s.Tf + hw / 2) + aaf * (s.D - s.Tf / 2);
        var compressedFromBottom = compressedArea * (s.D - yc);
        var yt = (totalMomentFromBottom - compressedFromBottom) / (plateArea - compressedArea);
        return (yp, yc, yt);
    }

    /// <summary>Seção homogeneizada sem concreto tracionado: inércia e módulo inferior (L.5.2.1).</summary>
    internal static (double I, double WBottom) Homogenized(ISection s, double b, double tc, double hf, double alphaE)
    {
        var bc = b / alphaE;
        var top = s.D + hf; // face inferior da laje considerada, medida a partir da base do perfil
        var steelY = s.D / 2;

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
        return (i, i / y);
    }
}
