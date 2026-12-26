namespace Reacao.Codes.Concrete.Detailing;

/// <summary>
/// Preferência de espaçamento do escritório (estribos e barras de laje), aplicada por cima do máximo da norma: nunca
/// deixa a armadura abaixo da calculada.
/// </summary>
/// <param name="Step">Múltiplo do espaçamento, m.</param>
/// <param name="Min">Menor espaçamento preferido, m: abaixo dele, sobe a bitola quando ela pode subir.</param>
/// <param name="Max">Maior espaçamento, m; nulo = o da norma.</param>
public sealed record SpacingRule(double Step = 0.01, double Min = 0.05, double? Max = null)
{
    /// <summary>O espaçamento permitido (m) limitado ao máximo e descido ao múltiplo.</summary>
    public double Preferred(double allowed) => Math.Round(Math.Floor(Math.Min(allowed, Max ?? allowed) / Step + 1e-9) * Step, 4);

    /// <summary>
    /// <see cref="Preferred"/> quando ele respeita o mínimo; senão a segurança manda, e vale o cm inteiro logo abaixo do
    /// permitido, até 5 cm.
    /// </summary>
    public double Round(double allowed) => Preferred(allowed) is var s && s >= Math.Max(Min, 0.05) - 1e-9 ? s
        : Math.Max(Math.Floor(Math.Min(allowed, Max ?? allowed) * 100 + 1e-9) / 100, 0.05);
}
