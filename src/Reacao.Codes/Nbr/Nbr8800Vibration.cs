using Reacao.Codes.Trail;

namespace Reacao.Codes.Nbr;

/// <summary>
/// Vibração de piso pelo caminhar de pessoas, avaliação simplificada da NBR 8800:2024 (Anexo I, I.2 e I.4), no modo
/// controlado pelas vigas secundárias (modo A). Redação e fórmulas em notação própria.
/// </summary>
/// <param name="Span">Vão L_b da viga secundária (m).</param>
/// <param name="Spacing">Distância b entre vigas secundárias (m).</param>
/// <param name="BeamInertia">I_b da viga mista com o concreto não fissurado e E_c dinâmico (m⁴).</param>
/// <param name="SlabInertia">I_s da laje por metro de largura, dividido por α_E (m⁴/m).</param>
/// <param name="Mass">Massa m do piso na combinação frequente (kg/m²).</param>
/// <param name="FloorWidth">Largura do piso na direção das vigas principais, n_p·L_p (m): limita B_b.</param>
/// <param name="Damping">Razão de amortecimento crítico β, soma das parcelas da Tabela I.2.</param>
/// <param name="PeakLimit">Aceleração de pico-limite da Tabela I.3 (m/s²).</param>
/// <param name="E">Módulo de elasticidade do aço (kN/m²).</param>
/// <param name="EdgeFactor">k_b: 2,0 em geral; 1,0 na viga de borda de laje não ligada à fachada.</param>
public sealed record WalkingFloor(double Span, double Spacing, double BeamInertia, double SlabInertia, double Mass, double FloorWidth,
    double Damping, double PeakLimit, double E = 200e6, double EdgeFactor = 2.0);

/// <summary>Contas do Anexo I da NBR 8800:2024.</summary>
public static class Nbr8800Vibration
{
    /// <summary>Peso de uma pessoa P_0 (N).</summary>
    public const double PersonWeight = 750;

    /// <summary>Módulo dinâmico do concreto de densidade normal (kN/m²), permitido de forma simplificada.</summary>
    public const double DynamicConcreteModulus = 38e6;

    private const double Gravity = 9.81;

    /// <summary>
    /// Momento de inércia da seção mista transformada (aço + laje de largura <paramref name="width"/>, espessura
    /// <paramref name="slab"/> acima da fôrma de altura <paramref name="formHeight"/>), com α_E = E/E_c e concreto não fissurado.
    /// </summary>
    public static double CompositeInertia(double area, double inertia, double depth, double width, double slab, double formHeight, double alphaE)
    {
        var ac = width * slab / alphaE;
        var yc = depth + formHeight + slab / 2;
        var y = (area * depth / 2 + ac * yc) / (area + ac);
        return inertia + area * Math.Pow(depth / 2 - y, 2) + ac * slab * slab / 12 + ac * Math.Pow(yc - y, 2);
    }

