using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Editing;

/// <summary>O que a última cruz criou: diagonais novas e quantos lados do quadro estão fechados (4 = quadro fechado; lado entre dois apoios conta).</summary>
public sealed record BracingReport(IReadOnlyList<int> Members, int FramedSides);

/// <summary>
/// Contraventamento em X (lote C de 05/12, ADR 0037), como o tirante do CYPE 3D: dois cantos opostos de um quadro dão
/// as duas diagonais, só de tração e do tipo Tirante, com a mesma seção. Os outros dois cantos são os nós que fecham o
/// paralelogramo; havendo mais de um par, vale o que tem mais lados com barra.
/// </summary>
public static class BracingEdits
{
    private const double Tolerance = 1e-4;

    /// <summary>Lados com barra (ou entre apoios) para aceitar a cruz: o CYPE exige quadro fechado; com três, a tela avisa.</summary>
    public const int MinSides = 3;

    /// <summary>Os outros dois cantos do quadro de diagonal a–c, com o número de lados que têm barra; nulo se não há.</summary>
    public static (Node B, Node D, int Sides)? Frame(ModelDocument d, Node a, Node c)
    {
        var center = new Vec3(a.X + c.X, a.Y + c.Y, a.Z + c.Z) * 0.5;
        var ac = new Vec3(c.X - a.X, c.Y - a.Y, c.Z - a.Z);
        var nodes = d.Nodes.Values.Where(n => n.Id != a.Id && n.Id != c.Id).ToList();
        (Node, Node, int)? best = null;
        foreach (var b in nodes)
        {
            var target = center * 2 - P(b);
            var dn = nodes.FirstOrDefault(n => n.Id != b.Id && (P(n) - target).Length <= Tolerance);
            if (dn is null || b.Id > dn.Id || Vec3.Cross(ac, P(dn) - P(b)).Length <= Tolerance)
                continue;
            var sides = new[] { (a, b), (b, c), (c, dn), (dn, a) }.Count(s => Linked(d, s.Item1, s.Item2));
            if (best is null || sides > best.Value.Item3)
                best = (b, dn, sides);
        }

        return best;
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
    /// </summary>
    public static (IReadOnlyList<int> Open, IReadOnlyList<int> Lonely, IReadOnlyList<int> Mismatched) Review(ModelDocument d)
    {
        var ties = d.Members.Values.Where(m => MemberKinds.KindOf(m) == MemberKind.Bracing).ToList();
        List<int> open = [], lonely = [], mismatched = [];
        foreach (var t in ties)
        {
            if (Frame(d, t.Start, t.End) is not { Sides: >= MinSides } f)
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

    // Lado entre dois apoios conta como fechado: o CYPE aceita o quadro de três lados que chega aos apoios.
    private static bool Linked(ModelDocument d, Node p, Node q) =>
        (d.Supports.ContainsKey(p.Id) && d.Supports.ContainsKey(q.Id)) || d.Members.Values.Any(m => (m.Start.Id == p.Id && m.End.Id == q.Id) || (m.Start.Id == q.Id && m.End.Id == p.Id));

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
