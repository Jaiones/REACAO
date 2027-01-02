using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Slabs;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Core.Preprocessing;

namespace Reacao.Editor.Results;

// Laje lisa junto ao pilar. No modelo o pilar é um ponto, e o momento da casca encostada nele cresce sem limite quando a malha
// afina. O que arma a laje é o momento na face do pilar, na média da faixa que o leva ao pilar: o lado dele mais 1,5·h de cada
// lado (ACI 318-19, 8.4.2.2.3; Wight e MacGregor, Reinforced Concrete, 6ª ed., Figura 13-73). A NBR 6118:2023 manda considerar a
// ligação (14.7.8), sem dar a faixa.
public static partial class SlabChecks
{
    /// <summary>Pilar de concreto direto na laje: centro da caixa da seção (fora do nó no L e no T) e meios lados nas direções das barras da laje.</summary>
    private sealed record SlabColumn(Node Node, IReadOnlyList<Member> Members, Vector3 Center, double Hx, double Hy);

    /// <summary>Parte de uma casca na média de uma fila que cruza a faixa do pilar.</summary>
    private readonly record struct RowPart(int Shell, double Width);

    /// <summary>Filas que dão o momento médio de uma casca perto do pilar: nas barras x e nas y (duas quando ela está dentro do pilar).</summary>
    private sealed record ColumnRows(SlabColumn Column, IReadOnlyList<List<RowPart>> X, IReadOnlyList<List<RowPart>> Y);

    // Com framed, os pilares em que também chega viga, e não os que apoiam a laje direto.
    private static IReadOnlyList<SlabColumn> ColumnsOn(StructuralModel document, Plate plate, bool framed = false)
    {
        var (ax, ay, _) = plate.DesignAxes();
        return [.. document.Members.SelectMany(m => new[] { (Node: m.Start, Member: m), (Node: m.End, Member: m) }).GroupBy(x => x.Node, x => x.Member)
            .Where(g => g.All(m => IsColumn(document, m) && m.Section.Bounds is not null) != framed && OnPlane(plate, g.Key))
            .Select(g => (Node: g.Key, Members: g.Where(m => IsColumn(document, m) && m.Section.Bounds is not null).ToList())).Where(g => g.Members.Count > 0)
            .Select(g =>
            {
                double Half(Vector3 u) => g.Members.Max(m =>
                {
                    var (a, b) = (m.LocalAxes(), m.Section.Bounds!);
                    if (ConcreteMemberDesigner.CircleOf(m) is { } diameter)
                        return diameter * Math.PI / 8; // o quadrado de mesmo perímetro, como na punção
                    double Along(int i) => Math.Abs(a[i, 0] * u.X + a[i, 1] * u.Y + a[i, 2] * u.Z);
                    return (Along(1) * (b.YMax - b.YMin) + Along(2) * (b.ZMax - b.ZMin)) / 2;
                });
                var first = g.Members.OrderBy(m => Other(m, g.Node).Z).First();
                var (axes, box) = (first.LocalAxes(), first.Section.Bounds!);
                var center = new Vector3(g.Node.X, g.Node.Y, g.Node.Z) + new Vector3(axes[1, 0], axes[1, 1], axes[1, 2]) * ((box.YMin + box.YMax) / 2)
                    + new Vector3(axes[2, 0], axes[2, 1], axes[2, 2]) * ((box.ZMin + box.ZMax) / 2);
                return new SlabColumn(g.Node, g.Members, center, Half(ax), Half(ay));
            })];
    }

    // As filas da flexão e da fissura: as dos pilares da laje lisa e as dos pilares com viga. Nestes, com a malha fina, as cascas de dentro da seção
    // e as encostadas nela leem o pico do nó: vale a média na faixa do pilar, na face dele; com casca maior que 2d, a de fora segue com o valor dela.
    private static Dictionary<int, ColumnRows> FaceRows(Plate plate, IReadOnlyList<ShellElement> shells, IReadOnlyList<SlabColumn> columns,
        IReadOnlyList<SlabColumn> framed, double d)
    {
        var rows = RowsAt(plate, shells, columns);
        if (framed.Count == 0)
            return rows;
        var within = Inside(shells, framed).Select(x => x.Id).ToHashSet();
        var size = shells.ToDictionary(x => x.Id, x => Math.Sqrt(x.Area));
        foreach (var (id, face) in RowsAt(plate, shells, framed))
            if (within.Contains(id) || size[id] < 2 * d)
                rows.TryAdd(id, face);
        return rows;
    }

