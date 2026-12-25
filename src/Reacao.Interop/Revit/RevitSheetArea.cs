namespace Reacao.Interop.Revit;

/// <summary>Retângulo do papel em milímetros, nas coordenadas da folha.</summary>
public readonly record struct RevitSheetArea(double X, double Y, double Width, double Height)
{
    /// <summary>Linha do carimbo em milímetros. As curvas entram pelo retângulo em volta delas.</summary>
    public readonly record struct Edge(double FromX, double FromY, double ToX, double ToY);

    /// <summary>
    /// O maior retângulo da folha sem nenhuma linha do carimbo dentro: o campo de desenho, sem a moldura e sem os quadros. Sem
    /// carimbo que se leia, ou se ele retalha a folha toda, valem as margens da ABNT, com 25 mm à esquerda e 10 mm nos outros lados.
    /// </summary>
    public static RevitSheetArea Free(RevitSheetArea sheet, IReadOnlyList<Edge> edges)
    {
        ArgumentNullException.ThrowIfNull(edges);
        const double Same = 0.1;
        var (left, right, bottom, top) = (sheet.X, sheet.X + sheet.Width, sheet.Y, sheet.Y + sheet.Height);
        var boxes = edges.Select(e => (X0: Math.Min(e.FromX, e.ToX), X1: Math.Max(e.FromX, e.ToX), Y0: Math.Min(e.FromY, e.ToY), Y1: Math.Max(e.FromY, e.ToY))).ToList();

        var levels = new List<double>();
        foreach (var y in boxes.SelectMany(b => new[] { b.Y0, b.Y1 }).Append(bottom).Append(top).Where(y => y >= bottom && y <= top).Order())
        {
            if (levels.Count == 0 || y - levels[^1] > Same)
                levels.Add(y);
        }

        var best = default(RevitSheetArea);
        for (var i = 0; i < levels.Count; i++)
        {
            for (var j = levels.Count - 1; j > i; j--)
            {
                var (low, height) = (levels[i], levels[j] - levels[i]);
                if (height * sheet.Width <= best.Width * best.Height)
                    break;
                var from = left;
                foreach (var (x0, x1) in boxes.Where(b => b.Y1 > low + Same && b.Y0 < levels[j] - Same).Select(b => (b.X0, b.X1)).Append((right, right)).OrderBy(b => b.Item1))
                {
                    var width = Math.Min(x0, right) - from;
                    if (width > 0 && width * height > best.Width * best.Height)
                        best = new(from, low, width, height);
                    from = Math.Max(from, x1);
                }
            }
        }

        var whole = best.Width >= sheet.Width - Same && best.Height >= sheet.Height - Same;
        return whole || best.Width * best.Height < 0.35 * sheet.Width * sheet.Height ? new(left + 25, bottom + 10, sheet.Width - 35, sheet.Height - 20) : best;
    }
}
