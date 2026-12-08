using Reacao.Codes.Trail;
using static Reacao.Codes.Nbr.Nbr8800Compression;

namespace Reacao.Codes.Nbr;

/// <summary>
/// Perfil I ou H duplamente simétrico fletido em relação ao eixo de maior inércia (x). Unidades: m.
/// </summary>
/// <param name="D">Altura total d.</param>
/// <param name="Bf">Largura das mesas.</param>
/// <param name="Tf">Espessura das mesas.</param>
/// <param name="Tw">Espessura da alma.</param>
/// <param name="H">Altura da alma h: distância entre as faces internas das mesas nos soldados; menos os dois raios de concordância nos laminados.</param>
/// <param name="Area">Área bruta.</param>
/// <param name="Ix">Inércia em relação a x.</param>
/// <param name="Iy">Inércia em relação a y.</param>
/// <param name="J">Constante de torção.</param>
/// <param name="Wx">Módulo de resistência elástico em relação a x.</param>
/// <param name="Zx">Módulo de resistência plástico em relação a x.</param>
/// <param name="Welded">Verdadeiro para perfil soldado (FLM com kc).</param>
/// <param name="Channel">
/// Verdadeiro para perfil U fletido em relação a x, carregado pelo centro de cisalhamento (sem torção, Tabela D.1):
/// muda C_w e o λ da FLM (largura total da mesa).
/// </param>
public sealed record ISection(double D, double Bf, double Tf, double Tw, double H, double Area, double Ix, double Iy, double J, double Wx, double Zx, bool Welded = false, bool Channel = false)
{
    /// <summary>Constante de empenamento (D.2.8-a): I_y·(d − t_f)²/4 na seção I; a expressão própria no U.</summary>
    public double Cw => Channel
        ? Tf * Math.Pow(Bf - 0.5 * Tw, 3) * Math.Pow(D - Tf, 2) / 12
            * (3 * (Bf - 0.5 * Tw) * Tf + 2 * (D - Tf) * Tw) / (6 * (Bf - 0.5 * Tw) * Tf + (D - Tf) * Tw)
        : Iy * (D - Tf) * (D - Tf) / 4;

    /// <summary>Raio de giração em relação a y.</summary>
    public double Ry => Math.Sqrt(Iy / Area);

    /// <summary>Distância entre os centros das mesas, ho.</summary>
    public double Ho => D - Tf;

    /// <summary>
    /// Perfil I soldado de chapas (mesas iguais): propriedades geométricas calculadas, J pela soma de b·t³/3 das
    /// chapas.
    /// </summary>
    public static ISection Welded3Plates(double d, double bf, double tf, double tw)
    {
        var h = d - 2 * tf;
        var area = 2 * bf * tf + h * tw;
        var ix = (bf * Math.Pow(d, 3) - (bf - tw) * Math.Pow(h, 3)) / 12;
        var iy = 2 * tf * Math.Pow(bf, 3) / 12 + h * Math.Pow(tw, 3) / 12;
        var j = (2 * bf * Math.Pow(tf, 3) + h * Math.Pow(tw, 3)) / 3;
        var zx = bf * tf * (d - tf) + tw * h * h / 4;
        return new ISection(d, bf, tf, tw, h, area, ix, iy, j, 2 * ix / d, zx, Welded: true);
    }
}

/// <summary>Um estado-limite de flexão: parâmetro de esbeltez, limites, momentos e resistência.</summary>
public sealed record FlexureLimitState(string Name, double Lambda, double LambdaP, double LambdaR, double Mr, double Mcr, double Resistance, NormReference Reference);

/// <summary>Resultado da flexão: momento resistente de cálculo e o estado-limite que governa.</summary>
public sealed record FlexureResult(double Resistance, string Governing, IReadOnlyList<FlexureLimitState> States, CalcStep Trail);

/// <summary>Resultado do cisalhamento.</summary>
public sealed record ShearResult(double Resistance, double Lambda, double LambdaP, double LambdaR, CalcStep Trail);