    // shortcut: casca na faixa de dois pilares fica com a do primeiro; pilares a menos de 3·h um do outro pedem a pior das duas.
    private static Dictionary<int, ColumnRows> RowsAt(Plate plate, IReadOnlyList<ShellElement> shells, IReadOnlyList<SlabColumn> columns)
    {
        var (ax, ay, _) = plate.DesignAxes();
        var side = 1.5 * plate.Thickness;
        var result = new Dictionary<int, ColumnRows>();
        foreach (var column in columns)
        {
            var o = column.Center;
            var (rx, ry) = (column.Hx + side, column.Hy + side);
            var near = shells.Select(s => (s.Id, Points: s.Nodes.Select(n => new Vector3(n.X, n.Y, n.Z) - o).Select(p => (X: Vector3.Dot(p, ax), Y: Vector3.Dot(p, ay))).ToList()))
                .Where(s => s.Points.Min(p => p.X) < rx && s.Points.Max(p => p.X) > -rx && s.Points.Min(p => p.Y) < ry && s.Points.Max(p => p.Y) > -ry).ToList();
            foreach (var s in near)
            {
                var (u, v) = (s.Points.Average(p => p.X), s.Points.Average(p => p.Y));
                if (Math.Abs(u) >= rx || Math.Abs(v) >= ry || result.ContainsKey(s.Id))
                    continue;
                result[s.Id] = new(column, Rows(u, column.Hx, ry, p => (p.X, p.Y)), Rows(v, column.Hy, rx, p => (p.Y, p.X)));
            }

            // Fila que passa pelo centro da casca ou, dentro do pilar, as das duas faces: o esforço da casca é o do centro, e o da
            // face sai entre a fila de antes e a de depois dela. Pesos com soma 1 em cada fila.
            List<List<RowPart>> Rows(double at, double half, double reach, Func<(double X, double Y), (double Along, double Across)> turn)
            {
                var parts = near.Select(s => (s.Id, Points: s.Points.Select(turn).ToList())).Select(s => (s.Id, s.Points, At: s.Points.Average(p => p.Along))).ToList();
                List<RowPart> Cut(double cut, double share)
                {
                    // Meio milímetro para dentro da laje: o centro de uma casca pode cair numa linha da malha das outras.
                    var row = parts.Select(s => new RowPart(s.Id, Chord(s.Points, cut + 5e-4, reach))).Where(p => p.Width > 1e-6).ToList();
                    var total = row.Sum(p => p.Width);
                    return [.. row.Select(p => p with { Width = p.Width / total * share })];
                }

                if (Math.Abs(at) > half)
                    return [Cut(at, 1)];
                var rows = new List<List<RowPart>>();
                foreach (var sign in new[] { 1, -1 })
                {
                    var (before, after) = (parts.Where(s => sign * s.At > 0 && sign * s.At <= half).Select(s => (double?)s.At).MaxBy(x => sign * x),
                        parts.Where(s => sign * s.At > half).Select(s => (double?)s.At).MinBy(x => sign * x));
                    if (after is not { } outer)
                        continue; // sem laje além da face deste lado
                    var t = before is { } inner ? (sign * half - inner) / (outer - inner) : 1;
                    rows.Add([.. t > 1e-9 ? Cut(outer, t) : [], .. before is { } b && t < 1 - 1e-9 ? Cut(b, 1 - t) : []]);
                }

                return rows;
            }
        }

        return result;
    }

    // Trecho da reta "ao longo = at" dentro do polígono convexo e da faixa de meia largura reach.
    private static double Chord(IReadOnlyList<(double Along, double Across)> points, double at, double reach)
    {
        var (low, high) = (double.PositiveInfinity, double.NegativeInfinity);
        for (var i = 0; i < points.Count; i++)
        {
            var (a, b) = (points[i], points[(i + 1) % points.Count]);
            if ((a.Along - at) * (b.Along - at) >= 0)
                continue;
            var y = a.Across + (b.Across - a.Across) * (at - a.Along) / (b.Along - a.Along);
            (low, high) = (Math.Min(low, y), Math.Max(high, y));
        }

        return Math.Max(0, Math.Min(high, reach) - Math.Max(low, -reach));
    }