    /// <summary>Frequência, massa modal e aceleração de pico do modo A, comparadas com a Tabela I.3.</summary>
    public static CalcStep Walking(WalkingFloor f)
    {
        ArgumentNullException.ThrowIfNull(f);
        Nbr8800.Positive(f.Span, f.Spacing, f.BeamInertia, f.SlabInertia, f.Mass, f.FloorWidth, f.Damping, f.PeakLimit, f.E);
        var e = f.E * 1000; // N/m²
        var w = f.Mass * Gravity; // N/m²
        var delta = w * f.Spacing / (384 * e) * (5 * Math.Pow(f.Span, 4) / f.BeamInertia + Math.Pow(f.Spacing, 3) / f.SlabInertia) * 1000; // mm
        var f0 = 18 / Math.Sqrt(delta);
        var bb = Math.Min(f.EdgeFactor * f.Span * Math.Pow(f.SlabInertia * f.Spacing / f.BeamInertia, 0.25), 2.0 / 3 * f.FloorWidth);
        var modal = 0.5 * f.Mass * f.Span * bb;
        var ap = 0.55 * PersonWeight * Math.Exp(-0.35 * f0) / (2 * modal * f.Damping);

        var root = new CalcStep
        {
            Id = "nbr8800.vibracao",
            Title = "Vibração do piso pelo caminhar de pessoas (modo das vigas secundárias)",
            Formula = "a_p = 0,55 · P_0 · e^(−0,35·f_0) / (2 · M · β) ≤ a_lim",
            Symbols = new[] { S("P_0", PersonWeight, "N", "peso de uma pessoa"), S("β", f.Damping, "", "amortecimento crítico (Tabela I.2)"), S("a_lim", f.PeakLimit, "m/s²", "Tabela I.3, pela ocupação") },
            Value = ap,
            Unit = "m/s²",
            Norm = Nbr8800.Ref("I.2.4"),
        };
        root.Add(new CalcStep
        {
            Id = "nbr8800.vibracao.delta",
            Title = "Deslocamento do piso para a frequência",
            Formula = "δ = m·g·b/(384·E) · (5·L_b⁴/I_b + b³/I_s)",
            Symbols = new[] { S("m", f.Mass, "kg/m²", "massa do piso, combinação frequente"), S("b", f.Spacing, "m", "entre vigas secundárias"), S("L_b", f.Span, "m", "vão da viga"), S("I_b", f.BeamInertia, "m⁴", "viga mista, E_c dinâmico"), S("I_s", f.SlabInertia, "m⁴/m", "laje por metro, dividida por α_E") },
            Value = delta,
            Unit = "mm",
            Norm = Nbr8800.Ref("I.2.2", "Tabela I.1"),
        });
        var freq = root.Add(new CalcStep
        {
            Id = "nbr8800.vibracao.f0",
            Title = "Frequência fundamental",
            Formula = "f_0 = 18/√δ ≥ 3 Hz",
            Value = f0,
            Unit = "Hz",
            Norm = Nbr8800.Ref("I.2.2"),
            Comment = f0 < 3 ? "Abaixo de 3 Hz o piso pode entrar em ressonância com o caminhar: exige a avaliação precisa (I.3)."
                : f0 > 9 ? "Acima de 9 Hz o método simplificado não se aplica; a aceleração abaixo é só indicativa." : null,
            Verdict = new TrailVerdict(f0 >= 3, 3 / f0),
        });
        root.Add(new CalcStep
        {
            Id = "nbr8800.vibracao.massa",
            Title = "Massa modal",
            Formula = "M = 0,5·m·L_b·B_b, B_b = k_b·L_b·(I_s·b/I_b)^0,25 ≤ (2/3)·n_p·L_p",
            Symbols = new[] { S("k_b", f.EdgeFactor, "", "2,0; 1,0 na borda sem fachada"), S("B_b", bb, "m", "largura colaborante"), S("n_p·L_p", f.FloorWidth, "m", "largura do piso") },
            Value = modal,
            Unit = "kg",
            Norm = Nbr8800.Ref("I.2.3"),
        });
        var u = Math.Max(ap / f.PeakLimit, freq.Verdict!.Utilization);
        root.Verdict = new TrailVerdict(u <= 1, u);
        return root;
    }

    /// <summary>
    /// Aceleração de pico de um modo vertical calculado pelo solver (passarela em treliça, piso fora do modo A): a expressão
    /// de I.2.4 com a frequência <paramref name="frequency"/> (Hz) e a massa modal <paramref name="modalMass"/> (kg) do modo
    /// com o maior deslocamento vertical igual a 1, no lugar das estimativas de I.2.2 e I.2.3; f_0 ≥ 3 Hz como em I.2.2.
    /// </summary>
    public static CalcStep Mode(double frequency, double modalMass, double damping, double peakLimit)
    {
        Nbr8800.Positive(frequency, modalMass, damping, peakLimit);
        var ap = 0.55 * PersonWeight * Math.Exp(-0.35 * frequency) / (2 * modalMass * damping);
        var u = Math.Max(ap / peakLimit, 3 / frequency);
        return new CalcStep
        {
            Id = "nbr8800.vibracao.modo",
            Title = "Vibração pelo caminhar de pessoas (modo vertical do cálculo modal)",
            Formula = "a_p = 0,55 · P_0 · e^(−0,35·f_0) / (2 · M · β) ≤ a_lim; f_0 ≥ 3 Hz",
            Symbols = new[]
            {
                S("f_0", frequency, "Hz", "frequência do modo vertical"), S("M", modalMass, "kg", "massa modal, deslocamento vertical máximo 1"),
                S("P_0", PersonWeight, "N", "peso de uma pessoa"), S("β", damping, "", "amortecimento crítico (Tabela I.2)"),
                S("a_lim", peakLimit, "m/s²", "aceleração-limite"),
            },
            Value = ap,
            Unit = "m/s²",
            Norm = Nbr8800.Ref("I.2.2", "I.2.4"),
            Comment = frequency < 3 ? "Abaixo de 3 Hz o piso pode entrar em ressonância com o caminhar: exige a avaliação precisa (I.3)."
                : frequency > 9 ? "Acima de 9 Hz o método simplificado não se aplica; a aceleração é só indicativa." : null,
            Verdict = new TrailVerdict(u <= 1, u),
        };
    }

    private static TrailSymbol S(string name, double value, string unit, string meaning) => new(name, value, unit, meaning);
}
