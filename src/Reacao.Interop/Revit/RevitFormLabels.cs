namespace Reacao.Interop.Revit;

/// <summary>Etiqueta da planta de forma, com o tamanho e os lugares do meio dela, em milímetros de papel; o custo maior é o do lugar pior.</summary>
public sealed record RevitFormLabel(double Width, double Height, IReadOnlyList<(double X, double Y, double Cost)> Spots);

/// <summary>
/// Lugar das etiquetas da planta de forma: sempre encostadas na peça, a da viga ao longo dela, a do pilar num canto e a da laje dentro
/// dela, no lugar que não cobre outra etiqueta, peça ou linha.
/// </summary>
public static class RevitFormLabels
{
    private const double Beside = 1, Clear = 0.5;

    /// <summary>Etiqueta da viga de um ponto a outro do eixo: em cima ou à esquerda, no meio; se ali não dá, corre a viga ou troca de lado.</summary>
    public static RevitFormLabel OfBeam(double width, double height, (double X, double Y) from, (double X, double Y) to, double thickness)
    {
        var (dx, dy, x, y) = (to.X - from.X, to.Y - from.Y, (from.X + to.X) / 2, (from.Y + to.Y) / 2);
        var length = Math.Max(Math.Sqrt(dx * dx + dy * dy), 1e-6);
        (dx, dy) = (dx / length, dy / length);
        var (nx, ny) = (-dy, dx);
        if (Math.Abs(dy) > Math.Abs(dx) ? nx > 0 : ny < 0)
            (nx, ny) = (-nx, -ny);
        var away = thickness / 2 + Beside + (width * Math.Abs(nx) + height * Math.Abs(ny)) / 2;
        var steps = (int)(Math.Max(0, length - width * Math.Abs(dx) - height * Math.Abs(dy)) / 2);
        return new(width, height, [.. from step in Enumerable.Range(-steps, 2 * steps + 1) from side in new[] { 1, -1 }
            select (x + dx * step + nx * away * side, y + dy * step + ny * away * side, Math.Abs(step) * 0.1 + (side < 0 ? 5 : 0))]);
    }

    /// <summary>Tramos seguidos da mesma viga num só, mesmo com um pilar no meio.</summary>
    public static IReadOnlyList<((double X, double Y) From, (double X, double Y) To, double Thickness)> Joined(IReadOnlyList<((double X, double Y) From, (double X, double Y) To, double Thickness)> spans)
    {
        const double Column = 15, Aligned = 0.5;
        var (dx, dy) = (spans[0].To.X - spans[0].From.X, spans[0].To.Y - spans[0].From.Y);
        var length = Math.Max(Math.Sqrt(dx * dx + dy * dy), 1e-6);
        double Along((double X, double Y) p) => (p.X * dx + p.Y * dy) / length;
        double Across((double X, double Y) p) => (p.Y * dx - p.X * dy) / length;
        var joined = new List<((double X, double Y) From, (double X, double Y) To, double Thickness)>();
        foreach (var span in spans.Select(s => Along(s.From) <= Along(s.To) ? s : (From: s.To, To: s.From, s.Thickness)).OrderBy(s => Along(s.From)))
        {
            if (joined is [.., var last] && Along(span.From) - Along(last.To) < Column && Math.Abs(Across(span.From) - Across(last.To)) < Aligned && Math.Abs(Across(span.To) - Across(last.From)) < Aligned)
                joined[^1] = last with { To = span.To };
            else
                joined.Add(span);
        }

        return joined;
    }