    // Cascas na largura de uma nervura (o entre-eixo) em volta do centro de cada casca, na linha perpendicular a ela, com pesos de
    // soma 1: X para as nervuras ao longo de ax e Y para as outras. Na borda ou junto ao maciço vale só a parte que existe; com shift,
    // a faixa anda para dentro e mantém a largura inteira.
    private static Dictionary<int, (List<RowPart> X, List<RowPart> Y)> RibStrips(IReadOnlyList<ShellElement> shells, Vector3 ax, Vector3 ay, double spacing, bool shift = false)
    {
        var parts = shells.Select(s => s.Nodes.Select(n => new Vector3(n.X, n.Y, n.Z)).Select(p => (X: Vector3.Dot(p, ax), Y: Vector3.Dot(p, ay))).ToList())
            .Zip(shells, (points, s) => (s.Id, Points: points, X: points.Average(p => p.X), Y: points.Average(p => p.Y))).ToList();
        // Quadros do tamanho da maior casca mais o alcance da faixa: a faixa de uma casca só alcança os quadros vizinhos.
        var cell = (shift ? spacing : spacing / 2) + parts.Select(p => Math.Max(p.Points.Max(q => q.X) - p.Points.Min(q => q.X), p.Points.Max(q => q.Y) - p.Points.Min(q => q.Y))).DefaultIfEmpty().Max();
        (int, int) Cell(double x, double y) => ((int)Math.Floor(x / cell), (int)Math.Floor(y / cell));
        var cells = parts.ToLookup(p => Cell(p.X, p.Y));
        return parts.AsParallel().ToDictionary(p => p.Id, p =>
        {
            var (i, j) = Cell(p.X, p.Y);
            var near = (from a in Enumerable.Range(i - 1, 3) from b in Enumerable.Range(j - 1, 3) from o in cells[(a, b)] select o).ToList();
            List<RowPart> Strip(Func<(double X, double Y), (double, double)> turn)
            {
                List<RowPart> Row(double at) => near.Select(o => new RowPart(o.Id, Chord([.. o.Points.Select(turn).Select(q => (q.Item1, q.Item2 - at))], 5e-4, spacing / 2)))
                    .Where(o => o.Width > 1e-6).ToList();
                var center = 0.0;
                if (shift)
                {
                    // Laje que existe a cada lado do centro, até uma largura de faixa.
                    var (left, right) = (Row(-spacing / 2).Sum(o => o.Width), Row(spacing / 2).Sum(o => o.Width));
                    center = left < spacing / 2 ? Math.Min(spacing / 2 - left, Math.Max(right - spacing / 2, 0))
                        : -Math.Min(Math.Max(spacing / 2 - right, 0), left - spacing / 2);
                }

                var row = Row(center);
                var total = row.Sum(o => o.Width);
                return [.. row.Select(o => o with { Width = o.Width / total })];
            }

            return (Strip(q => (q.X - p.X, q.Y - p.Y)), Strip(q => (q.Y - p.Y, q.X - p.X)));
        });
    }

    // Maior média entre as filas; own quando a laje não passa da face em nenhum lado.
    private static double RowAverage(IReadOnlyList<List<RowPart>> rows, Func<int, double> value, double own) =>
        rows.Count == 0 ? own : rows.Max(r => r.Sum(p => p.Width * value(p.Shell)));

    // Cascas com o centro dentro da seção de um pilar, ou a menos de reach da face dela.
    private static IEnumerable<ShellElement> Inside(IEnumerable<ShellElement> shells, IReadOnlyList<SlabColumn> columns, double reach = 0) =>
        shells.Where(s => columns.Any(c => c.Members.Any(m =>
        {
            var (a, b, r) = (m.LocalAxes(), m.Section.Bounds!, s.LocalAxes().Center - new Vector3(c.Node.X, c.Node.Y, c.Node.Z));
            double Out(int i, double low, double high) => r.X * a[i, 0] + r.Y * a[i, 1] + r.Z * a[i, 2] is var t ? Math.Max(Math.Max(low - t, t - high), 0) : 0;
            var (y, z) = (Out(1, b.YMin, b.YMax), Out(2, b.ZMin, b.ZMax));
            return y * y + z * z <= reach * reach;
        })));

