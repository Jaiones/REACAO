using System.Globalization;
using System.Text.RegularExpressions;
using Reacao.Core.Model;
using Reacao.Editor.Document;

namespace Reacao.Editor.Editing;

/// <summary>Nomenclatura dos eixos ou níveis gerados.</summary>
public enum NamingStyle
{
    /// <summary>A, B, C… Z, AA, AB…</summary>
    Letters,

    /// <summary>1, 2, 3…</summary>
    Numbers,

    /// <summary>Prefixo e número: "P1", "Pav 2"…</summary>
    Prefixed,
}

/// <summary>
/// Gerador de eixos e níveis (item 12 da avaliação): espaçamentos escritos como "3x6 5 2x4,5" (três vãos de 6 m, um de
/// 5 m e dois de 4,5 m), a nomenclatura e a origem. Usado pela tela de eixos e níveis.
/// </summary>
public static partial class ReferenceGenerator
{
    [GeneratedRegex(@"^\s*(?:(\d+)\s*[x×*]\s*)?([0-9]+(?:[.,][0-9]+)?)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex Term();

    /// <summary>
    /// Lê os espaçamentos ("3x6 5 2x4,5" ou "6; 6; 6; 5"). Devolve nulo e a mensagem quando o texto não serve. Vazio dá
    /// lista vazia (um eixo só, na origem).
    /// </summary>
    public static (IReadOnlyList<double>? Spacings, string? Error) ParseSpacings(string text)
    {
        var list = new List<double>();
        foreach (var raw in (text ?? "").Split([' ', ';', '\t', '+'], StringSplitOptions.RemoveEmptyEntries))
        {
            var m = Term().Match(raw);
            if (!m.Success)
                return (null, $"Não entendi \"{raw}\". Use, por exemplo, 3x6 5 2x4,5.");
            var count = m.Groups[1].Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 1;
            var value = double.Parse(m.Groups[2].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
            if (value <= 0 || count < 1 || count > 500)
                return (null, $"Espaçamento inválido: \"{raw}\".");
            list.AddRange(Enumerable.Repeat(value, count));
        }

        return list.Count > 1000 ? (null, "Espaçamentos demais (máximo 1000).") : (list, null);
    }

    /// <summary>Posições acumuladas a partir da origem: origem, origem + s1, origem + s1 + s2…</summary>
    public static IReadOnlyList<double> Positions(double origin, IReadOnlyList<double> spacings)
    {
        var list = new List<double> { origin };
        foreach (var s in spacings)
            list.Add(Math.Round(list[^1] + s, 9)); // sem o resto da soma (19,650000000000002): os nós caem na cota digitada
        return list;
    }

    /// <summary>Nome do item <paramref name="index"/> (0, 1, 2…) a partir do primeiro nome dado.</summary>
    public static string Name(NamingStyle style, int index, string first, string prefix = "")
    {
        switch (style)
        {
            case NamingStyle.Letters:
                var start = Letters(first) ?? 0;
                return ToLetters(start + index);
            case NamingStyle.Numbers:
                var n = int.TryParse(first, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 1;
                return (n + index).ToString(CultureInfo.InvariantCulture);
            default:
                var p = int.TryParse(first, NumberStyles.Integer, CultureInfo.InvariantCulture, out var q) ? q : 1;
                return prefix + (p + index).ToString(CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// Eixos paralelos a Y (em posições de X) ou a X (em posições de Y), com a extensão dada. Ex.: eixos 1, 2, 3 em
    /// X = 0, 6, 12, de Y = −1 a Y = 19.
    /// </summary>
    public static IReadOnlyList<GridAxis> Axes(bool alongY, IReadOnlyList<double> positions, double from, double to,
        NamingStyle style, string first, string prefix = "") =>
        positions.Select((p, i) => alongY
            ? new GridAxis(Name(style, i, first, prefix), p, from, p, to)
            : new GridAxis(Name(style, i, first, prefix), from, p, to, p)).ToList();

    /// <summary>
    /// Gira os eixos de <paramref name="degrees"/> (anti-horário visto de +Z) em torno de (<paramref name="cx"/>,
    /// <paramref name="cy"/>): eixos inclinados pela tela (5.4d).
    /// </summary>
    public static IReadOnlyList<GridAxis> Rotate(IReadOnlyList<GridAxis> axes, double degrees, double cx, double cy)
    {
        if (degrees == 0)
            return axes;
        var (c, s) = (Math.Cos(degrees * Math.PI / 180), Math.Sin(degrees * Math.PI / 180));
        (double X, double Y) R(double x, double y) => (cx + c * (x - cx) - s * (y - cy), cy + s * (x - cx) + c * (y - cy));
        return axes.Select(a =>
        {
            var (x1, y1) = R(a.StartX, a.StartY);
            var (x2, y2) = R(a.EndX, a.EndY);
            return a with { StartX = x1, StartY = y1, EndX = x2, EndY = y2 };
        }).ToList();
    }

    /// <summary>Níveis nas cotas dadas. O primeiro pode ter um nome próprio ("Térreo").</summary>
    public static IReadOnlyList<Level> Levels(IReadOnlyList<double> elevations, NamingStyle style, string first, string prefix = "",
        string? groundName = null) =>
        elevations.Select((z, i) => new Level(i == 0 && !string.IsNullOrWhiteSpace(groundName) ? groundName.Trim() : Name(style, i, first, prefix), z)).ToList();

    /// <summary>
    /// Nomes repetidos (o núcleo exige nomes únicos de eixos e de níveis). Devolve o primeiro nome repetido ou nulo.
    /// </summary>
    public static string? Duplicate(IEnumerable<string> names) =>
        names.GroupBy(n => n, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1)?.Key;

    /// <summary>Troca os eixos e os níveis do documento (uma edição, com desfazer).</summary>
    public static EditCommand SetReferences(IReadOnlyList<GridAxis> axes, IReadOnlyList<Level> levels) =>
        new("edit.setReferences", d =>
        {
            if (Duplicate(axes.Select(a => a.Name)) is { } a)
                throw new InvalidOperationException($"Eixo repetido: {a}.");
            if (Duplicate(levels.Select(l => l.Name)) is { } l)
                throw new InvalidOperationException($"Nível repetido: {l}.");
            var next = d with { GridAxes = [.. axes], Levels = [.. levels.OrderBy(x => x.Elevation)] };
            var shift = LevelShifts(d, levels);
            if (shift.Count == 0)
                return next;
            var nodes = next.Nodes.SetItems(shift.Select(p => KeyValuePair.Create(p.Key, new Node(p.Key, d.Nodes[p.Key].X, d.Nodes[p.Key].Y, d.Nodes[p.Key].Z + p.Value))));
            return DrawEdits.SurfacesFollowNodes(next, next with { Nodes = nodes });
        });

    /// <summary>
    /// Nós que andam quando um nível muda de cota (mesmo nome, cota nova): os que estão na cota antiga vão junto, como no
    /// pé-direito do Eberick e do Revit. Sem isso, trocar 2,80 por 3,00 nos níveis mudava só a linha de referência, e a
    /// estrutura ficava na cota antiga sem aviso (passeio de revisão da casa, 02/01). Nó → quanto sobe (m).
    /// </summary>
    public static IReadOnlyDictionary<int, double> LevelShifts(ModelDocument d, IReadOnlyList<Level> levels)
    {
        var changed = d.Levels.Select(old => (old.Elevation, New: levels.FirstOrDefault(l => l.Name == old.Name)))
            .Where(x => x.New is not null && Math.Abs(x.New.Elevation - x.Elevation) > Classification.Tolerance)
            .Select(x => (From: x.Elevation, By: x.New!.Elevation - x.Elevation)).ToList();
        var result = new Dictionary<int, double>();
        if (changed.Count == 0)
            return result;
        foreach (var n in d.Nodes.Values)
            if (changed.FirstOrDefault(c => Math.Abs(n.Z - c.From) <= Classification.Tolerance) is { By: not 0 } c)
                result[n.Id] = c.By;
        return result;
    }

    /// <summary>Nome do nível na cota, se houver (tolerância de 1 mm).</summary>
    public static string? LevelAt(ModelDocument d, double z) =>
        d.Levels.FirstOrDefault(l => Math.Abs(l.Elevation - z) <= Classification.Tolerance)?.Name;

    private static int? Letters(string s)
    {
        s = (s ?? "").Trim().ToUpperInvariant();
        if (s.Length == 0 || s.Any(c => c is < 'A' or > 'Z'))
            return null;
        var n = 0;
        foreach (var c in s)
            n = n * 26 + (c - 'A' + 1);
        return n - 1;
    }

    private static string ToLetters(int index)
    {
        var s = "";
        index++;
        while (index > 0)
        {
            index--;
            s = (char)('A' + index % 26) + s;
            index /= 26;
        }

        return s;
    }
}
