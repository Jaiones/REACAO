namespace Reacao.Codes.Concrete.Detailing;

/// <summary>Posição da lista de ferros: marca, diâmetro (m), quantidade e comprimento de cada barra (m).</summary>
public sealed record BarMark(string Mark, double Diameter, int Quantity, double Length)
{
    /// <summary>Comprimento total da posição, m.</summary>
    public double TotalLength => Quantity * Length;

    /// <summary>Massa da posição, kg, pela massa linear nominal π·φ²/4·7850 kg/m³ (8.3.3).</summary>
    public double Mass => TotalLength * BarSchedule.LinearMass(Diameter);
}

/// <summary>Resumo por diâmetro: comprimento total (m) e massa (kg).</summary>
public sealed record BarSummaryLine(double Diameter, double Length, double Mass);

/// <summary>
/// Lista de ferros e quantitativo de aço por diâmetro (relatório, sem prancha, conforme o CLAUDE.md). Massa específica
/// do aço de 7850 kg/m³ (ABNT NBR 6118:2023, 8.3.3). A perda de corte e dobra fica com quem chama.
/// </summary>
public static class BarSchedule
{
    /// <summary>Massa linear nominal, kg/m.</summary>
    public static double LinearMass(double diameter) => Math.PI * diameter * diameter / 4 * 7850;

    /// <summary>Resumo por diâmetro, do menor ao maior.</summary>
    public static IReadOnlyList<BarSummaryLine> Summary(IEnumerable<BarMark> marks) => marks
        .GroupBy(m => Math.Round(m.Diameter, 6))
        .OrderBy(g => g.Key)
        .Select(g => new BarSummaryLine(g.Key, g.Sum(m => m.TotalLength), g.Sum(m => m.Mass)))
        .ToList();

    /// <summary>Taxa de aço do elemento, kg/m³ de concreto.</summary>
    public static double Rate(IEnumerable<BarMark> marks, double concreteVolume) =>
        concreteVolume > 0 ? marks.Sum(m => m.Mass) / concreteVolume : throw new ArgumentException("Exige volume de concreto maior que zero.");
}
