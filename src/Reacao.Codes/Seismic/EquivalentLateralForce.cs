using Reacao.Codes.Trail;

namespace Reacao.Codes.Seismic;

/// <summary>Sistema estrutural para o período aproximado T_a = C_T·h_n^x (NBR 15421:2006, 9.2).</summary>
public enum PeriodSystem
{
    /// <summary>Forças sísmicas 100% resistidas por pórticos de aço momento-resistentes (C_T = 0,0724, x = 0,8).</summary>
    SteelMomentFrame,

    /// <summary>Forças sísmicas 100% resistidas por pórticos de concreto (C_T = 0,0466, x = 0,9).</summary>
    ConcreteMomentFrame,

    /// <summary>Forças resistidas em parte por pórticos de aço contraventados com treliças (C_T = 0,0731, x = 0,75).</summary>
    SteelBracedFrame,

    /// <summary>Todas as outras estruturas (C_T = 0,0488, x = 0,75).</summary>
    Other,
}

/// <summary>Elevação do modelo de forças equivalentes: altura acima da base h (m) e peso efetivo w (kN, 8.7.2).</summary>
public sealed record SeismicLevel(double Height, double Weight)
{
    /// <summary>Peso efetivo de 8.7.2: cargas permanentes mais 25% da carga acidental das áreas de armazenamento e estacionamento.</summary>
    public static SeismicLevel FromLoads(double height, double permanent, double storageLive = 0) => new(height, permanent + 0.25 * storageLive);
}

/// <summary>Resultado do método das forças horizontais equivalentes numa direção.</summary>
/// <param name="Period">Período T usado (s).</param>
/// <param name="Cs">Coeficiente de resposta sísmica C_s.</param>
/// <param name="BaseShear">Força horizontal total H = C_s·W (kN).</param>
/// <param name="K">Expoente de distribuição k.</param>
/// <param name="Forces">Força F_x de cada elevação, na ordem dada (kN).</param>
/// <param name="Trail">Trilha de cálculo.</param>
public sealed record EquivalentLateralForces(double Period, double Cs, double BaseShear, double K, IReadOnlyList<double> Forces, CalcStep Trail);

/// <summary>
/// Método das forças horizontais equivalentes da ABNT NBR 15421:2006 (seção 9, roteiro 7.2b): período aproximado e
/// seu limite (9.2), coeficiente de resposta sísmica e força horizontal total (9.1) e distribuição vertical (9.3).
/// A torção acidental (9.4.2) e os deslocamentos C_d/I (9.5) ficam com quem aplica as forças no modelo. Unidades: kN, m, s.
/// </summary>
public static class EquivalentLateralForce
{
    private static NormReference Ref(string item, string? table = null) => new("ABNT NBR 15421", "2006", item, table);

    private static TrailSymbol S(string name, double value, string unit, string meaning) => new(name, value, unit, meaning);

    /// <summary>T_a = C_T·h_n^x (9.2), com h_n a altura da estrutura acima da base (m).</summary>
    public static double ApproximatePeriod(PeriodSystem system, double height)
    {
        if (!(height > 0))
            throw new ArgumentOutOfRangeException(nameof(height), height, "A altura da estrutura precisa ser positiva.");
        var (ct, x) = system switch
        {
            PeriodSystem.SteelMomentFrame => (0.0724, 0.8),
            PeriodSystem.ConcreteMomentFrame => (0.0466, 0.9),
            PeriodSystem.SteelBracedFrame => (0.0731, 0.75),
            _ => (0.0488, 0.75),
        };
        return ct * Math.Pow(height, x);
    }

    /// <summary>C_up da Tabela 10 (zonas 2 a 4); nulo nas zonas 0 e 1, que a tabela não traz.</summary>
    public static double? PeriodLimitFactor(int zone) => zone switch
    {
        2 => 1.7,
        3 => 1.6,
        4 => 1.5,
        _ => null,
    };

    /// <summary>
    /// Período de projeto (9.2): o modal, limitado a C_up·T_a; sem o modal, T_a. Nas zonas 0 e 1 a Tabela 10 não dá
    /// C_up e o modal vale sem limite.
    /// </summary>
    public static double DesignPeriod(double approximatePeriod, int zone, double? modalPeriod = null) =>
        modalPeriod is { } t
            ? PeriodLimitFactor(zone) is { } cup ? Math.Min(t, cup * approximatePeriod) : t
            : approximatePeriod;

