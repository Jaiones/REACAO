using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Editing;

/// <summary>O que a última cruz criou: diagonais novas e quantos lados do quadro estão fechados (4 = quadro fechado; lado entre dois apoios conta).</summary>
public sealed record BracingReport(IReadOnlyList<int> Members, int FramedSides);

/// <summary>
/// Contraventamento em X (lote C de 05/12, ADR 0037), como o tirante do CYPE 3D: dois cantos opostos de um quadro dão
/// as duas diagonais, só de tração e do tipo Tirante, com a mesma seção. Os outros dois cantos são os nós que fecham o
/// paralelogramo; havendo mais de um par, vale o que tem mais lados com barra e, no empate, o menor.
/// </summary>
public static class BracingEdits
{
    private const double Tolerance = 1e-4;

    /// <summary>Lados com barra (ou entre apoios) para aceitar a cruz: o CYPE exige quadro fechado; com três, a tela avisa.</summary>
    public const int MinSides = 3;

    /// <summary>Os outros dois cantos do quadro de diagonal a–c, com o número de lados que têm barra; nulo se não há.</summary>
    public static (Node B, Node D, int Sides)? Frame(ModelDocument d, Node a, Node c) => new FrameFinder(d).Find(a, c);

    /// <summary>Nós por posição e pares de nós ligados, montados uma vez para procurar os quadros de muitos tirantes.</summary>
    private sealed class FrameFinder(ModelDocument d)
    {
        private const double Cell = 0.01;

        private readonly ILookup<(long, long, long), Node> _at = d.Nodes.Values.ToLookup(n => (Key(n.X), Key(n.Y), Key(n.Z)));
        private readonly ILookup<int, Node> _next = d.Members.Values.SelectMany(m => new[] { (From: m.Start.Id, To: d.Nodes[m.End.Id]), (From: m.End.Id, To: d.Nodes[m.Start.Id]) })
            .ToLookup(e => e.From, e => e.To);

        public (Node B, Node D, int Sides)? Find(Node a, Node c)
        {
            var center = new Vec3(a.X + c.X, a.Y + c.Y, a.Z + c.Z) * 0.5;
            var ac = P(c) - P(a);
            (Node, Node, int)? best = null;
            var shortest = 0.0;
            foreach (var b in d.Nodes.Values)
            {
                if (b.Id == a.Id || b.Id == c.Id)
                    continue;
                var dn = Near(center * 2 - P(b), a.Id, b.Id, c.Id);
                if (dn is null || b.Id > dn.Id || Vec3.Cross(ac, P(dn) - P(b)).Length <= Tolerance)
                    continue;
                var sides = new[] { (a, b), (b, c), (c, dn), (dn, a) }.Count(s => Linked(s.Item1, s.Item2));
                // Com os mesmos lados, o quadro mais curto: com lados de várias barras, o losango de três vãos também fecha.
                var diagonal = (P(dn) - P(b)).Length;
                if (best is null || sides > best.Value.Item3 || (sides == best.Value.Item3 && diagonal < shortest - Tolerance))
                    (best, shortest) = ((b, dn, sides), diagonal);
            }

            return best;
        }

        // Olha a célula do ponto e as vizinhas que a tolerância alcança; entre nós coincidentes vale o de menor número.
        private Node? Near(Vec3 p, params int[] except)
        {
            Node? found = null;
            for (var x = Key(p.X - Tolerance); x <= Key(p.X + Tolerance); x++)
            for (var y = Key(p.Y - Tolerance); y <= Key(p.Y + Tolerance); y++)
            for (var z = Key(p.Z - Tolerance); z <= Key(p.Z + Tolerance); z++)
            {
                foreach (var n in _at[(x, y, z)])
                {
                    if ((found is null || n.Id < found.Id) && !except.Contains(n.Id) && (P(n) - p).Length <= Tolerance)
                        found = n;
                }
            }

            return found;
        }