/// <summary>
/// Barras fletidas pela NBR 8800:2024, 5.4 e Anexo D, para perfis I e H duplamente simétricos fletidos em relação ao
/// eixo de maior inércia, com alma não esbelta (h/tw ≤ 5,70·√(E/fy)): FLT, FLM e FLA (D.2.1, D.2.2, Tabela D.1 e
/// D.2.8), Cb (5.4.2.3-a) e força cortante (5.4.3.1). Unidades: kN e m.
/// </summary>
public static class Nbr8800Flexure
{
    /// <summary>Tensão residual nas mesas, 30 % de fy (D.2.8-e).</summary>
    public const double ResidualStressRatio = 0.30;

    /// <summary>
    /// Fator Cb para diagrama não uniforme (5.4.2.3-a), com Rm = 1 (seção duplamente simétrica). Momentos em módulo.
    /// </summary>
    public static double Cb(double mMax, double mA, double mB, double mC) =>
        12.5 * Math.Abs(mMax) / (2.5 * Math.Abs(mMax) + 3 * Math.Abs(mA) + 4 * Math.Abs(mB) + 3 * Math.Abs(mC));

    /// <summary>Momento fletor resistente de cálculo em relação a x.</summary>
    /// <param name="s">Perfil.</param>
    /// <param name="steel">Aço.</param>
    /// <param name="unbracedLength">Comprimento destravado Lb (m); 0 = contido lateralmente (sem FLT).</param>
    /// <param name="cb">Fator Cb.</param>
    /// <param name="moment">MSd (kN·m), para a conclusão na trilha.</param>
    /// <param name="stiffenerSpacing">Distância a entre enrijecedores transversais, só para o limite de h/tw da alma esbelta (E.5.3-b).</param>
    public static FlexureResult Resistance(ISection s, SteelGrade steel, double unbracedLength, double cb = 1.0, double? moment = null, double? stiffenerSpacing = null)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(steel);
        var fy = steel.Fy;
        var e = steel.E;
        var sigmaR = ResidualStressRatio * fy;
        var mpl = s.Zx * fy;
        var mr = (fy - sigmaR) * s.Wx;
        var root = new CalcStep
        {
            Id = "nbr8800.flexao",
            Title = "Momento fletor resistente de cálculo (eixo x)",
            Formula = "M_Rd = menor entre FLT, FLM e FLA, limitado a 1,50 · W · f_y / γ_a1",
            Unit = "kN·m",
            Norm = Nbr8800.Ref("5.4.2", "Tabela D.1"),
        };
        root.Add(new CalcStep
        {
            Id = "nbr8800.flexao.mpl",
            Title = "Momento de plastificação",
            Formula = "M_pl = Z_x · f_y",
            Symbols = new[] { S("Z_x", s.Zx, "m³", "módulo plástico"), S("f_y", fy, "kN/m²", "escoamento") },
            Value = mpl,
            Unit = "kN·m",
            Norm = Nbr8800.Ref("D.2.1"),
        });

        var states = new List<FlexureLimitState>();
        var webLambda = s.H / s.Tw;
        var webLimitR = 5.70 * steel.RootEOverFy;
        if (webLambda > webLimitR && s.Channel)
            throw new NotSupportedException("Perfil U de alma esbelta: o Anexo E trata só a seção I duplamente simétrica.");
        if (webLambda > webLimitR)
            return SlenderWeb(s, steel, unbracedLength, cb, moment, stiffenerSpacing, root);