    /// <summary>
    /// C_s = 2,5·(a_gs0/g)/(R/I), até (a_gs1/g)/(T·R/I) e no mínimo 0,01 (9.1). R e I vêm do espectro
    /// (<see cref="Nbr15421Spectrum.System"/> e <see cref="Nbr15421Spectrum.Importance"/>).
    /// </summary>
    public static double ResponseCoefficient(Nbr15421Spectrum spectrum, double period)
    {
        ArgumentNullException.ThrowIfNull(spectrum);
        if (spectrum.Vertical)
            throw new ArgumentException("O método das forças horizontais equivalentes usa o espectro horizontal.", nameof(spectrum));
        var r = spectrum.System?.R ?? throw new ArgumentException("Informe o sistema sismo-resistente (R da Tabela 6).", nameof(spectrum));
        if (!(period > 0))
            throw new ArgumentOutOfRangeException(nameof(period), period, "O período precisa ser positivo.");
        var ri = r / spectrum.Importance;
        var g = Nbr15421Spectrum.Gravity;
        var cs = Math.Min(2.5 * spectrum.Ags0 / g / ri, spectrum.Ags1 / g / (period * ri));
        return Math.Max(cs, 0.01);
    }

    /// <summary>Expoente k de 9.3: 1 até 0,5 s, (T + 1,5)/2 até 2,5 s e 2 acima.</summary>
    public static double DistributionExponent(double period) => period <= 0.5 ? 1.0 : period >= 2.5 ? 2.0 : (period + 1.5) / 2;

    /// <summary>
    /// Forças horizontais equivalentes numa direção: H = C_s·W (9.1) e F_x = C_vx·H com C_vx = w_x·h_x^k/Σ w_i·h_i^k (9.3).
    /// </summary>
    public static EquivalentLateralForces Compute(Nbr15421Spectrum spectrum, IReadOnlyList<SeismicLevel> levels, double period)
    {
        ArgumentNullException.ThrowIfNull(levels);
        if (levels.Count == 0 || levels.Any(l => !(l.Height > 0) || !(l.Weight >= 0)))
            throw new ArgumentException("Cada elevação precisa de altura positiva e peso não negativo.", nameof(levels));
        var cs = ResponseCoefficient(spectrum, period);
        var w = levels.Sum(l => l.Weight);
        var h = cs * w;
        var k = DistributionExponent(period);
        var parts = levels.Select(l => l.Weight * Math.Pow(l.Height, k)).ToList();
        var sum = parts.Sum();
        var forces = parts.Select(p => sum > 0 ? p / sum * h : 0).ToList();

        var root = new CalcStep
        {
            Id = "nbr15421.forcas-equivalentes",
            Title = "Forças horizontais equivalentes",
            Formula = "H = C_s · W; F_x = w_x·h_x^k / Σ w_i·h_i^k · H",
            Symbols = new[] { S("T", period, "s", "período"), S("C_s", cs, "", "coeficiente de resposta sísmica"), S("W", w, "kN", "peso efetivo total (8.7.2)"), S("k", k, "", "expoente de distribuição") },
            Value = h,
            Unit = "kN",
            Norm = Ref("9.1"),
        };
        root.Add(new CalcStep
        {
            Id = "nbr15421.cs",
            Title = "Coeficiente de resposta sísmica",
            Formula = "C_s = 2,5·(a_gs0/g)/(R/I) ≤ (a_gs1/g)/(T·R/I), C_s ≥ 0,01",
            Symbols = new[] { S("a_gs0", spectrum.Ags0, "m/s²", "aceleração espectral em T = 0"), S("a_gs1", spectrum.Ags1, "m/s²", "aceleração espectral em T = 1 s"), S("R", spectrum.System!.R, "", "Tabela 6"), S("I", spectrum.Importance, "", "Tabela 4") },
            Value = cs,
            Norm = Ref("9.1"),
        });
        root.Add(new CalcStep
        {
            Id = "nbr15421.distribuicao",
            Title = "Distribuição vertical das forças",
            Formula = "F_x = C_vx · H",
            Comment = string.Join("; ", levels.Select((l, i) => $"h = {l.Height:0.##} m: F = {forces[i]:0.##} kN")),
            Value = forces.Sum(),
            Unit = "kN",
            Norm = Ref("9.3"),
        });
        return new EquivalentLateralForces(period, cs, h, k, forces, root);
    }
}