    // Cascas com o centro dentro do contorno C' (a 2d da face) de um pilar: ali o cortante é a punção (19.5), e não o de faixa de 19.4.1.
    private static HashSet<int> Punched(IEnumerable<ShellElement> shells, IReadOnlyList<SlabColumn> columns, Vector3 ax, Vector3 ay, double d) =>
        [.. shells.Where(s => columns.Any(c => s.LocalAxes().Center - c.Center is var r
            && Math.Pow(Math.Max(Math.Abs(Vector3.Dot(r, ax)) - c.Hx, 0), 2) + Math.Pow(Math.Max(Math.Abs(Vector3.Dot(r, ay)) - c.Hy, 0), 2) < 4 * d * d)).Select(s => s.Id)];

    /// <summary>
    /// Momento que os pilares passam à laje, como vetor no plano dela (kN·m): aponta para o lado em que ela traciona a face de
    /// cima. A normal do pilar de baixo, deslocada para +y e +z por Mz e My positivos, sobe a laje; a do de cima desce.
    /// </summary>
    private static Vector3 Unbalanced(ResultDesignForces forces, IEnumerable<Member> columns, string combination, Node node)
    {
        var sum = new Vector3(0, 0, 0);
        foreach (var m in columns)
        {
            if (AtNode(forces, m, combination, node) is not { } f)
                continue;
            var a = m.LocalAxes();
            // AtNode lê o pilar como se subisse: o z local de quem desce troca de lado.
            var down = m.End.Z < m.Start.Z ? -1 : 1;
            sum += (new Vector3(a[1, 0], a[1, 1], a[1, 2]) * f.Mz + new Vector3(a[2, 0], a[2, 1], a[2, 2]) * (down * f.My)) * (Other(m, node).Z < node.Z ? 1 : -1);
        }

        return sum;
    }

    /// <summary>
    /// Pilar de borda ou de canto: a parcela γf do momento desbalanceado que passa por flexão, por metro da faixa do pilar mais 1,5·h
    /// de cada lado, nas barras perpendiculares à borda (ACI 318-19, 8.4.2.2; Wight e MacGregor, 6ª ed., Eq. 13-32), como piso do
    /// momento da análise. Positivo embaixo e em cima, em módulo (kN·m/m).
    /// </summary>
    private static (double BottomX, double BottomY, double TopX, double TopY) Transfer(StructuralModel document, ResultDesignForces forces, IReadOnlyList<string> combinations,
        IReadOnlyList<Plate> plates, Plate plate, SlabColumn column, double d)
    {
        var (ax, ay, _) = plate.DesignAxes();
        var o = column.Center;
        var (position, edges) = PositionOf([.. plates.Where(p => OnPlane(p, column.Node))], column.Node, p => (Vector3.Dot(p - o, ax), Vector3.Dot(p - o, ay)),
            2 * column.Hx, 2 * column.Hy, 2 * d);
        (double, double, double, double) result = default;
        if (position == PunchingPosition.Interior)
            return result;
        foreach (var (alongX, inward) in edges)
        {
            var (c1, c2) = alongX ? (2 * column.Hx, 2 * column.Hy) : (2 * column.Hy, 2 * column.Hx);
            // Contorno do ACI a d/2: b1 até a borda e b2 inteiro (no canto, só de um lado).
            var share = 1 / (1 + 2.0 / 3 * Math.Sqrt((c1 + d / 2) / (c2 + (position == PunchingPosition.Corner ? d / 2 : d))));
            var width = c2 + (position == PunchingPosition.Corner ? 1.5 : 3) * plate.Thickness;
            foreach (var combination in combinations)
            {
                var moment = Vector3.Dot(Unbalanced(forces, column.Members, combination, column.Node), alongX ? ax : ay) * (inward == 0 ? 1 : inward);
                var md = share * Math.Abs(moment) / width;
                var (bottom, top) = (inward == 0 || moment < 0 ? md : 0, inward == 0 || moment > 0 ? md : 0);
                result = alongX ? (Math.Max(result.Item1, bottom), result.Item2, Math.Max(result.Item3, top), result.Item4)
                    : (result.Item1, Math.Max(result.Item2, bottom), result.Item3, Math.Max(result.Item4, top));
            }
        }

        return result;
    }
}
