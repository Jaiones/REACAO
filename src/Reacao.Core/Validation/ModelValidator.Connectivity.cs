using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Core.Validation;

public static partial class ModelValidator
{
    /// <summary>Elementos listados no diagnóstico de uma parte sem apoio (o resto fica no texto como contagem).</summary>
    private const int ListedEntities = 20;

    private static Vector3 P(Node n) => new(n.X, n.Y, n.Z);

    /// <summary>
    /// Ligação entre as partes do modelo: nó sobre o meio de uma barra que não passa por ele (barra desenhada por cima
    /// de outra ou pilar que morre na viga sem dividi-la) e partes que não chegam a nenhum apoio (sobram soltas e o
    /// solver só acusaria o primeiro nó do mecanismo).
    /// </summary>
    private static void ValidateConnectivity(StructuralModel model, HashSet<int> connected, List<ModelIssue> issues)
    {
        NodesOnMembers(model, connected, issues);
        UnsupportedParts(model, issues);
    }

    /// <summary>Elementos por vão com que o erro da barra excêntrica cai para 2% a 4% (Cook, 3ª ed., p. 221).</summary>
    public const int MinimumEccentricPieces = 8;

    /// <summary>Duas barras entre os mesmos nós com eixos afastados por trecho rígido transversal.</summary>
    private static bool OnDifferentAxes(Member a, Member b)
    {
        var axis = P(a.End) - P(a.Start);
        if (axis.Length <= GeometricTolerance)
        {
            return false;
        }

        var (start, end) = b.Start.Id == a.Start.Id ? (b.OffsetAtStart, b.OffsetAtEnd) : (b.OffsetAtEnd, b.OffsetAtStart);
        bool Apart(Vector3 p, Vector3 q) => Vector3.Cross(p - q, axis).Length / axis.Length > GeometricTolerance;
        return Apart(a.OffsetAtStart, start) || Apart(a.OffsetAtEnd, end);
    }

    /// <summary>
    /// Barras coladas em eixos diferentes (seção composta por trechos rígidos): o normal é constante em cada elemento e
    /// não acompanha o momento, e com poucos elementos no vão a flecha sai até 140% maior. O vão vai de apoio a apoio ou
    /// até um nó onde chega um pilar.
    /// </summary>
    private static void CoarseEccentricMembers(
        StructuralModel model, Dictionary<(int, int), List<Member>> byNodes, List<ModelIssue> issues)
    {
        foreach (var span in CompositeSpans(model, byNodes).Where(s => s.Count < MinimumEccentricPieces))
        {
            var ids = span.SelectMany(g => g).Select(m => m.Id).Order().ToList();
            var shown = string.Join(", ", ids.Take(ListedEntities)) + (ids.Count > ListedEntities ? $" e mais {ids.Count - ListedEntities}" : "");
            issues.Add(Issue(IssueSeverity.Warning, "BARRAS_COMPOSTAS_POUCO_DIVIDIDAS", "BARRAS_COMPOSTAS_POUCO_DIVIDIDAS",
                $"As barras {shown} trabalham coladas, em eixos diferentes, com {span.Count} trecho(s) no vão: a flecha sai exagerada e o esforço normal, baixo. Divida o vão em pelo menos {MinimumEccentricPieces} trechos, com nós comuns a todas elas.",
                [.. ids.Take(ListedEntities).Select(id => (DiagnosticPart)EntityRef.Member(id)), ("trechos", span.Count)]));
        }
    }

