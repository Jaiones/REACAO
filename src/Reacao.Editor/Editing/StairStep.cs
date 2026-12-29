using Reacao.Core.Model;

namespace Reacao.Editor.Editing;

/// <summary>
/// Medidas do degrau pela fórmula de Blondel, piso + 2 espelhos, com os limites da ABNT NBR 9050:2020, 6.8.2: soma de 63 a 65 cm,
/// piso de 28 a 32 cm e espelho de 16 a 18 cm. Conforto e segurança de uso: não muda o cálculo da estrutura.
/// </summary>
public static class StairStep
{
    // Folga de meio milímetro: 2,80 m em 16 espelhos dá medidas quebradas.
    private const double Gap = 0.0005;

    public static double Blondel(double riser, double tread) => tread + 2 * riser;

    public static bool BlondelOk(double riser, double tread) => Blondel(riser, tread) is >= 0.63 - Gap and <= 0.65 + Gap;

    /// <summary>A soma e os limites do piso e do espelho.</summary>
    public static bool Ok(double riser, double tread) =>
        BlondelOk(riser, tread) && riser is >= 0.16 - Gap and <= 0.18 + Gap && tread is >= 0.28 - Gap and <= 0.32 + Gap;

    /// <summary>
    /// Degrau que atende para o desnível do lance: de preferência só trocando o número de espelhos no mesmo comprimento; senão, o mais
    /// perto do lance de hoje, com o piso ajustado (o lance muda de comprimento). Nulo quando nenhum espelho de 16 a 18 cm divide o desnível.
    /// </summary>
    public static (int Risers, double Tread)? Suggest(StairRun s)
    {
        var rise = s.End.Z - s.Start.Z;
        var options = Enumerable.Range(2, Math.Max((int)(rise / 0.16) + 1, 1)).Where(n => rise / n is >= 0.16 - Gap and <= 0.18 + Gap).ToList();
        if (options.Count == 0)
            return null;
        return options.Select(n =>
        {
            var riser = rise / n;
            var now = s.Flight / (n - 1);
            var tread = Math.Clamp(now, Math.Max(0.28, 0.63 - 2 * riser), Math.Min(0.32, 0.65 - 2 * riser));
            return (Risers: n, Tread: Ok(riser, now) ? now : tread);
        }).MinBy(o => Math.Abs((o.Risers - 1) * o.Tread - s.Flight));
    }
}
