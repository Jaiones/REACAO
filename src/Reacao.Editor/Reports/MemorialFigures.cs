using System.Globalization;
using System.Text;
using Reacao.Codes.Memorial;
using Reacao.Core.Model;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Reports;

/// <summary>
/// Figuras do memorial (pedido do coordenador, 26/12): vista do modelo, deformada da combinação de serviço com maior
/// deslocamento e diagramas da barra de maior aproveitamento de cada tipo, com escala e legenda. SVG só com rect, polygon,
/// line, circle e text, que o PDF direto também desenha; números dos atributos com ponto.
/// </summary>
public static class MemorialFigures
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");
    private const double Width = 480, Pad = 24, MaxPlot = 340;

    private static string F(double v) => v.ToString("0.#", CultureInfo.InvariantCulture);

    private static string E(string text) => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;"); // acentos ficam legíveis no HTML

    /// <summary>Capítulo "Figuras do modelo e dos resultados"; nulo sem barras.</summary>
    public static MemorialChapter? Chapter(StructuralModel model, ResultSet set, IReadOnlyList<ApostilaElement> elements)
    {
        if (model.Members.Count == 0)
            return null;
        var figures = new List<string> { ModelView(model) };
        if (Deformed(model, set) is { } deformed)
            figures.Add(deformed);
        figures.AddRange(Diagrams(model, set, elements));
        return new MemorialChapter("Figuras do modelo e dos resultados",
            ["Figuras geradas pelo programa a partir do modelo e do último cálculo. A deformada é ampliada pelo fator indicado; os diagramas usam os sinais do programa (N positivo = tração) e x a partir do nó inicial da barra."],
            []) { Figures = figures };
    }

    // Vista: elevação quando o modelo é plano na vertical, planta quando é plano na horizontal, isométrica no resto.
    private sealed record Projection(string Name, bool Scaled, Func<double, double, double, (double U, double V)> Of);

    private static Projection ViewOf(StructuralModel model)
    {
        var nodes = model.Nodes;
        double Span(Func<Node, double> f) => nodes.Count == 0 ? 0 : nodes.Max(f) - nodes.Min(f);
        var (sx, sy, sz) = (Span(n => n.X), Span(n => n.Y), Span(n => n.Z));
        var tiny = 1e-6 * Math.Max(1, Math.Max(sx, Math.Max(sy, sz)));
        if (sy <= tiny && model.Plates.Count == 0)
            return new("elevação XZ", true, (x, _, z) => (x, z));
        if (sx <= tiny && model.Plates.Count == 0)
            return new("elevação YZ", true, (_, y, z) => (y, z));
        if (sz <= tiny)
            return new("planta XY", true, (x, y, _) => (x, y));
        var c = Math.Cos(Math.PI / 6);
        return new("isométrica", false, (x, y, z) => ((x - y) * c, z - (x + y) / 2));
    }

    // Enquadramento: mesma escala nas duas direções, a figura com a largura fixa e a altura que couber.
    private sealed class Frame
    {
        private readonly double _u0, _v1, _scale;

        public Frame(IEnumerable<(double U, double V)> points, double top, double bottom)
        {
            var list = points.ToList();
            if (list.Count == 0)
                list.Add((0, 0));
            var (u0, u1, v0, v1) = (list.Min(p => p.U), list.Max(p => p.U), list.Min(p => p.V), list.Max(p => p.V));
            _scale = Math.Min((Width - 2 * Pad) / Math.Max(u1 - u0, 1e-6), MaxPlot / Math.Max(v1 - v0, 1e-6));
            _u0 = u0 - ((Width - 2 * Pad) / _scale - (u1 - u0)) / 2;
            _v1 = v1;
            Top = top;
            Height = top + (v1 - v0) * _scale + bottom + 2 * Pad;
        }

        public double Top { get; }

        public double Height { get; }

        public double Scale => _scale;

        public (double X, double Y) At((double U, double V) p) => (Pad + (p.U - _u0) * _scale, Top + Pad + (_v1 - p.V) * _scale);
    }

    private static string Color(Material m) => m.Kind switch
    {
        MaterialKind.Steel or MaterialKind.Aluminum => "#1f4e9a",
        MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete or MaterialKind.Masonry => "#777777",
        MaterialKind.Timber => "#8b5a2b",
        _ => "#000000",
    };

    private static string KindName(Material m) => m.Kind switch
    {
        MaterialKind.Steel => "aço",
        MaterialKind.Aluminum => "alumínio",
        MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete => "concreto",
        MaterialKind.Masonry => "alvenaria",
        MaterialKind.Timber => "madeira",
        _ => m.Name, // material sem tipo: o nome que o usuário deu
    };

    private static void Open(StringBuilder s, double height) =>
        s.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{F(Width)}\" height=\"{F(height)}\" viewBox=\"0 0 {F(Width)} {F(height)}\" font-size=\"10\">");

    private static void Text(StringBuilder s, double x, double y, string text, string anchor = "start", int size = 10, string? fill = null) =>
        s.Append($"<text x=\"{F(x)}\" y=\"{F(y)}\" font-size=\"{size}\" text-anchor=\"{anchor}\"{(fill is null ? "" : $" fill=\"{fill}\"")}>{E(text)}</text>");

    private static void Line(StringBuilder s, (double X, double Y) a, (double X, double Y) b, string stroke, double width = 1) =>
        s.Append($"<line x1=\"{F(a.X)}\" y1=\"{F(a.Y)}\" x2=\"{F(b.X)}\" y2=\"{F(b.Y)}\" stroke=\"{stroke}\" stroke-width=\"{F(width)}\"/>");

    // Barra de escala com 1, 2 ou 5 × 10ⁿ m, perto de um quarto da largura; vista isométrica não tem escala única.
    private static void ScaleBar(StringBuilder s, Frame frame, Projection view, StructuralModel model, double y)
    {
        if (!view.Scaled)
        {
            double Span(Func<Node, double> f) => model.Nodes.Max(f) - model.Nodes.Min(f);
            Text(s, Pad, y, $"Vista isométrica, sem escala. Dimensões totais: {N(Span(n => n.X))} × {N(Span(n => n.Y))} × {N(Span(n => n.Z))} m (X × Y × Z).");
            return;
        }

        var length = Nice((Width - 2 * Pad) / frame.Scale / 4);
        var w = length * frame.Scale;
        Line(s, (Pad, y - 3), (Pad + w, y - 3), "#000000", 2);
        Line(s, (Pad, y - 7), (Pad, y + 1), "#000000");
        Line(s, (Pad + w, y - 7), (Pad + w, y + 1), "#000000");
        Text(s, Pad + w + 6, y, $"{N(length)} m ({view.Name})");
    }

    private static double Nice(double v)
    {
        if (v <= 0 || double.IsNaN(v) || double.IsInfinity(v))
            return 1;
        var p = Math.Pow(10, Math.Floor(Math.Log10(v)));
        var m = v / p;
        return (m >= 5 ? 5 : m >= 2 ? 2 : 1) * p;
    }

    private static string N(double v) => v.ToString("0.##", PtBr);

    /// <summary>Vista do modelo: barras na cor do material, placas em cinza claro e apoios em triângulo; escala e legenda.</summary>
    public static string ModelView(StructuralModel model)
    {
        var view = ViewOf(model);
        var points = model.Nodes.Select(n => view.Of(n.X, n.Y, n.Z))
            .Concat(model.Plates.SelectMany(p => p.Outline.Select(v => view.Of(v.X, v.Y, v.Z))));
        var frame = new Frame(points, 16, 40);
        var s = new StringBuilder();
        Open(s, frame.Height);
        Text(s, Pad, 13, $"Figura: vista do modelo ({view.Name}), {model.Members.Count} barra(s), {model.Supports.Count} apoio(s)", size: 11);
        foreach (var p in model.Plates)
        {
            var pts = string.Join(" ", p.Outline.Select(v => frame.At(view.Of(v.X, v.Y, v.Z))).Select(q => $"{F(q.X)},{F(q.Y)}"));
            s.Append($"<polygon points=\"{pts}\" fill=\"#eeeeee\" stroke=\"#bbbbbb\" stroke-width=\"0.5\"/>");
        }

        foreach (var m in model.Members)
            Line(s, frame.At(view.Of(m.Start.X, m.Start.Y, m.Start.Z)), frame.At(view.Of(m.End.X, m.End.Y, m.End.Z)), Color(m.Material), 1.2);
        foreach (var sup in model.Supports)
        {
            var (x, y) = frame.At(view.Of(sup.Node.X, sup.Node.Y, sup.Node.Z));
            s.Append($"<polygon points=\"{F(x)},{F(y)} {F(x - 4)},{F(y + 7)} {F(x + 4)},{F(y + 7)}\" fill=\"#000000\"/>");
        }

        var bottom = frame.Height - 22;
        ScaleBar(s, frame, view, model, bottom);
        var x0 = Pad;
        foreach (var g in model.Members.GroupBy(m => KindName(m.Material)).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            Line(s, (x0, bottom + 13), (x0 + 16, bottom + 13), Color(g.First().Material), 2);
            Text(s, x0 + 20, bottom + 16, $"barras de {g.Key}");
            x0 += 30 + 6 * (g.Key.Length + 10);
        }

        s.Append($"<polygon points=\"{F(x0 + 4)},{F(bottom + 9)} {F(x0)},{F(bottom + 16)} {F(x0 + 8)},{F(bottom + 16)}\" fill=\"#000000\"/>");
        Text(s, x0 + 12, bottom + 16, "apoio");
        s.Append("</svg>");
        return s.ToString();
    }

    // Combinação da deformada: a de serviço (ELS) com o maior deslocamento de nó; sem ELS, a última; sem combinação, o caso.
    private static ResultState? DeformedState(StructuralModel model, ResultSet set)
    {
        var kinds = model.Combinations.GroupBy(c => c.Name).ToDictionary(g => g.Key, g => g.First().Kind);
        bool Service(ResultState s) => kinds.GetValueOrDefault(s.Name) is CombinationKind.ServiceQuasiPermanent or CombinationKind.ServiceFrequent or CombinationKind.ServiceRare;
        var states = set.States.Where(s => s.State is not null && s.Kind is ResultKind.Case or ResultKind.Combination).ToList();
        var pool = states.Where(Service).ToList() is { Count: > 0 } service ? service
            : states.Where(s => s.Kind == ResultKind.Combination).ToList() is { Count: > 0 } combos ? combos
            : states;
        return pool.MaxBy(s => model.Nodes.Max(n => Translation(s, n.Id)));
    }

    private static double Translation(ResultState s, int node)
    {
        try
        {
            var d = s.State!.Displacement(node);
            return Math.Sqrt(d.Ux * d.Ux + d.Uy * d.Uy + d.Uz * d.Uz);
        }
        catch (KeyNotFoundException)
        {
            return 0;
        }
    }

    /// <summary>Deformada ampliada sobre o modelo indeformado (cinza), com o fator, o maior deslocamento e a escala.</summary>
    public static string? Deformed(StructuralModel model, ResultSet set)
    {
        if (model.Nodes.Count == 0 || DeformedState(model, set) is not { } state)
            return null;
        var lines = new List<(Member M, (double X, double Y, double Z)[] Base, Vec3[] D)>();
        var (max, where) = (0.0, "");
        foreach (var m in model.Members)
        {
            if (ResultSampler.ElasticLine(state, m.Id, m.Length) is not { } d)
                continue;
            var n = d.Length - 1;
            var b = Enumerable.Range(0, d.Length).Select(i => (m.Start.X + (m.End.X - m.Start.X) * i / n, m.Start.Y + (m.End.Y - m.Start.Y) * i / n, m.Start.Z + (m.End.Z - m.Start.Z) * i / n)).ToArray();
            lines.Add((m, b, d));
            for (var i = 0; i < d.Length; i++)
            {
                if (d[i].Length > max)
                    (max, where) = (d[i].Length, i == 0 ? $"nó {m.Start.Id}" : i == n ? $"nó {m.End.Id}" : $"barra {m.Id}");
            }
        }

        if (lines.Count == 0 || max <= 0)
            return null;
        var view = ViewOf(model);
        double Span(Func<Node, double> f) => model.Nodes.Max(f) - model.Nodes.Min(f);
        var size = Math.Max(Span(n => n.X), Math.Max(Span(n => n.Y), Span(n => n.Z)));
        // A maior flecha desenhada com cerca de 8 % do tamanho do modelo, num fator redondo.
        var factor = Math.Max(1, Nice(0.08 * size / max));
        var points = lines.SelectMany(l => l.Base.Select(p => view.Of(p.X, p.Y, p.Z))
            .Concat(l.Base.Zip(l.D, (p, d) => view.Of(p.X + factor * d.X, p.Y + factor * d.Y, p.Z + factor * d.Z))));
        var frame = new Frame(points, 30, 40);
        var s = new StringBuilder();
        Open(s, frame.Height);
        Text(s, Pad, 13, $"Figura: deformada da combinação {state.Name} ({view.Name})", size: 11);
        Text(s, Pad, 27, $"Ampliada {factor.ToString("#,0", PtBr)} vezes; maior deslocamento {(max * 1000).ToString("0.0", PtBr)} mm ({where}).");
        foreach (var l in lines)
            Line(s, frame.At(view.Of(l.Base[0].X, l.Base[0].Y, l.Base[0].Z)), frame.At(view.Of(l.Base[^1].X, l.Base[^1].Y, l.Base[^1].Z)), "#bbbbbb");
        foreach (var l in lines)
        {
            for (var i = 1; i < l.Base.Length; i++)
            {
                (double X, double Y, double Z) a = l.Base[i - 1], b = l.Base[i];
                Vec3 da = l.D[i - 1], db = l.D[i];
                Line(s, frame.At(view.Of(a.X + factor * da.X, a.Y + factor * da.Y, a.Z + factor * da.Z)),
                    frame.At(view.Of(b.X + factor * db.X, b.Y + factor * db.Y, b.Z + factor * db.Z)), "#c0392b", 1.2);
            }
        }

        var bottom = frame.Height - 22;
        ScaleBar(s, frame, view, model, bottom);
        Line(s, (Pad, bottom + 13), (Pad + 16, bottom + 13), "#bbbbbb", 2);
        Text(s, Pad + 20, bottom + 16, "indeformada");
        Line(s, (Pad + 100, bottom + 13), (Pad + 116, bottom + 13), "#c0392b", 2);
        Text(s, Pad + 120, bottom + 16, $"deformada (× {factor.ToString("#,0", PtBr)})");
        s.Append("</svg>");
        return s.ToString();
    }

    // Tipo da barra para escolher a mais solicitada: material e direção (pilar quase vertical, viga quase horizontal).
    internal static string TypeOf(Member m)
    {
        var dz = Math.Abs(m.End.Z - m.Start.Z) / Math.Max(m.Length, 1e-9);
        var role = dz > 0.9 ? "Pilar" : dz < 0.45 ? "Viga" : "Diagonal"; // viga inclinada de telhado (até ~27°) é viga
        return $"{role} de {KindName(m.Material)}";
    }

    /// <summary>Diagramas de N, V e M da barra de maior aproveitamento de cada tipo, na combinação que governa.</summary>
    public static IReadOnlyList<string> Diagrams(StructuralModel model, ResultSet set, IReadOnlyList<ApostilaElement> elements)
    {
        var members = model.Members.ToDictionary(m => m.Id);
        var states = set.States.Where(s => s.State is not null || s.Envelope is not null).GroupBy(s => s.Name).ToDictionary(g => g.Key, g => g.First());
        var figures = new List<string>();
        foreach (var g in elements.Where(e => e.Member is int id && members.ContainsKey(id) && e.Governing is not null && e.Status != Codes.Design.CheckStatus.NotChecked)
                     .GroupBy(e => TypeOf(members[e.Member!.Value]))
                     .OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var e = g.MaxBy(x => x.Governing!.Utilization)!;
            if (!states.TryGetValue(e.Governing!.Combination, out var state))
                continue;
            if (Diagram(members[e.Member!.Value], state, $"{g.Key} de maior aproveitamento: {e.Name}",
                    $"Aproveitamento {e.Governing.Utilization.ToString("0.00", PtBr)} ({e.Governing.Title}), combinação {state.Name}.") is { } svg)
                figures.Add(svg);
        }

        return figures;
    }

    internal static string? Diagram(Member m, ResultState state, string title, string governing)
    {
        const int samples = 40;
        var xs = Enumerable.Range(0, samples + 1).Select(i => m.Length * i / samples).ToArray();
        var forces = xs.Select(x => ResultSampler.ForcesAt(state, m.Id, x)?.Max).ToArray();
        if (forces.Any(f => f is null))
            return null;
        var f = forces.Select(x => x!).ToArray();
        // Flexão no eixo que mais pesa, com a cortante que a acompanha (My com Vz; Mz com Vy).
        var strong = f.Max(x => Math.Abs(x.My)) >= f.Max(x => Math.Abs(x.Mz));
        (string Name, string Unit, double[] V)[] rows =
        [
            ("N", "kN", f.Select(x => x.N).ToArray()),
            (strong ? "Vz" : "Vy", "kN", f.Select(x => strong ? x.Vz : x.Vy).ToArray()),
            (strong ? "My" : "Mz", "kN·m", f.Select(x => strong ? x.My : x.Mz).ToArray()),
        ];
        const double top = 44, rowHeight = 100, left = 86;
        var plot = Width - left - Pad;
        var s = new StringBuilder();
        var height = top + rows.Length * rowHeight + 24;
        Open(s, height);
        Text(s, Pad, 13, $"Figura: {title}", size: 11);
        Text(s, Pad, 27, governing);
        Text(s, Pad, 40, $"Barra de {N(m.Length)} m, do nó {m.Start.Id} (x = 0) ao nó {m.End.Id}.");
        for (var r = 0; r < rows.Length; r++)
        {
            var (name, unit, v) = rows[r];
            var y0 = top + r * rowHeight + rowHeight / 2;
            var peak = Math.Max(v.Max(Math.Abs), 1e-9);
            var k = (rowHeight / 2 - 18) / peak;
            double X(int i) => left + plot * i / samples;
            double Y(double value) => y0 - value * k;
            var pts = $"{F(X(0))},{F(y0)} " + string.Join(" ", v.Select((value, i) => $"{F(X(i))},{F(Y(value))}")) + $" {F(X(samples))},{F(y0)}";
            s.Append($"<polygon points=\"{pts}\" fill=\"#dde6f3\" stroke=\"#1f4e9a\" stroke-width=\"1\"/>");
            Line(s, (left, y0), (left + plot, y0), "#000000");
            Text(s, Pad, y0 + 4, $"{name} ({unit})", size: 11);
            var (iMax, iMin) = (Array.IndexOf(v, v.Max()), Array.IndexOf(v, v.Min()));
            // Valor no pico, do lado de fora da curva (acima do positivo, abaixo do negativo).
            foreach (var i in new[] { iMax, iMin }.Distinct().Where(i => Math.Abs(v[i]) > 1e-6 * peak))
                Text(s, Math.Clamp(X(i), left + 14, left + plot - 14), Y(v[i]) + (v[i] >= 0 ? -4 : 12), v[i].ToString("0.0", PtBr), "middle");
        }

        Text(s, left, height - 8, "x = 0", "middle");
        Text(s, left + plot, height - 8, $"x = {N(m.Length)} m", "middle");
        s.Append("</svg>");
        return s.ToString();
    }
}
