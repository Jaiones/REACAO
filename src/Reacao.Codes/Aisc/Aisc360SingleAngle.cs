using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;

namespace Reacao.Codes.Aisc;

/// <summary>ANSI/AISC 360-22, usada só onde a NBR 8800:2024 não tem procedimento (complemento, com nota na trilha).</summary>
public static class Aisc360
{
    /// <summary>Código.</summary>
    public const string Code = "ANSI/AISC 360";

    /// <summary>Edição.</summary>
    public const string Edition = "2022";

    /// <summary>Referência a um item.</summary>
    public static NormReference Ref(string item) => new(Code, Edition, item);
}

/// <summary>
/// Cantoneira simples nos eixos principais (m): área, raio de giração mínimo r_z, espessura, abas, módulos elásticos
/// mínimos W1 (eixo maior) e W2 (eixo menor) e β_w do comentário de F10 (zero na cantoneira de abas iguais).
/// </summary>
public sealed record SingleAngleProperties(double Area, double Rz, double T, double LongLeg, double ShortLeg, double W1, double W2, double BetaW);

/// <summary>
/// Flexão de cantoneira simples pela AISC 360-22, F10, com a resistência de cálculo M_n/γ_a1 (γ_a1 da NBR 8800, 1,10),
/// para manter a mesma ponderação da fachada. F10.1 escoamento, F10.2 flambagem lateral com torção (eixo maior) e F10.3
/// flambagem local da aba.
/// </summary>
public static class Aisc360SingleAngle
{
    /// <summary>
    /// Em torno do eixo principal maior. O β_w entra com o sinal que dá o menor M_cr, porque a fachada não sabe qual aba
    /// fica comprimida; a aba que governa a flambagem local é a maior, com W1 (a favor da segurança).
    /// </summary>
    public static FlexureResult Major(SingleAngleProperties a, SteelGrade g, double unbracedLength, double cb = 1.0, double? moment = null)
    {
        ArgumentNullException.ThrowIfNull(a);
        var my = g.Fy * a.W1;
        var root = Root("Momento fletor resistente de cálculo, cantoneira simples no eixo principal maior");
        var states = new List<FlexureLimitState> { State("Escoamento", 1.5 * my, "F10.1", root, "M_n = 1,5·M_y", S("M_y", my, "kN·m", "momento de início do escoamento, f_y·W_1")) };
        if (unbracedLength > 0)
        {
            var x = 4.4 * Math.Abs(a.BetaW) * a.Rz / (unbracedLength * a.T);
            var mcr = 9 * g.E * a.Area * a.Rz * a.T * cb / (8 * unbracedLength) * (Math.Sqrt(1 + x * x) - x);
            var mn = my / mcr <= 1 ? Math.Min((1.92 - 1.17 * Math.Sqrt(my / mcr)) * my, 1.5 * my) : (0.92 - 0.17 * mcr / my) * mcr;
            states.Add(State("FLT", mn, "F10.2", root,
                "M_cr = 9·E·A·r_z·t·C_b/(8·L_b)·[√(1 + (4,4·β_w·r_z/(L_b·t))²) − 4,4·|β_w|·r_z/(L_b·t)]; M_y/M_cr ≤ 1: M_n = (1,92 − 1,17·√(M_y/M_cr))·M_y ≤ 1,5·M_y; senão M_n = (0,92 − 0,17·M_cr/M_y)·M_cr",
                S("M_cr", mcr, "kN·m", "momento elástico de flambagem lateral com torção"), S("L_b", unbracedLength, "m", "comprimento destravado"), S("β_w", a.BetaW, "m", "coeficiente de monossimetria")));
        }

        states.Add(LegBuckling(a.LongLeg / a.T, a.W1, g, root));
        return Finish(root, states, moment);
    }

    /// <summary>Em torno do eixo principal menor: escoamento e flambagem local da aba (sem flambagem lateral, F10).</summary>
    public static FlexureResult Minor(SingleAngleProperties a, SteelGrade g, double? moment = null)
    {
        ArgumentNullException.ThrowIfNull(a);
        var root = Root("Momento fletor resistente de cálculo, cantoneira simples no eixo principal menor");
        var states = new List<FlexureLimitState>
        {
            State("Escoamento", 1.5 * g.Fy * a.W2, "F10.1", root, "M_n = 1,5·f_y·W_2"),
            LegBuckling(a.LongLeg / a.T, a.W2, g, root),
        };
        return Finish(root, states, moment);
    }

    private static FlexureLimitState LegBuckling(double lambda, double w, SteelGrade g, CalcStep root)
    {
        var compact = 0.54 * g.RootEOverFy;
        var noncompact = 0.91 * g.RootEOverFy;
        var mn = lambda <= compact ? double.PositiveInfinity
            : lambda <= noncompact ? g.Fy * w * (2.43 - 1.72 * lambda * Math.Sqrt(g.Fy / g.E))
            : 0.71 * g.E / (lambda * lambda) * w;
        return State("FLA", mn, "F10.3", root,
            "b/t ≤ 0,54·√(E/f_y): não se aplica; ≤ 0,91·√(E/f_y): M_n = f_y·W·(2,43 − 1,72·(b/t)·√(f_y/E)); senão M_n = 0,71·E·W/(b/t)²",
            S("b/t", lambda, "", "aba maior sobre a espessura"));
    }

    private static TrailSymbol S(string name, double value, string unit, string meaning) => new(name, value, unit, meaning);

    private static CalcStep Root(string title) => new()
    {
        Id = "aisc360.flexao",
        Title = title,
        Formula = "M_Rd = menor M_n/γ_a1 entre os estados-limite de F10",
        Unit = "kN·m",
        Norm = Aisc360.Ref("F10"),
        Comment = "A NBR 8800:2024 não trata a flexão da cantoneira simples; complemento pela AISC 360-22 com γ_a1 da NBR.",
    };

    private static FlexureLimitState State(string name, double nominal, string item, CalcStep root, string formula, params TrailSymbol[] symbols)
    {
        var resistance = nominal / Nbr8800.GammaA1;
        if (!double.IsPositiveInfinity(resistance))
        {
            root.Add(new CalcStep
            {
                Id = "aisc360.flexao." + name.ToLowerInvariant(),
                Title = name,
                Formula = formula,
                Symbols = symbols,
                Value = resistance,
                Unit = "kN·m",
                Norm = Aisc360.Ref(item),
            });
        }

        return new FlexureLimitState(name, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, resistance, Aisc360.Ref(item));
    }

    private static FlexureResult Finish(CalcStep root, List<FlexureLimitState> states, double? moment)
    {
        var governing = states.MinBy(s => s.Resistance)!;
        root.Value = governing.Resistance;
        root.Title += $": governa {governing.Name}";
        root.Verdict = moment is { } m ? Nbr8800.Verdict(m, governing.Resistance) : null;
        return new FlexureResult(governing.Resistance, governing.Name, states, root);
    }
}
