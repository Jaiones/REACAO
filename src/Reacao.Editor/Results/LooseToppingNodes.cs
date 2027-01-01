using Reacao.Core.Model;

namespace Reacao.Editor.Results;

/// <summary>
/// Nós da capa sem flexão (vigota biapoiada, alveolar e steel deck com capa, ADR 00199 e 00200) fora das barras. Só 1/1000 da
/// rigidez da capa os segura, então o deslocamento deles não tem sentido físico: a laje desce o que descem as vigotas e as vigas.
/// </summary>
public static class LooseToppingNodes
{
    /// <summary>Nós soltos da capa no modelo de análise; vazio sem laje desse tipo.</summary>
    public static IReadOnlySet<int> Of(StructuralModel? model)
    {
        var loose = Shells(model).SelectMany(s => s.Nodes).Select(n => n.Id).ToHashSet();
        if (loose.Count > 0)
        {
            loose.ExceptWith(model!.Members.SelectMany(m => new[] { m.Start.Id, m.End.Id }));
            loose.ExceptWith(model.Supports.Select(s => s.Node.Id));
            loose.ExceptWith(model.Shells.Where(s => s.Modifiers is not { Topping: true }).SelectMany(s => s.Nodes).Select(n => n.Id));
        }

        return loose;
    }

    /// <summary>
    /// Valor nos nós soltos tirado dos vizinhos na malha, pelo inverso da distância, a partir dos nós das barras: entre duas
    /// vigotas fica a reta entre elas.
    /// </summary>
    internal static Dictionary<int, double> Fill(StructuralModel model, Func<Node, double> value)
    {
        var filled = new Dictionary<int, double>();
        var loose = Of(model);
        if (loose.Count == 0)
            return filled;
        var near = Shells(model).SelectMany(s => s.Nodes.Zip(s.Nodes.Skip(1).Append(s.Nodes[0])))
            .SelectMany(e => new[] { (At: e.First, Next: e.Second), (At: e.Second, Next: e.First) }).Where(e => loose.Contains(e.At.Id)).Distinct().ToLookup(e => e.At.Id);
        for (var left = loose.ToHashSet(); left.Count > 0; left.RemoveWhere(filled.ContainsKey))
        {
            var ring = new List<(int Id, double Value)>();
            foreach (var id in left)
            {
                var known = near[id].Where(e => !left.Contains(e.Next.Id))
                    .Select(e => (W: 1 / Math.Max(1e-9, Length(e.At, e.Next)), V: filled.TryGetValue(e.Next.Id, out var v) ? v : value(e.Next))).ToList();
                if (known.Count > 0)
                    ring.Add((id, known.Sum(k => k.W * k.V) / known.Sum(k => k.W)));
            }

            if (ring.Count == 0)
                break; // pedaço da capa sem nenhuma barra
            foreach (var (id, v) in ring)
                filled[id] = v;
        }

        return filled;
    }

    /// <summary>
    /// Para a análise modal: prende a translação vertical de cada nó solto à do nó de barra mais próximo pela malha da capa. Sem
    /// isso a massa desses nós, segura só pelo 1/1000 da flexão, dá modos locais sem sentido físico (a partir de 6 Hz numa casa);
    /// com ela, a massa da capa anda com as vigotas, como na laje real. Devolve quantos nós foram presos.
    /// </summary>
    internal static int TieToRibs(StructuralModel model)
    {
        var loose = Of(model);
        if (loose.Count == 0)
            return 0;
        // Um nó escravo não pode ser mestre de outra restrição: esses ficam fora, dos dois lados.
        var bound = model.RigidBodies.SelectMany(b => b.Nodes.Skip(1)).Concat(model.EqualConstraints.SelectMany(c => c.Nodes)).Select(n => n.Id).ToHashSet();
        var edges = Shells(model).SelectMany(s => s.Nodes.Zip(s.Nodes.Skip(1).Append(s.Nodes[0])))
            .SelectMany(e => new[] { (e.First, e.Second), (e.Second, e.First) }).ToLookup(e => e.Item1.Id, e => e.Item2);
        var master = new Dictionary<int, Node>();
        var ring = Shells(model).SelectMany(s => s.Nodes).Where(n => !loose.Contains(n.Id) && !bound.Contains(n.Id)).DistinctBy(n => n.Id).ToList();
        foreach (var n in ring)
            master[n.Id] = n;
        while (ring.Count > 0)
        {
            var next = new List<Node>();
            foreach (var n in ring)
                foreach (var m in edges[n.Id])
                    if (loose.Contains(m.Id) && !bound.Contains(m.Id) && master.TryAdd(m.Id, master[n.Id]))
                        next.Add(m);
            ring = next;
        }

        var dofs = new[] { false, false, true, false, false, false };
        var tied = 0;
        foreach (var g in loose.Where(master.ContainsKey).Select(id => (Node: model.GetNode(id), Master: master[id])).GroupBy(x => x.Master.Id))
        {
            model.AddEqualConstraint($"capa solta {g.Key}", dofs, [g.First().Master, .. g.Select(x => x.Node)]);
            tied += g.Count();
        }

        return tied;
    }

    private static IEnumerable<ShellElement> Shells(StructuralModel? model) => model?.Shells.Where(s => s.Modifiers is { Topping: true }) ?? [];

    private static double Length(Node a, Node b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y) + (a.Z - b.Z) * (a.Z - b.Z));
}