        if (unbracedLength > 0)
        {
            var lambda = unbracedLength / s.Ry;
            var lp = 1.76 * steel.RootEOverFy;
            var beta1 = (fy - sigmaR) * s.Wx / (e * s.J);
            var lr = 1.38 * cb * Math.Sqrt(s.Iy * s.J) / (s.Ry * s.J * beta1)
                * Math.Sqrt(1 + Math.Sqrt(1 + 27 * s.Cw * beta1 * beta1 / (cb * cb * s.Iy)));
            var mcr = cb * Math.PI * Math.PI * e * s.Iy / (unbracedLength * unbracedLength)
                * Math.Sqrt(s.Cw / s.Iy * (1 + 0.039 * s.J * unbracedLength * unbracedLength / s.Cw));
            states.Add(State("FLT", lambda, lp, lr, mpl, mr, mcr, "D.2.1", root, "Flambagem lateral com torção",
                "λ = L_b / r_y; λ_r e M_cr de D.2.8-a)", S("L_b", unbracedLength, "m", "comprimento destravado"), S("C_b", cb, "", "fator de modificação")));
        }

        {
            var lambda = s.Channel ? s.Bf / s.Tf : s.Bf / (2 * s.Tf);
            var lp = 0.38 * steel.RootEOverFy;
            double lr, mcr;
            if (s.Welded)
            {
                var kc = Kc(s.H, s.Tw);
                lr = 0.95 * Math.Sqrt(e / ((fy - sigmaR) / kc));
                mcr = 0.90 * e * kc * s.Wx / (lambda * lambda);
            }
            else
            {
                lr = 0.83 * Math.Sqrt(e / (fy - sigmaR));
                mcr = 0.69 * e * s.Wx / (lambda * lambda);
            }

            states.Add(State("FLM", lambda, lp, lr, mpl, mr, mcr, "D.2.2", root, "Flambagem local da mesa comprimida",
                s.Welded ? "λ = b_f / (2·t_f); λ_r e M_cr de D.2.8-f) (soldado, com k_c)" : "λ = b_f / (2·t_f); λ_r e M_cr de D.2.8-f) (laminado)"));
        }

        states.Add(State("FLA", webLambda, 3.76 * steel.RootEOverFy, webLimitR, mpl, fy * s.Wx, double.NaN, "D.2.2", root, "Flambagem local da alma", "λ = h / t_w"));

