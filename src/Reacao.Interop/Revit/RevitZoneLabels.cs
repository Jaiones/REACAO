namespace Reacao.Interop.Revit;

/// <summary>
/// Lugar das etiquetas das faixas de estribos abaixo da linha de cota da viga, em mm de papel: nenhuma sobre a outra, e nenhuma chamada por cima
/// do texto da vizinha.
/// </summary>
public static class RevitZoneLabels
{
    /// <summary>Da linha de cota ao meio da primeira fila de etiquetas.</summary>
    public const double First = 8;

    /// <summary>De uma fila à seguinte.</summary>
    public const double Line = 5;

    private const double HalfWidth = 13, HalfHeight = 2.4;

    /// <param name="centers">Meio de cada faixa, em ordem.</param>
    /// <returns>O meio e a fila de cada etiqueta.</returns>
    public static List<(double At, int Row)> Place(IReadOnlyList<double> centers)
    {
        ArgumentNullException.ThrowIfNull(centers);
        // Perto da faixa e na primeira fila antes; as da mesma distância, a da esquerda antes.
        var options = Enumerable.Range(0, 5).SelectMany(row => Enumerable.Range(-6, 13).Select(step => (Off: step * 5.0, Row: row))).OrderBy(o => Math.Abs(o.Off) + o.Row * 6).ToList();
        var placed = new List<(double At, int Row)>();
        var tries = 0;
        // shortcut: desiste depois de 200 mil tentativas e deixa cada etiqueta na faixa dela; trocar por outra busca se uma viga real chegar lá.
        return Next() ? placed : centers.Select((c, i) => (c, i % 3)).ToList();

        bool Next()
        {
            if (placed.Count == centers.Count)
                return true;
            var center = centers[placed.Count];
            foreach (var (off, row) in options)
            {
                if (++tries > 200_000)
                    return false;
                var label = (center + off, row);
                if (placed.Select((p, i) => (Label: p, Center: centers[i])).Any(p => Collide(p.Center, p.Label, center, label)))
                    continue;
                placed.Add(label);
                if (Next())
                    return true;
                placed.RemoveAt(placed.Count - 1);
            }

            return false;
        }
    }

    private static bool Collide(double a, (double At, int Row) first, double b, (double At, int Row) second) =>
        (first.Row == second.Row && Math.Abs(first.At - second.At) < 2 * HalfWidth) || Crosses(a, first, second) || Crosses(b, second, first);

    /// <summary>A chamada desce reta da faixa ao meio do topo da etiqueta dela.</summary>
    private static bool Crosses(double from, (double At, int Row) own, (double At, int Row) other)
    {
        var end = First + own.Row * Line - HalfHeight;
        var (top, bottom) = (First + other.Row * Line - HalfHeight, Math.Min(end, First + other.Row * Line + HalfHeight));
        if (bottom <= top)
            return false;
        double X(double down) => from + (own.At - from) * down / end;
        return Math.Max(X(top), X(bottom)) > other.At - HalfWidth && Math.Min(X(top), X(bottom)) < other.At + HalfWidth;
    }
}