    /// <summary>
    /// Vãos de barras coladas em eixos diferentes: cada vão é a lista dos seus trechos, e cada trecho, as barras entre o mesmo
    /// par de nós. O vão vai de apoio a apoio ou até um nó onde chega um pilar (barra mais em pé que deitada).
    /// </summary>
    internal static List<List<List<Member>>> CompositeSpans(StructuralModel model, Dictionary<(int, int), List<Member>>? byNodes = null)
    {
        byNodes ??= model.Members.GroupBy(m => m.Start.Id < m.End.Id ? (m.Start.Id, m.End.Id) : (m.End.Id, m.Start.Id))
            .ToDictionary(g => g.Key, g => g.ToList());
        var composite = byNodes
            .Where(g => g.Value.Count > 1 && g.Value.All(m => m.Behavior != MemberBehavior.Truss) && g.Value.Skip(1).Any(m => OnDifferentAxes(g.Value[0], m)))
            .ToDictionary(g => g.Key, g => g.Value);
        var spans = new List<List<List<Member>>>();
        if (composite.Count == 0)
        {
            return spans;
        }

        var ends = model.Supports.Select(s => s.Node.Id).ToHashSet();
        foreach (var m in byNodes.Where(g => !composite.ContainsKey(g.Key)).SelectMany(g => g.Value))
        {
            var d = P(m.End) - P(m.Start);
            if (Math.Abs(d.Z) > d.Length / 2)
            {
                ends.Add(m.Start.Id);
                ends.Add(m.End.Id);
            }
        }

        var atNode = composite.Keys.SelectMany(k => new[] { (Node: k.Item1, Key: k), (Node: k.Item2, Key: k) }).ToLookup(x => x.Node, x => x.Key);
        var pending = composite.Keys.ToHashSet();
        foreach (var first in composite.Keys)
        {
            if (!pending.Remove(first))
            {
                continue;
            }

            var span = new List<(int, int)> { first };
            for (var i = 0; i < span.Count; i++)
            {
                foreach (var node in new[] { span[i].Item1, span[i].Item2 }.Where(n => !ends.Contains(n)))
                {
                    span.AddRange(atNode[node].Where(pending.Remove));
                }
            }

            spans.Add([.. span.Select(k => composite[k])]);
        }

        return spans;
    }

    /// <summary>
    /// Vãos de barras coladas em eixos diferentes com menos de <see cref="MinimumEccentricPieces"/> trechos: o modelo de
    /// análise divide cada trecho em partes iguais, com nós comuns a todas as barras dele, até o vão ter ao menos esse
    /// número. Devolve os grupos de barras de cada trecho e em quantas partes dividi-lo.
    /// </summary>
    public static IReadOnlyList<(IReadOnlyList<Member> Members, int Parts)> CoarseCompositePieces(StructuralModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return [.. CompositeSpans(model).Where(s => s.Count < MinimumEccentricPieces)
            .SelectMany(s => s.Select(g => ((IReadOnlyList<Member>)g, (MinimumEccentricPieces + s.Count - 1) / s.Count)))];
    }

