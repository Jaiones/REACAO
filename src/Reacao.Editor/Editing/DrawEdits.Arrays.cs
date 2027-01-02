using System.Collections.Immutable;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Editing;

// Matriz polar e retangular, orientação das cópias (giro e disposição) e fusão de nós ao mover (roadmap 5.4b).
public static partial class DrawEdits
{
    /// <summary>
    /// Matriz polar: <paramref name="count"/> cópias, cada uma girada mais <paramref name="angle"/> (rad, regra da mão
    /// direita) em torno do eixo que passa por <paramref name="center"/> na direção <paramref name="axis"/>.
    /// </summary>
    public static EditCommand PolarArray(SelectionSet selection, Vec3 center, Vec3 axis, double angle, int count) =>
        new("edit.polarArray", d =>
        {
            var u = axis.Normalized();
            if (u.Length == 0 || angle == 0)
                return d;
            return CopyCore(d, selection, Math.Max(count, 0), (p, k) => center + Rotate(p - center, u, angle * k));
        }, count, selection.Count);

    /// <summary>
    /// Matriz retangular: <paramref name="countA"/> × <paramref name="countB"/> posições (contando a original), nas
    /// direções <paramref name="stepA"/> e <paramref name="stepB"/>.
    /// </summary>
    public static EditCommand RectangularArray(SelectionSet selection, Vec3 stepA, int countA, Vec3 stepB, int countB) =>
        new("edit.rectangularArray", d =>
        {
            int a = Math.Max(countA, 1), b = Math.Max(countB, 1);
            return CopyCore(d, selection, a * b - 1, (p, k) => p + stepA * (k % a) + stepB * (k / a));
        }, Math.Max(countA, 1) * Math.Max(countB, 1) - 1, selection.Count);

    /// <summary>Rotação de Rodrigues de <paramref name="v"/> em torno do eixo unitário <paramref name="u"/>.</summary>
    private static Vec3 Rotate(Vec3 v, Vec3 u, double angle)
    {
        double c = Math.Cos(angle), s = Math.Sin(angle);
        return v * c + Vec3.Cross(u, v) * s + u * (Vec3.Dot(u, v) * (1 - c));
    }

    private static Vec3 Row(double[,] axes, int row) => new(axes[row, 0], axes[row, 1], axes[row, 2]);

    /// <summary>
    /// A cópia com o giro e a disposição levados pela parte linear da transformação: o z local da cópia é a imagem do
    /// z local da original. No espelho (transformação imprópria) o y local se inverte, então a disposição troca
    /// esquerda e direita e os deslocamentos locais em y mudam de sinal; os deslocamentos globais seguem a transformação.
    /// </summary>
    private static Member Oriented(Member original, Member copy, Func<Vec3, Vec3> linear)
    {
        var x = linear(Vec3.UnitX);
        var y = linear(Vec3.UnitY);
        var z = linear(Vec3.UnitZ);
        if ((x - Vec3.UnitX).Length < 1e-12 && (y - Vec3.UnitY).Length < 1e-12 && (z - Vec3.UnitZ).Length < 1e-12)
            return copy; // translação: nada muda
        var mirror = Vec3.Dot(Vec3.Cross(x, y), z) < 0;

        var wanted = linear(Row(original.LocalAxes(), 2));
        var plain = copy.With(rollAngle: 0).LocalAxes();
        var roll = Math.Atan2(-Vec3.Dot(wanted, Row(plain, 1)), Vec3.Dot(wanted, Row(plain, 2)));
        roll = Math.Abs(roll) < 1e-12 ? 0 : roll;

        var placement = original.Placement;
        if (placement is not null)
        {
            Vector3 G(Vector3 v)
            {
                var r = linear(new Vec3(v.X, v.Y, v.Z));
                return new Vector3(Round(r.X), Round(r.Y), Round(r.Z));
            }

            static Vector3 FlipY(Vector3 v) => new(v.X, -v.Y, v.Z);
            placement = placement with
            {
                GlobalOffsetAtStart = G(placement.GlobalOffsetAtStart),
                GlobalOffsetAtEnd = G(placement.GlobalOffsetAtEnd),
            };
            if (mirror)
                placement = placement with
                {
                    Point = MirrorPoint(placement.Point),
                    LocalOffsetAtStart = FlipY(placement.LocalOffsetAtStart),
                    LocalOffsetAtEnd = FlipY(placement.LocalOffsetAtEnd),
                };
        }

        return copy.With(rollAngle: roll, placement: placement);
    }