        // Lado entre dois apoios conta como fechado: o CYPE aceita o quadro de três lados que chega aos apoios. O lado pode
        // ter várias barras em linha: o X da cobertura passa por mais de um vão de terça, com o banzo dividido nos nós.
        private bool Linked(Node p, Node q)
        {
            if (d.Supports.ContainsKey(p.Id) && d.Supports.ContainsKey(q.Id))
                return true;
            var at = p;
            while (at is not null && at.Id != q.Id)
            {
                var left = P(q) - P(at);
                at = _next[at.Id].FirstOrDefault(n => Vec3.Cross(left, P(n) - P(at)).Length <= Tolerance * left.Length
                    && Vec3.Dot(left, P(n) - P(at)) is > 0 and var along && along <= Vec3.Dot(left, left) * (1 + 1e-9));
            }

            return at is not null;
        }

        private static long Key(double v) => (long)Math.Floor(v / Cell);
    }

    /// <remarks>
    /// As diagonais não se ligam no cruzamento: só de tração elas não flambam, e um nó no meio ficaria preso só pela
    /// diagonal esticada (reta), sem rigidez de lado quando a outra afrouxa.
    /// </remarks>
    public static EditCommand AddX(Vec3 a, Vec3 c, Section section, Material material, Action<BracingReport>? report = null) =>
        new("edit.addBracing", d =>
        {
            var na = DrawEdits.NodeAt(d, a) ?? throw new InvalidOperationException("tool.bracing.noNode");
            var nc = DrawEdits.NodeAt(d, c) ?? throw new InvalidOperationException("tool.bracing.noNode");
            var (nb, nd, sides) = Frame(d, na, nc) is { Sides: >= MinSides } f ? f : throw new InvalidOperationException("tool.bracing.noFrame");
            var before = d.Members.Keys.ToHashSet();
            foreach (var (p, q) in new[] { (P(na), P(nc)), (P(nb), P(nd)) })
                d = DrawEdits.AddMember(p, q, section, material, MemberKind.Bracing).Apply(d);
            var created = d.Members.Keys.Where(id => !before.Contains(id)).ToList();
            var design = created.ToDictionary(id => id, id => ((d.Members[id].Design ?? MemberDesign.Default) with { Role = MemberRole.Tie },
                d.Members[id].Placement ?? new SectionPlacement()));
            d = MemberDesignEdits.Set(design).Apply(d);
            report?.Invoke(new BracingReport(created, sides));
            return d;
        });

    /// <summary>
    /// Conferência dos tirantes (barras só de tração), como o CYPE 3D faz com os "Tie": quadro aberto (menos de
    /// <see cref="MinSides"/> lados), X com uma diagonal só (trabalha num sentido do vento) e X com seções diferentes.
    /// O tirante perpendicular às barras que liga nas duas pontas (corrente de terça, pendural) não é diagonal e fica de fora.
    /// </summary>
    public static (IReadOnlyList<int> Open, IReadOnlyList<int> Lonely, IReadOnlyList<int> Mismatched) Review(ModelDocument d)
    {
        var ties = d.Members.Values.Where(m => MemberKinds.KindOf(m) == MemberKind.Bracing).ToList();
        List<int> open = [], lonely = [], mismatched = [];
        var frames = new FrameFinder(d);
        var bars = d.Members.Values.Except(ties).SelectMany(m => new[] { (Node: m.Start.Id, Bar: m), (Node: m.End.Id, Bar: m) }).ToLookup(e => e.Node, e => e.Bar);
        bool Square(Member t, Node end) => bars[end.Id].Any() && bars[end.Id].All(b =>
        {
            var (u, v) = (P(t.End) - P(t.Start), P(b.End) - P(b.Start));
            return Math.Abs(Vec3.Dot(u, v)) < 0.02 * u.Length * v.Length;
        });
        foreach (var t in ties.Where(t => !(Square(t, t.Start) && Square(t, t.End))))
        {
            if (frames.Find(t.Start, t.End) is not { Sides: >= MinSides } f)
            {
                open.Add(t.Id);
                continue;
            }

            var pair = ties.FirstOrDefault(o => (o.Start.Id == f.B.Id && o.End.Id == f.D.Id) || (o.Start.Id == f.D.Id && o.End.Id == f.B.Id));
            if (pair is null)
                lonely.Add(t.Id);
            else if (pair.Section.Name != t.Section.Name || pair.Material.Name != t.Material.Name)
                mismatched.Add(t.Id);
        }

        return (open, lonely, mismatched);
    }