    private static void NodesOnMembers(StructuralModel model, HashSet<int> connected, List<ModelIssue> issues)
    {
        // Com placa no modelo, o modelo de análise divide as barras em todo nó sobre elas (AnalysisModel.SplitMembers, com a
        // mesma folga): o nó se liga e o aviso diria o contrário.
        if (model.Plates.Count > 0)
        {
            return;
        }

        // Tirante (treliça só de tração) cruza longarinas e terças sem se ligar a elas; dividido no nó, viraria mecanismo.
        var members = model.Members.Where(m => (P(m.End) - P(m.Start)).Length > GeometricTolerance
            && !(m.Behavior == MemberBehavior.Truss && m.AxialLimit == AxialLimit.TensionOnly)).ToList();
        if (members.Count == 0)
        {
            return;
        }

        // Grade de nós com célula do tamanho da barra mediana: cada barra só olha as células da sua caixa.
        var lengths = members.Select(m => (P(m.End) - P(m.Start)).Length).OrderBy(x => x).ToList();
        var cell = Math.Max(lengths[lengths.Count / 2], 1e-3);
        (long, long, long) Key(Vector3 p) => ((long)Math.Floor(p.X / cell), (long)Math.Floor(p.Y / cell), (long)Math.Floor(p.Z / cell));
        var grid = model.Nodes.Where(n => connected.Contains(n.Id)).GroupBy(n => Key(P(n))).ToDictionary(g => g.Key, g => g.ToList());
        foreach (var m in members)
        {
            var (a, b) = (P(m.Start), P(m.End));
            var ab = b - a;
            var length = ab.Length;
            var tolerance = 1e-6 * length + GeometricTolerance;
            var (lo, hi) = (Key(new Vector3(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z))),
                Key(new Vector3(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Max(a.Z, b.Z))));
            if ((hi.Item1 - lo.Item1 + 1) * (hi.Item2 - lo.Item2 + 1) * (hi.Item3 - lo.Item3 + 1) > 100_000)
            {
                continue; // shortcut: barra enorme diante da malha não é conferida; trocar a grade por árvore se aparecer caso real.
            }

            for (var i = lo.Item1; i <= hi.Item1; i++)
            for (var j = lo.Item2; j <= hi.Item2; j++)
            for (var k = lo.Item3; k <= hi.Item3; k++)
            {
                foreach (var n in grid.GetValueOrDefault((i, j, k)) ?? [])
                {
                    if (n.Id == m.Start.Id || n.Id == m.End.Id)
                    {
                        continue;
                    }

                    var t = Vector3.Dot(P(n) - a, ab) / (length * length);
                    if (t * length > tolerance && (1 - t) * length > tolerance && (a + ab * t - P(n)).Length <= tolerance)
                    {
                        issues.Add(Issue(IssueSeverity.Warning, "BARRAS_SOBREPOSTAS", "NO_SOBRE_BARRA",
                            $"O nó {n.Id} está sobre a barra {m.Id}, mas a barra não passa por ele: os dois não se ligam no cálculo. Divida a barra no nó se eles devem trabalhar juntos.",
                            EntityRef.Node(n.Id), EntityRef.Member(m.Id)));
                    }
                }
            }
        }
    }

    private static void UnsupportedParts(StructuralModel model, List<ModelIssue> issues)
    {
        if (model.Supports.Count == 0 && model.Plates.All(p => p.FoundationModulus is null))
        {
            return; // SEM_APOIOS já acusa
        }

        var parent = new Dictionary<int, int>();
        int Find(int x)
        {
            while (parent.TryGetValue(x, out var p) && p != x)
            {
                parent[x] = parent.GetValueOrDefault(p, p);
                x = p;
            }

            return x;
        }

        void Join(IEnumerable<Node> nodes)
        {
            int? first = null;
            foreach (var n in nodes)
            {
                parent.TryAdd(n.Id, n.Id);
                if (first is null)
                {
                    first = Find(n.Id);
                    continue;
                }

                var r = Find(n.Id);
                if (r != first)
                {
                    parent[r] = first.Value;
                }
            }
        }

        foreach (var m in model.Members) Join([m.Start, m.End]);
        foreach (var s in model.Shells) Join(s.Nodes);
        foreach (var s in model.Solids) Join(s.Nodes);
        foreach (var c in model.EqualConstraints) Join(c.Nodes);
        foreach (var c in model.RigidBodies) Join(c.Nodes);
        foreach (var d in model.Diaphragms) Join(d.Nodes);

        // A malha das placas só existe no cálculo e liga os nós que caem nela: aqui, os nós no plano e dentro da caixa
        // do contorno (pode juntar demais, o que só cala o aviso; nunca acusa à toa).
        foreach (var plate in model.Plates)
        {
            var normal = PlaneGeometry.Normal(plate.Outline);
            var origin = plate.Outline[0];
            const double t = 1e-6;
            var (min, max) = (plate.Outline.Aggregate((p, q) => new Vector3(Math.Min(p.X, q.X), Math.Min(p.Y, q.Y), Math.Min(p.Z, q.Z))),
                plate.Outline.Aggregate((p, q) => new Vector3(Math.Max(p.X, q.X), Math.Max(p.Y, q.Y), Math.Max(p.Z, q.Z))));
            var inside = model.Nodes.Where(n => Math.Abs(Vector3.Dot(P(n) - origin, normal)) <= t
                && n.X >= min.X - t && n.X <= max.X + t && n.Y >= min.Y - t && n.Y <= max.Y + t && n.Z >= min.Z - t && n.Z <= max.Z + t).ToList();
            Join(inside);
        }

        // Com placa no modelo, o cálculo também divide toda barra nos nós sobre ela (AnalysisModel.SplitMembers): eles se ligam.
        if (model.Plates.Count > 0)
        {
            var nodes = model.Nodes.ToList();
            foreach (var m in model.Members)
            {
                var (a, ab) = (P(m.Start), P(m.End) - P(m.Start));
                var length = ab.Length;
                if (length <= GeometricTolerance)
                    continue;
                var tolerance = 1e-6 * length + GeometricTolerance;
                var (p0, p1) = (P(m.Start), P(m.End));
                var lo = new Vector3(Math.Min(p0.X, p1.X) - tolerance, Math.Min(p0.Y, p1.Y) - tolerance, Math.Min(p0.Z, p1.Z) - tolerance);
                var hi = new Vector3(Math.Max(p0.X, p1.X) + tolerance, Math.Max(p0.Y, p1.Y) + tolerance, Math.Max(p0.Z, p1.Z) + tolerance);
                foreach (var n in nodes)
                {
                    var q = P(n);
                    if (q.X < lo.X || q.Y < lo.Y || q.Z < lo.Z || q.X > hi.X || q.Y > hi.Y || q.Z > hi.Z || n.Id == m.Start.Id || n.Id == m.End.Id)
                        continue;
                    var t = Vector3.Dot(q - a, ab) / (length * length);
                    if ((a + ab * t - q).Length <= tolerance)
                        Join([m.Start, n]);
                }
            }
        }

        var groundedRoots = new HashSet<int>();
        foreach (var s in model.Supports.Where(s => s.Fixes.Any(f => f) || s.Springs.Any(k => k > 0)))
        {
            parent.TryAdd(s.Node.Id, s.Node.Id);
            groundedRoots.Add(Find(s.Node.Id));
        }

        foreach (var m in model.Members.Where(m => m.Foundation is not null)) groundedRoots.Add(Find(m.Start.Id));
        foreach (var s in model.Shells.Where(s => s.FoundationModulus > 0)) groundedRoots.Add(Find(s.Nodes[0].Id));
        foreach (var plate in model.Plates.Where(p => p.Kind == PlateKind.Wall || p.FoundationModulus is not null))
        {
            // A parede se apoia sozinha na base (SupportWallBase), quando há apoio nas pontas, e o radier, no solo: contam como apoiados.
            var normal = PlaneGeometry.Normal(plate.Outline);
            var n = model.Nodes.FirstOrDefault(n => Math.Abs(Vector3.Dot(P(n) - plate.Outline[0], normal)) <= 1e-6 && parent.ContainsKey(n.Id));
            if (n is not null) groundedRoots.Add(Find(n.Id));
        }

        var loose = model.Members.GroupBy(m => Find(m.Start.Id)).Where(g => !groundedRoots.Contains(g.Key));
        foreach (var part in loose)
        {
            var ids = part.Select(m => m.Id).OrderBy(x => x).ToList();
            var shown = string.Join(", ", ids.Take(ListedEntities)) + (ids.Count > ListedEntities ? $" e mais {ids.Count - ListedEntities}" : "");
            issues.Add(Issue(IssueSeverity.Warning, "PARTE_SEM_APOIO", "PARTE_SEM_APOIO",
                $"{(ids.Count == 1 ? "A barra" : "As barras")} {shown} não {(ids.Count == 1 ? "chega" : "chegam")} a nenhum apoio: essa parte fica solta e o cálculo vai acusar mecanismo. Ligue-a ao resto da estrutura ou apoie-a.",
                [.. ids.Take(ListedEntities).Select(id => (DiagnosticPart)EntityRef.Member(id)), ("barras", ids.Count)]));
        }
    }
}