    /// <summary>
    /// O apoio da cópia com as restrições e as molas levadas pela parte linear da transformação: o apoio móvel em X de uma
    /// estrutura girada 90° passa a correr em Y. Fica nos eixos globais sempre que eles bastam (engaste, rótula, apoio que
    /// só segura o vertical, giro reto); senão leva os eixos próprios.
    /// </summary>
    private static Support Turned(Support s, Func<Vec3, Vec3> linear)
    {
        Vec3[] unit = [Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ];
        // Sem giro, ou com o pé-direito esticado (que não é giro): o apoio fica como está.
        if (unit.All(u => (linear(u) - u).Length < 1e-12) || unit.Any(u => Math.Abs(linear(u).Length - 1) > 1e-9))
            return s;

        var axes = Enumerable.Range(0, 3).Select(i => linear(s.Axes is { } a ? Row(a, i) : unit[i])).ToArray();
        if (Vec3.Dot(Vec3.Cross(axes[0], axes[1]), axes[2]) < 0)
            axes[2] = axes[2] * -1; // espelho: o sentido do eixo não muda o que ele prende

        double Global(IReadOnlyList<double> k, int from, int i, int j) =>
            Enumerable.Range(0, 3).Sum(a => k[from + a] * Vec3.Dot(axes[a], unit[i]) * Vec3.Dot(axes[a], unit[j]));
        bool Diagonal(IReadOnlyList<double> k, int from) =>
            new[] { (0, 1), (0, 2), (1, 2) }.All(p => Math.Abs(Global(k, from, p.Item1, p.Item2)) <= 1e-9 * k.Skip(from).Take(3).Max());

        var fixes = s.Fixes.Select(f => f ? 1.0 : 0).ToArray();
        if (new[] { 0, 3 }.All(f => Diagonal(fixes, f) && Diagonal(s.Springs, f)))
            return new Support(s.Node, Enumerable.Range(0, 6).Select(i => Global(fixes, i / 3 * 3, i % 3, i % 3) > 0.5).ToArray(),
                Enumerable.Range(0, 6).Select(i => Global(s.Springs, i / 3 * 3, i % 3, i % 3) is var k && k > 1e-9 * s.Springs.Skip(i / 3 * 3).Take(3).Max() ? k : 0).ToArray());

        var own = new double[3, 3];
        for (var i = 0; i < 3; i++)
            (own[i, 0], own[i, 1], own[i, 2]) = (axes[i].X, axes[i].Y, axes[i].Z);
        return new Support(s.Node, s.Fixes, s.Springs) { Axes = own };
    }

    /// <summary>Ponto de inserção visto no espelho: esquerda (y+) e direita (y−) trocam.</summary>
    private static InsertionPoint MirrorPoint(InsertionPoint p)
    {
        if (p == InsertionPoint.Centroid)
            return p;
        var index = (int)p - 1;
        var column = index % 3;
        return (InsertionPoint)(index - column + (2 - column) + 1);
    }