    /// <summary>
    /// Trechos seguidos que levam o nome da viga, com o tramo mais comprido de cada um. O que outra seção separa leva o nome de novo, se for
    /// comprido o bastante para ele.
    /// </summary>
    /// <param name="spans">Tramos da mesma seção, do mais comprido ao mais curto.</param>
    public static IReadOnlyList<(int Longest, ((double X, double Y) From, (double X, double Y) To, double Thickness) Run)> Runs(IReadOnlyList<((double X, double Y) From, (double X, double Y) To, double Thickness)> spans)
    {
        ArgumentNullException.ThrowIfNull(spans);
        const double Name = 25;
        static double Distance((double X, double Y) a, (double X, double Y) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
        var all = Enumerable.Range(0, spans.Count).ToList();
        return [.. Joined(spans).Select(run => (Longest: all.FindIndex(i => ((spans[i].From.X + spans[i].To.X) / 2, (spans[i].From.Y + spans[i].To.Y) / 2) is var middle
                && Distance(run.From, middle) + Distance(middle, run.To) < Distance(run.From, run.To) + 0.5), run))
            .Where(r => r.Longest == 0 || (r.Longest > 0 && Distance(r.run.From, r.run.To) >= Name))];
    }

    /// <summary>Etiqueta da viga de vários tramos: a do primeiro ou, se ali não dá, a de outro em que o nome caiba.</summary>
    public static RevitFormLabel OfBeam(double width, double height, IReadOnlyList<((double X, double Y) From, (double X, double Y) To, double Thickness)> spans)
    {
        var first = OfBeam(width, height, spans[0].From, spans[0].To, spans[0].Thickness);
        return first with
        {
            Spots = [.. first.Spots, .. spans.Skip(1).Where(s => Math.Max(Math.Abs(s.To.X - s.From.X), Math.Abs(s.To.Y - s.From.Y)) >= Math.Max(width, height))
                .SelectMany(s => OfBeam(width, height, s.From, s.To, s.Thickness).Spots).Select(s => (s.X, s.Y, s.Cost + 10))]
        };
    }

    /// <summary>Etiqueta do pilar num dos quatro cantos, de preferência o de cima à direita.</summary>
    public static RevitFormLabel OfColumn(double width, double height, RevitSheetArea column) =>
        new(width, height, [.. from extra in new[] { 0.0, 2, 4 } from corner in new[] { (X: 1, Y: 1), (X: 1, Y: -1), (X: -1, Y: 1), (X: -1, Y: -1) }
            select (column.X + column.Width / 2 + corner.X * ((column.Width + width) / 2 + Beside + extra), column.Y + column.Height / 2 + corner.Y * ((column.Height + height) / 2 + Beside + extra),
                extra * 10 + (corner.X < 0 ? 2 : 0) + (corner.Y < 0 ? 1 : 0))]);

    /// <summary>Etiqueta fora da fundação, encostada num canto, de preferência o de cima à direita, ou correndo ao longo de um lado.</summary>
    public static RevitFormLabel OfFooting(double width, double height, RevitSheetArea footing) =>
        new(width, height, [.. from extra in new[] { 0.0, 3, 6, 9 } from step in Enumerable.Range(0, 9) from side in new[] { (X: 1, Y: 1), (X: 1, Y: -1), (X: -1, Y: 1), (X: -1, Y: -1) } from beside in new[] { false, true }
            let slide = 1 - step / 4.0
            select (footing.X + footing.Width / 2 + side.X * (beside ? (footing.Width + width) / 2 + Beside + extra : slide * (footing.Width - width) / 2),
                footing.Y + footing.Height / 2 + side.Y * (beside ? slide * (footing.Height - height) / 2 : (footing.Height + height) / 2 + Beside + extra),
                extra * 2 + step * 0.5 + (side.X < 0 ? 2 : 0) + (side.Y < 0 ? 1 : 0) + (beside ? 0.5 : 0))]);

    /// <summary>Etiqueta da laje dentro dela, o mais perto do meio que der.</summary>
    public static RevitFormLabel OfSlab(double width, double height, RevitSheetArea slab) =>
        new(width, height, [.. from i in Enumerable.Range(-6, 13) from j in Enumerable.Range(-6, 13)
            select (slab.X + slab.Width * (0.5 + i / 16.0), slab.Y + slab.Height * (0.5 + j / 16.0), (Math.Abs(i) + Math.Abs(j)) * 0.5)]);

    /// <summary>Faixa de um ponto a outro como retângulos: um só se é reta com o papel, vários na inclinada, que não ocupa o retângulo em volta dela.</summary>
    public static IEnumerable<RevitSheetArea> Strip((double X, double Y) from, (double X, double Y) to, double thickness)
    {
        var (dx, dy) = (to.X - from.X, to.Y - from.Y);
        var length = Math.Max(Math.Sqrt(dx * dx + dy * dy), 1e-6);
        var pieces = Math.Min(Math.Abs(dx), Math.Abs(dy)) < 0.5 ? 1 : (int)Math.Ceiling(length / 3);
        var (padX, padY) = (thickness / 2 * Math.Abs(dy) / length, thickness / 2 * Math.Abs(dx) / length);
        for (var i = 0; i < pieces; i++)
        {
            var (x0, x1) = (from.X + dx * i / pieces, from.X + dx * (i + 1) / pieces);
            var (y0, y1) = (from.Y + dy * i / pieces, from.Y + dy * (i + 1) / pieces);
            yield return new(Math.Min(x0, x1) - padX, Math.Min(y0, y1) - padY, Math.Abs(x1 - x0) + 2 * padX, Math.Abs(y1 - y0) + 2 * padY);
        }
    }

    /// <summary>Meio de cada etiqueta.</summary>
    /// <param name="pieces">Vigas, pilares e aberturas.</param>
    /// <param name="lines">Eixos e linhas de cota: cortar uma é melhor que cobrir uma peça.</param>
    public static IReadOnlyList<(double X, double Y)> Place(IReadOnlyList<RevitFormLabel> labels, IReadOnlyList<RevitSheetArea> pieces, IReadOnlyList<RevitSheetArea> lines)
    {
        ArgumentNullException.ThrowIfNull(labels);
        static RevitSheetArea At(RevitFormLabel label, (double X, double Y, double Cost) spot) => new(spot.X - label.Width / 2, spot.Y - label.Height / 2, label.Width, label.Height);
        // O que não anda conta uma vez só por lugar.
        var costs = labels.Select(l => l.Spots.Select(s => At(l, s) is var box
            ? s.Cost + 300 * pieces.Count(p => RevitSheetLayout.Touches(box, p, Clear)) + 100 * lines.Count(p => RevitSheetLayout.Touches(box, p, 0)) : 0).ToList()).ToList();
        var chosen = costs.ConvertAll(c => c.IndexOf(c.Min()));
        for (var (round, changed) = (0, true); changed && round < 8; round++)
        {
            changed = false;
            for (var i = 0; i < labels.Count; i++)
            {
                var others = labels.Select((l, k) => At(l, l.Spots[chosen[k]])).Where((_, k) => k != i).ToList();
                double Cost(int spot) => costs[i][spot] + 1000 * others.Count(o => RevitSheetLayout.Touches(At(labels[i], labels[i].Spots[spot]), o, Clear));
                var best = Enumerable.Range(0, costs[i].Count).MinBy(Cost);
                if (Cost(best) >= Cost(chosen[i]))
                    continue;
                (chosen[i], changed) = (best, true);
            }
        }

        return [.. labels.Select((l, i) => (l.Spots[chosen[i]].X, l.Spots[chosen[i]].Y))];
    }
}
