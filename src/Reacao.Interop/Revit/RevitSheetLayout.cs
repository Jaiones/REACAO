namespace Reacao.Interop.Revit;

/// <summary>Arranjo da folha pelo tamanho que cada desenho ficou tendo, em milímetros de papel: nada encosta em nada.</summary>
public static class RevitSheetLayout
{
    /// <summary>
    /// Quanto andar com cada bloco para caber no campo livre sem encostar nos outros. O que já está bom não sai do lugar; os outros vão ao
    /// lugar livre mais perto, de preferência de lado, para as vistas de uma fileira seguirem alinhadas.
    /// </summary>
    /// <param name="blocks">Os retângulos que andam juntos, como a vista e o título dela.</param>
    /// <returns>Nulo no bloco que não achou lugar.</returns>
    public static IReadOnlyList<(double X, double Y)?> Arrange(RevitSheetArea area, IReadOnlyList<IReadOnlyList<RevitSheetArea>> blocks, double gap)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        // Na ordem dada e, se faltar lugar, os maiores antes.
        var given = Place(area, blocks, Enumerable.Range(0, blocks.Count), gap);
        if (!given.Contains(null))
            return given;
        var larger = Place(area, blocks, Enumerable.Range(0, blocks.Count).OrderByDescending(i => blocks[i].Sum(r => r.Width * r.Height)), gap);
        return larger.Count(s => s is null) < given.Count(s => s is null) ? larger : given;
    }

    private static (double X, double Y)?[] Place(RevitSheetArea area, IReadOnlyList<IReadOnlyList<RevitSheetArea>> blocks, IEnumerable<int> order, double gap)
    {
        const double Slack = 1e-6;
        var shifts = new (double X, double Y)?[blocks.Count];
        var placed = new List<RevitSheetArea>();
        foreach (var i in order)
        {
            var block = blocks[i];
            var (left, right) = (area.X - block.Min(r => r.X), area.X + area.Width - block.Max(r => r.X + r.Width));
            var (down, up) = (area.Y - block.Min(r => r.Y), area.Y + area.Height - block.Max(r => r.Y + r.Height));
            // O lugar mais perto encosta na borda do campo ou na folga de um bloco já posto.
            var across = placed.SelectMany(p => block.SelectMany(r => new[] { p.X + p.Width + gap - r.X, p.X - gap - r.Width - r.X })).Append(0).Append(left).Append(right).Where(x => x >= left - Slack && x <= right + Slack);
            var along = placed.SelectMany(p => block.SelectMany(r => new[] { p.Y + p.Height + gap - r.Y, p.Y - gap - r.Height - r.Y })).Append(0).Append(down).Append(up).Where(y => y >= down - Slack && y <= up + Slack).ToList();
            foreach (var (x, y) in across.SelectMany(x => along.Select(y => (X: x, Y: y))).OrderBy(s => Math.Abs(s.X) + 2 * Math.Abs(s.Y)))
            {
                var moved = block.Select(r => Moved(r, x, y)).ToList();
                if (moved.Exists(m => placed.Exists(p => Touches(m, p, gap - Slack))))
                    continue;
                shifts[i] = (x, y);
                placed.AddRange(moved);
                break;
            }
        }

        return shifts;
    }

    /// <summary>
    /// Quanto andar com cada etiqueta que está sobre outro texto. Ela corre na direção do texto, junto da barra, e só se afasta dela
    /// alguns milímetros; se nada fica livre, vai aonde encosta em menos coisa.
    /// </summary>
    /// <param name="texts">Textos e marcas que não andam.</param>
    /// <param name="drawings">Desenhos em volta dos quais a etiqueta pode já estar, mas em que não deve entrar.</param>
    /// <param name="pieces">Peças e linhas de cota da planta de forma, de que a etiqueta sai mesmo que nasça em cima.</param>
    public static IReadOnlyList<(double X, double Y)> Separate(IReadOnlyList<(RevitSheetArea Box, bool Vertical)> labels, IReadOnlyList<RevitSheetArea> texts, IReadOnlyList<RevitSheetArea> drawings, double gap, IReadOnlyList<RevitSheetArea>? pieces = null)
    {
        ArgumentNullException.ThrowIfNull(labels);
        var shifts = new (double X, double Y)[labels.Count];
        var tries = (from along in Enumerable.Range(-15, 31) from away in Enumerable.Range(-3, 7) select (Along: along * 3.0, Away: away * 3.0))
            .OrderBy(t => Math.Abs(t.Along) / 3 + Math.Abs(t.Away)).ToList();
        for (var (round, changed) = (0, true); changed && round < 8; round++)
        {
            changed = false;
            for (var i = 0; i < labels.Count; i++)
            {
                var (box, vertical) = labels[i];
                var others = labels.Select((l, k) => Moved(l.Box, shifts[k].X, shifts[k].Y)).Where((_, k) => k != i).Concat(texts).ToList();
                // Do desenho em que a etiqueta já nasce, evita só o lado mais cheio, que é o da barra com a medida dela.
                var around = drawings.Select(d => Touches(box, d, 0) ? Fuller(d, box, vertical) : d).ToList();
                double Cost((double X, double Y) shift) => Moved(box, shift.X, shift.Y) is var at ? 1000 * others.Count(o => Touches(at, o, gap)) + 200 * (around.Count(d => Touches(at, d, 0)) + (pieces?.Count(p => Touches(at, p, gap)) ?? 0)) : 0;
                if (Cost(shifts[i]) == 0)
                    continue;
                var best = tries.Select(t => vertical ? (X: t.Away, Y: t.Along) : (X: t.Along, Y: t.Away)).MinBy(Cost);
                if (Cost(best) >= Cost(shifts[i]))
                    continue;
                (shifts[i], changed) = (best, true);
            }
        }

        return shifts;
    }

    /// <summary>Se os dois retângulos ficam a menos da folga um do outro.</summary>
    public static bool Touches(RevitSheetArea a, RevitSheetArea b, double gap) =>
        a.X < b.X + b.Width + gap && b.X < a.X + a.Width + gap && a.Y < b.Y + b.Height + gap && b.Y < a.Y + a.Height + gap;

    private static RevitSheetArea Fuller(RevitSheetArea drawing, RevitSheetArea label, bool vertical)
    {
        var (before, after) = vertical ? (label.X - drawing.X, drawing.X + drawing.Width - label.X - label.Width) : (label.Y - drawing.Y, drawing.Y + drawing.Height - label.Y - label.Height);
        var side = Math.Max(0, Math.Max(before, after));
        return vertical ? drawing with { X = before > after ? drawing.X : drawing.X + drawing.Width - side, Width = side }
            : drawing with { Y = before > after ? drawing.Y : drawing.Y + drawing.Height - side, Height = side };
    }

    private static RevitSheetArea Moved(RevitSheetArea r, double x, double y) => r with { X = r.X + x, Y = r.Y + y };
}