    private static Vec3 P(Node n) => new(n.X, n.Y, n.Z);

    /// <summary>
    /// As duas barras podem formar um par de contraventamento: existem, são diferentes, de treliça e de um só sentido (o
    /// mesmo), e nenhuma está em outro par. As mesmas regras de <c>StructuralModel.AddBracingPair</c>.
    /// </summary>
    public static bool IsValidPair(ModelDocument d, int a, int b, bool ignoreOtherPairs = true) =>
        a != b && d.Members.TryGetValue(a, out var ma) && d.Members.TryGetValue(b, out var mb)
        && ma.Behavior == MemberBehavior.Truss && mb.Behavior == MemberBehavior.Truss
        && ma.AxialLimit != AxialLimit.None && ma.AxialLimit == mb.AxialLimit
        && (ignoreOtherPairs || !d.BracingPairs.Any(q => q.Contains(a) || q.Contains(b)));

    /// <summary>Par da barra que ainda vale, ou nulo.</summary>
    public static BracingPair? PairOf(ModelDocument d, int member) =>
        d.BracingPairs.FirstOrDefault(q => q.Contains(member) && IsValidPair(d, q.MemberA, q.MemberB));

    /// <summary>Declara as duas barras como par (issue #101); falha com a chave da mensagem se não podem.</summary>
    /// <summary>
    /// Liga as diagonais <paramref name="a"/> e <paramref name="b"/> de um X no cruzamento: nó no ponto em que se cruzam e
    /// cada diagonal em dois trechos de pórtico, rotulados nas pontas de fora e contínuos no cruzamento (o nó do meio fica
    /// com rigidez fora do plano, pela flexão das diagonais). Sem cruzamento entre as duas, nada muda. Não serve para os
    /// tirantes só de tração (<see cref="AddX"/>), que não se ligam no cruzamento.
    /// </summary>
    public static EditCommand JoinCrossing(int a, int b) =>
        new("edit.bracingJoin", d =>
        {
            if (!d.Members.TryGetValue(a, out var ma) || !d.Members.TryGetValue(b, out var mb)
                || DrawEdits.Crossing(P(ma.Start), P(ma.End), P(mb.Start), P(mb.End)) is not { } x)
                return d;
            static Member Frame(Member m) => m.With(behavior: MemberBehavior.Frame, connectionAtStart: EndConnection.Pinned, connectionAtEnd: EndConnection.Pinned, axialLimit: AxialLimit.None);
            d = d with { Members = d.Members.SetItem(a, Frame(ma)).SetItem(b, Frame(mb)) };
            d = DrawEdits.EnsureNode(d, x).Doc;
            return DrawEdits.SplitAtNodes(d, DrawEdits.MergeTolerance).Doc;
        });

    public static EditCommand Pair(int a, int b) =>
        new("edit.bracingPair", d =>
        {
            var pair = new BracingPair(Math.Min(a, b), Math.Max(a, b));
            if (d.BracingPairs.Contains(pair))
                return d;
            if (!IsValidPair(d, a, b, ignoreOtherPairs: false))
                throw new InvalidOperationException("bracingPair.invalid");
            return d with { BracingPairs = d.BracingPairs.Add(pair) };
        });

    /// <summary>Desfaz os pares das barras informadas.</summary>
    public static EditCommand Unpair(IReadOnlyCollection<int> members) =>
        new("edit.bracingUnpair", d => d with { BracingPairs = d.BracingPairs.RemoveAll(q => members.Any(q.Contains)) });
}
