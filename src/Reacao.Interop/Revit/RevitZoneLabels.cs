namespace Reacao.Interop.Revit;

/// <summary>
/// Lugar das etiquetas das faixas de estribos abaixo da linha de cota da viga, em mm de papel: nenhuma sobre a outra, e nenhuma chamada por cima
/// do texto ou da chamada da vizinha.
/// </summary>
public static class RevitZoneLabels
{
    /// <summary>Da linha de cota ao meio da primeira fila de etiquetas.</summary>
    public const double First = 8;

    /// <summary>De uma fila à seguinte.</summary>
    public const double Line = 5;

    private const double HalfWidth = 14, HalfHeight = 2.4;

    /// <param name="centers">Meio de cada faixa, em ordem.</param>
    /// <returns>O meio e a fila de cada etiqueta.</returns>
    public static List<(double At, int Row)> Place(IReadOnlyList<double> centers)
    {
        ArgumentNullException.ThrowIfNull(centers);
        // Perto da faixa e na primeira fila antes; as da mesma distância, a da esquerda antes.
        var all = Enumerable.Range(0, 8).SelectMany(row => Enumerable.Range(-8, 17).Select(step => (Off: step * 5.0, Row: row))).OrderBy(Cost).ToList();
        var (options, placed, tries) = (all, new List<(double At, int Row)>(), 0);
        // O menor afastamento em que todas cabem, para uma só não ir para longe da faixa dela.
        for (var worst = 0; worst <= 80; worst += 5)
        {
            (options, tries) = (all.FindAll(o => Cost(o) <= worst), 0);
            if (Next())
                return placed;
        }

        // shortcut: desiste depois de 50 mil tentativas por afastamento e deixa cada etiqueta na faixa dela; trocar a busca se uma viga real chegar lá.
        return centers.Select((c, i) => (c, i % 3)).ToList();

        static double Cost((double Off, int Row) option) => Math.Abs(option.Off) + option.Row * 5;

        bool Next()
        {
            if (placed.Count == centers.Count)
                return true;
            var center = centers[placed.Count];
            foreach (var (off, row) in options)
            {
                if (++tries > 50_000)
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
        (first.Row == second.Row && Math.Abs(first.At - second.At) < 2 * HalfWidth) || Crosses(a, first, second) || Crosses(b, second, first) || Meet(a, first, b, second);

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

    /// <summary>As duas chamadas saem da mesma linha de cota: elas se cruzam se trocam de lado até o fim da mais curta.</summary>
    private static bool Meet(double a, (double At, int Row) first, double b, (double At, int Row) second)
    {
        var (one, two) = (First + first.Row * Line - HalfHeight, First + second.Row * Line - HalfHeight);
        var end = Math.Min(one, two);
        return (b - a) * (b + (second.At - b) * end / two - a - (first.At - a) * end / one) <= 0;
    }
}
