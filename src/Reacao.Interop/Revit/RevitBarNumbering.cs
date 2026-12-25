namespace Reacao.Interop.Revit;

/// <summary>Barra de uma folha, para receber o número dela.</summary>
/// <param name="Piece">A peça e a posição no Reação: barras da mesma posição ficam sempre com o mesmo número.</param>
/// <param name="Steel">CA-60 vem antes de CA-50, como na relação do aço das folhas do projeto de referência.</param>
/// <param name="Diameter">Bitola, em milímetros.</param>
/// <param name="Length">Comprimento de corte, em centímetros.</param>
/// <param name="Sides">Trechos retos, em centímetros, na ordem da barra.</param>
public sealed record RevitSheetBar(string Piece, int Steel, double Diameter, double Length, IReadOnlyList<double> Sides, bool Transverse);

/// <summary>Numeração em sequência das barras de uma folha: N1, N2… por aço, bitola e ordem de aparição, com o mesmo número nas iguais.</summary>
public static class RevitBarNumbering
{
    /// <summary>Diferença (cm) que ainda é a mesma barra: a tabela mostra centímetro inteiro.</summary>
    private const double Same = 0.5;

    /// <returns>O número de cada barra, na ordem dada.</returns>
    public static IReadOnlyList<int> Assign(IReadOnlyList<RevitSheetBar> bars)
    {
        ArgumentNullException.ThrowIfNull(bars);
        var groups = new List<List<int>>();
        // A bitola faz parte da posição: durante uma mudança, a mesma posição pode ter duas.
        foreach (var position in Enumerable.Range(0, bars.Count).GroupBy(i => (bars[i].Piece, bars[i].Steel, bars[i].Diameter)))
        {
            var first = bars[position.First()];
            if (groups.Find(g => Equal(bars[g[0]], first)) is { } equal)
                equal.AddRange(position);
            else
                groups.Add([.. position]);
        }

        var numbers = new int[bars.Count];
        foreach (var (group, number) in groups.OrderByDescending(g => bars[g[0]].Steel).ThenBy(g => bars[g[0]].Diameter).Select((g, i) => (g, i + 1)))
            group.ForEach(i => numbers[i] = number);
        return numbers;
    }

    private static bool Equal(RevitSheetBar a, RevitSheetBar b)
    {
        bool Sides(IEnumerable<double> other) => a.Sides.Zip(other).All(p => Math.Abs(p.First - p.Second) <= Same);
        return a.Steel == b.Steel && a.Transverse == b.Transverse && Math.Abs(a.Diameter - b.Diameter) < 0.01 && Math.Abs(a.Length - b.Length) <= Same
            && a.Sides.Count == b.Sides.Count && (Sides(b.Sides) || Sides(b.Sides.Reverse()));
    }
}