        var cap = 1.5 * s.Wx * fy / Nbr8800.GammaA1;
        var governing = states.MinBy(st => st.Resistance)!;
        var resistance = Math.Min(governing.Resistance, cap);
        root.Value = resistance;
        root.Title += $": governa {(resistance < governing.Resistance ? "o limite de 5.4.2.2" : governing.Name)}";
        root.Verdict = moment is { } m ? Nbr8800.Verdict(m, resistance) : null;
        return new FlexureResult(resistance, resistance < governing.Resistance ? "5.4.2.2" : governing.Name, states, root);
    }

    /// <summary>
    /// Viga de alma esbelta (Anexo E, numeração impressa E.5 e E.6): perfil I soldado duplamente simétrico com
    /// h/tw acima de 5,70·√(E/fy). Escoamento da mesa tracionada (E.6.1), FLT (E.6.2-a) e FLM (E.6.3), com k_pg.
    /// </summary>
    private static FlexureResult SlenderWeb(ISection s, SteelGrade steel, double lb, double cb, double? moment, double? a, CalcStep root)
    {
        var fy = steel.Fy;
        var e = steel.E;
        var sigmaR = ResidualStressRatio * fy;
        var lambdaW = s.H / s.Tw;
        var limit = a is { } spacing && spacing / s.H <= 1.5 ? 11.7 * steel.RootEOverFy : 0.42 * e / fy;
        if (lambdaW > Math.Min(260, limit))
            throw new NotSupportedException($"h/tw = {lambdaW:0.#} acima do limite de E.5.3-b) ({Math.Min(260, limit):0.#}).");

        var afc = s.Bf * s.Tf;
        var ar = Math.Min(10, s.H * s.Tw / afc);
        var kpg = Math.Min(1.0, 1 - ar / (1200 + 300 * ar) * (lambdaW - 5.70 * steel.RootEOverFy));
        root.Title = "Momento fletor resistente de cálculo, viga de alma esbelta";
        root.Formula = "M_Rd = menor entre escoamento da mesa tracionada, FLT e FLM";
        root.Norm = Nbr8800.Ref("E.6");
        root.Add(new CalcStep
        {
            Id = "nbr8800.flexao.kpg",
            Title = "Redução pela alma esbelta",
            Formula = "k_pg = 1 − a_r/(1200 + 300·a_r) · (h_c/t_w − 5,70·√(E/f_y)) ≤ 1, a_r = h_c·t_w/A_fc ≤ 10",
            Symbols = new[] { S("a_r", ar, "", "alma sobre mesa comprimida"), S("h_c/t_w", lambdaW, "", "esbeltez da alma") },
            Value = kpg,
            Norm = Nbr8800.Ref("E.6.2"),
        });

        var my = kpg * fy * s.Wx;
        var mr = kpg * (fy - sigmaR) * s.Wx;
        var states = new List<FlexureLimitState>();
        var tension = s.Wx * fy / Nbr8800.GammaA1;
        root.Add(new CalcStep
        {
            Id = "nbr8800.flexao.mesatracionada",
            Title = "Escoamento da mesa tracionada",
            Formula = "M_Rd = W_xt · f_y / γ_a1",
            Value = tension,
            Unit = "kN·m",
            Norm = Nbr8800.Ref("E.6.1"),
        });
        states.Add(new FlexureLimitState("Escoamento da mesa tracionada", double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, tension, Nbr8800.Ref("E.6.1")));

        if (lb > 0)
        {
            // Mesa comprimida mais 1/3 da alma comprimida (h_c/2 na seção duplamente simétrica).
            var webPart = s.H / 6;
            var ryc = Math.Sqrt((s.Tf * Math.Pow(s.Bf, 3) / 12 + webPart * Math.Pow(s.Tw, 3) / 12) / (afc + webPart * s.Tw));
            var lambda = lb / ryc;
            var mcr = cb * kpg * Math.PI * Math.PI * e * s.Wx / (lambda * lambda);
            states.Add(State("FLT", lambda, 1.10 * steel.RootEOverFy, Math.PI * Math.Sqrt(e * cb / (fy - sigmaR)), my, mr, mcr, "E.6.2", root,
                "Flambagem lateral com torção (alma esbelta)", "λ = L_b / r_yc; M_y = k_pg·f_y·W_xc; M_cr = C_b·k_pg·π²·E·W_xc/λ²",
                S("r_yc", ryc, "m", "mesa comprimida mais 1/3 da alma comprimida"), S("C_b", cb, "", "fator de modificação")));
        }

        {
            var kc = Kc(s.H, s.Tw);
            var lambda = s.Bf / (2 * s.Tf);
            var mcr = 0.90 * kpg * e * kc * s.Wx / (lambda * lambda);
            states.Add(State("FLM", lambda, 0.38 * steel.RootEOverFy, 0.95 * Math.Sqrt(kc * e / (fy - sigmaR)), my, mr, mcr, "E.6.3", root,
                "Flambagem local da mesa comprimida (alma esbelta)", "λ = b_f/(2·t_f); M_cr = 0,90·k_pg·E·k_c·W_xc/λ²"));
        }

        var governing = states.MinBy(st => st.Resistance)!;
        root.Value = governing.Resistance;
        root.Title += $": governa {governing.Name}";
        root.Verdict = moment is { } m ? Nbr8800.Verdict(m, governing.Resistance) : null;
        return new FlexureResult(governing.Resistance, governing.Name, states, root);
    }

    internal static FlexureLimitState State(string name, double lambda, double lp, double lr, double mpl, double mr, double mcr,
        string item, CalcStep root, string title, string formula, params TrailSymbol[] extra)
    {
        double nominal;
        string branch;
        if (lambda <= lp)
        {
            nominal = mpl;
            branch = "λ ≤ λ_p: M_Rd = M_pl / γ_a1";
        }
        else if (lambda <= lr)
        {
            nominal = mpl - (mpl - mr) * (lambda - lp) / (lr - lp);
            branch = "λ_p < λ ≤ λ_r: M_Rd = [M_pl − (M_pl − M_r)·(λ − λ_p)/(λ_r − λ_p)] / γ_a1";
        }
        else
        {
            nominal = mcr;
            branch = "λ > λ_r: M_Rd = M_cr / γ_a1";
        }

        var resistance = nominal / Nbr8800.GammaA1;
        root.Add(new CalcStep
        {
            Id = "nbr8800.flexao." + name.ToLowerInvariant(),
            Title = $"{title} ({name})",
            Formula = $"{formula}; {branch}",
            Symbols = extra.Concat(new[]
            {
                S("λ", lambda, "", "parâmetro de esbeltez"), S("λ_p", lp, "", "limite de plastificação"), S("λ_r", lr, "", "limite de início de escoamento"),
                S("M_r", mr, "kN·m", "momento no início do escoamento"),
            }).Concat(double.IsNaN(mcr) ? Array.Empty<TrailSymbol>() : new[] { S("M_cr", mcr, "kN·m", "momento crítico elástico") }).ToArray(),
            Value = resistance,
            Unit = "kN·m",
            Norm = Nbr8800.Ref(item, "Tabela D.1"),
        });
        return new FlexureLimitState(name, lambda, lp, lr, mr, mcr, resistance, Nbr8800.Ref(item, "Tabela D.1"));
    }

    /// <summary>Força cortante resistente de cálculo de perfil I ou H em relação ao eixo de maior inércia (5.4.3.1).</summary>
    /// <param name="s">Perfil.</param>
    /// <param name="steel">Aço.</param>
    /// <param name="stiffenerSpacing">Distância entre enrijecedores transversais (m); nula = sem enrijecedores.</param>
    /// <param name="shear">VSd (kN), para a conclusão.</param>
    public static ShearResult Shear(ISection s, SteelGrade steel, double? stiffenerSpacing = null, double? shear = null)
    {
        var lambda = s.H / s.Tw;
        var kv = stiffenerSpacing is { } a && a / s.H <= 3 ? 5.0 + 5.0 / Math.Pow(a / s.H, 2) : 5.34;
        var lp = 1.10 * Math.Sqrt(kv * steel.E / steel.Fy);
        var lr = 1.37 * Math.Sqrt(kv * steel.E / steel.Fy);
        var aw = s.D * s.Tw;
        var vpl = 0.60 * aw * steel.Fy;
        var resistance = lambda <= lp ? vpl / Nbr8800.GammaA1
            : lambda <= lr ? lp / lambda * vpl / Nbr8800.GammaA1
            : 1.24 * Math.Pow(lp / lambda, 2) * vpl / Nbr8800.GammaA1;
        var step = new CalcStep
        {
            Id = "nbr8800.cortante",
            Title = "Força cortante resistente de cálculo",
            Formula = lambda <= lp ? "V_Rd = V_pl / γ_a1, V_pl = 0,60 · d · t_w · f_y"
                : lambda <= lr ? "V_Rd = (λ_p/λ) · V_pl / γ_a1" : "V_Rd = 1,24 · (λ_p/λ)² · V_pl / γ_a1",
            Symbols = new[] { S("λ", lambda, "", "h/t_w"), S("λ_p", lp, "", "1,10·√(k_v·E/f_y)"), S("λ_r", lr, "", "1,37·√(k_v·E/f_y)"), S("k_v", kv, "", "coeficiente de flambagem"), S("V_pl", vpl, "kN", "plastificação da alma") },
            Value = resistance,
            Unit = "kN",
            Norm = Nbr8800.Ref("5.4.3.1"),
            Verdict = shear is { } v ? Nbr8800.Verdict(v, resistance) : null,
        };
        return new ShearResult(resistance, lambda, lp, lr, step);
    }
}