    /// <summary>
    /// Funde os nós movidos que caíram sobre um nó parado: as barras passam para o nó parado, a barra que ficou sem
    /// comprimento ou repetida (mesmos nós de outra) sai com as cargas dela, e o apoio e as cargas nodais vão junto se
    /// o nó parado não tiver apoio. Um nó usado por casca, sólido, diafragma ou vínculo não se funde.
    /// </summary>
    private static ModelDocument MergeMovedNodes(ModelDocument d, IReadOnlySet<int> moved)
    {
        var tied = d.Shells.Values.SelectMany(s => s.Nodes).Concat(d.Solids.Values.SelectMany(s => s.Nodes))
            .Concat(d.Diaphragms.SelectMany(x => x.Nodes)).Concat(d.RigidBodies.SelectMany(x => x.Nodes))
            .Concat(d.EqualConstraints.SelectMany(x => x.Nodes)).Select(n => n.Id).ToHashSet();
        var target = new Dictionary<int, Node>();
        foreach (var id in moved.Where(i => !tied.Contains(i)))
        {
            var n = d.Nodes[id];
            if (d.Nodes.Values.FirstOrDefault(o => !moved.Contains(o.Id) && Math.Abs(o.X - n.X) <= MergeTolerance
                    && Math.Abs(o.Y - n.Y) <= MergeTolerance && Math.Abs(o.Z - n.Z) <= MergeTolerance) is { } t)
                target[id] = t;
        }

        if (target.Count == 0)
            return d;

        Node To(Node n) => target.GetValueOrDefault(n.Id) ?? n;
        var members = d.Members;
        var drop = new List<int>();
        foreach (var m in d.Members.Values.Where(m => target.ContainsKey(m.Start.Id) || target.ContainsKey(m.End.Id)))
        {
            var (a, b) = (To(m.Start), To(m.End));
            if (a.Id == b.Id || members.Values.Any(o => o.Id != m.Id && ((o.Start.Id == a.Id && o.End.Id == b.Id) || (o.Start.Id == b.Id && o.End.Id == a.Id))))
                drop.Add(m.Id);
            else
                members = members.SetItem(m.Id, m.With(start: a, end: b));
        }

        var supports = d.Supports;
        foreach (var (from, to) in target)
            if (supports.TryGetValue(from, out var s) && !supports.ContainsKey(to.Id))
                supports = supports.Add(to.Id, s.With(to));

        object Retarget(object load) => load switch
        {
            NodalLoad l when target.TryGetValue(l.Node.Id, out var t) => l with { Node = t },
            SupportDisplacement l when target.TryGetValue(l.Node.Id, out var t) && !d.Supports.ContainsKey(t.Id) => l with { Node = t },
            _ => load,
        };

        // Ligações, juntas de madeira e fundações do nó fundido passam ao nó que ficou, se ele ainda não tem as suas.
        int Node(int id) => target.TryGetValue(id, out var t) ? t.Id : id;
        bool Free(Func<int, bool> taken, int id) => !target.TryGetValue(id, out var t) || !taken(t.Id);
        var merged = d with
        {
            Connections = d.Connections.Select(c => target.ContainsKey(c.Node) ? c.AtNode(Node(c.Node)) : c).ToImmutableList(),
            TimberJoints = d.TimberJoints.Where(j => Free(n => d.TimberJoints.Any(x => x.Node == n), j.Node))
                .Select(j => j with { Node = Node(j.Node) }).ToImmutableList(),
            Foundations = d.Foundations.Where(f => f.Nodes.All(n => Free(t => d.Foundations.Any(x => x.Nodes.Contains(t)), n)))
                .Select(f => f with { Columns = f.Columns.Select(c => c with { Node = Node(c.Node) }).ToList(), LeverNode = f.LeverNode is { } l ? Node(l) : null })
                .ToImmutableList(),
            StripFootings = d.StripFootings.Select(s => s.Tie?.InnerNodes is { } inner && inner.Any(target.ContainsKey) ? s with { Tie = s.Tie with { InnerNodes = inner.Select(Node).Distinct().ToList() } } : s).ToImmutableList(),
            PileGroups = d.PileGroups.Select(g => g.Nodes.Any(target.ContainsKey) ? g with { Nodes = g.Nodes.Select(Node).Distinct().ToList() } : g).ToImmutableList(),
            Members = members,
            Supports = supports,
            LoadCases = d.LoadCases.Select(c => c with { Loads = c.Loads.Select(Retarget).ToImmutableList() }).ToImmutableList(),
        };
        return ModelEdits.DeleteCore(merged, target.Keys, drop);
    }
}
