using System.Collections.Immutable;
using Reacao.Core.Model;
using Reacao.Core.Meshing;
using Reacao.Editor.Document;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Editing;

public static partial class DrawEdits
{
    /// <summary>
    /// O que fica fora do registro da barra e do nó e vai junto na cópia: o grupo de barras e o de flecha (a cópia entra
    /// no mesmo), a peça (vira outra, se todas as barras dela foram copiadas), o par do X, o diafragma e os vínculos, a fundação (se todos os pilares dela foram)
    /// e a ligação (nó e barras copiados). Ligação espelhada não vai: as chapas têm lado; o aviso fica com a tela.
    /// </summary>
    private static ModelDocument CopyAttached(ModelDocument d, ModelDocument result,
        IReadOnlyDictionary<int, Node> nodes, IReadOnlyDictionary<int, Member> members, Func<Vec3, Vec3> linear)
    {
        if (members.Count == 0 && nodes.Count == 0)
            return result;
        IReadOnlyList<int> Join(IReadOnlyList<int> ids) => [.. ids, .. ids.Where(members.ContainsKey).Select(id => members[id].Id)];
        result = result with
        {
            MemberGroups = result.MemberGroups.Select(g => g with { Members = Join(g.Members) }).ToImmutableList(),
            DeflectionGroups = result.DeflectionGroups.Select(g => g with { Members = Join(g.Members) }).ToImmutableList(),
        };
        foreach (var piece in d.Pieces.Where(p => p.Members.All(members.ContainsKey)))
            result = result with { Pieces = result.Pieces.Add(new MemberPiece(PieceEdits.NextName(result), [.. piece.Members.Select(id => members[id].Id)])) };

        foreach (var q in d.BracingPairs)
            if (members.TryGetValue(q.MemberA, out var a) && members.TryGetValue(q.MemberB, out var b))
                result = result with { BracingPairs = result.BracingPairs.Add(new BracingPair(Math.Min(a.Id, b.Id), Math.Max(a.Id, b.Id))) };

        var (x, y, z) = (linear(Vec3.UnitX), linear(Vec3.UnitY), linear(Vec3.UnitZ));
        // Diafragma, corpo rígido e nós iguais com todos os nós copiados: a cópia sem eles seria outra estrutura. O que
        // encosta num que já existe (planta espelhada pelo eixo dela) entra nele.
        ImmutableList<T> Linked<T>(ImmutableList<T> from, ImmutableList<T> into, Func<T, IReadOnlyList<Node>> of, Func<T, IReadOnlyList<Node>, T> with)
        {
            foreach (var c in from.Where(c => of(c).All(n => nodes.ContainsKey(n.Id))))
            {
                var copy = of(c).Select(n => nodes[n.Id]).DistinctBy(n => n.Id).ToList();
                var at = into.FindIndex(o => of(o).Any(n => copy.Any(m => m.Id == n.Id)));
                if (at >= 0)
                    into = into.SetItem(at, with(into[at], [.. of(into[at]).Concat(copy).DistinctBy(n => n.Id)]));
                else if (copy.Count >= 2)
                    into = into.Add(with(c, copy));
            }

            return into;
        }

        result = result with { RigidBodies = Linked(d.RigidBodies, result.RigidBodies, c => c.Nodes, (c, n) => c with { Nodes = n }) };
        if (Math.Abs(z.Z) > 1 - 1e-9) // o diafragma é horizontal
            result = result with { Diaphragms = Linked(d.Diaphragms, result.Diaphragms, c => c.Nodes, (c, n) => c with { Nodes = n }) };
        // shortcut: os graus iguais são globais; na cópia girada fora de 180° só vão se X e Y estiverem marcados juntos.
        result = result with
        {
            EqualConstraints = Linked([.. d.EqualConstraints.Where(c => Math.Abs(x.X) > 1 - 1e-9 && Math.Abs(y.Y) > 1 - 1e-9 && Math.Abs(z.Z) > 1 - 1e-9
                || Math.Abs(z.Z) > 1 - 1e-9 && c.Dofs[0] == c.Dofs[1] && c.Dofs[3] == c.Dofs[4])], result.EqualConstraints, c => c.Nodes, (c, n) => c with { Nodes = n }),
        };
        if (Math.Abs(z.Z - 1) < 1e-9)
        {
            foreach (var f in d.Foundations.Where(f => f.Columns.All(c => nodes.ContainsKey(c.Node))))
            {
                // A cópia caiu sobre um nó que já tem fundação (matriz polar de volta completa, nós unidos): fica a que existe.
                if (f.Columns.Any(c => result.Foundations.Any(o => o.Columns.Any(oc => oc.Node == nodes[c.Node].Id))))
                    continue;
                var offset = linear(new Vec3(f.OffsetX, f.OffsetY, 0));
                var axis = linear(new Vec3(Math.Cos(f.Rotation), Math.Sin(f.Rotation), 0));
                var id = result.Foundations.Count == 0 ? 1 : result.Foundations.Max(o => o.Id) + 1;
                result = result with
                {
                    Foundations = result.Foundations.Add(f with
                    {
                        Id = id,
                        Columns = [.. f.Columns.Select(c => c with { Node = nodes[c.Node].Id })],
                        OffsetX = Round(offset.X),
                        OffsetY = Round(offset.Y),
                        Rotation = Math.Abs(axis.Y) < 1e-12 && axis.X > 0 ? 0 : Math.Atan2(axis.Y, axis.X),
                    }),
                };
            }
        }

        if (Vec3.Dot(Vec3.Cross(x, y), z) > 0)
        {
            int Map(int id) => members.TryGetValue(id, out var m) ? m.Id : id;
            foreach (var c in d.Connections.Where(c => nodes.ContainsKey(c.Node) && MembersOf(c).All(members.ContainsKey)))
                if (!result.Connections.Any(o => o.Node == nodes[c.Node].Id && o.SupportedMember == Map(c.SupportedMember)))
                    result = result with { Connections = result.Connections.Add(c.WithMembers(Map).AtNode(nodes[c.Node].Id).WithId(ConnectionEdits.NextId(result))) };
        }

        return result;
    }

    /// <summary>
    /// O que some de um documento para o outro fora das barras, nós e superfícies: ligações, fundações, cargas,
    /// armaduras e lugares em grupos, peças e grupos de flecha (para a tela dizer o que foi junto ao apagar).
    /// </summary>
    public static (int Connections, int Foundations, int Loads, int Reinforcements, int Groups) Dropped(ModelDocument before, ModelDocument after)
    {
        static int Places(ModelDocument d) => d.MemberGroups.Sum(g => g.Members.Count) + d.DeflectionGroups.Sum(g => g.Members.Count) + d.Pieces.Sum(p => p.Members.Count);
        static int Bars(ModelDocument d) => d.Reinforcements.Count + d.SlabReinforcements.Count;
        int Lost(Func<ModelDocument, int> count) => Math.Max(0, count(before) - count(after));
        return (Lost(d => d.Connections.Count), Lost(d => d.Foundations.Count), Lost(d => d.LoadCases.Sum(c => c.Loads.Count)), Lost(Bars), Lost(Places));
    }

    /// <summary>Ligações que vão junto numa cópia da seleção (nó e todas as barras dela copiados); no espelho elas ficam de fora.</summary>
    public static int ConnectionsWithin(ModelDocument d, SelectionSet selection)
    {
        var nodes = NodesOf(d, selection);
        return d.Connections.Count(c => nodes.Contains(c.Node) && MembersOf(c).All(selection.Members.Contains));
    }

    /// <summary>Barras de que a ligação depende (a fundação, 0, fica de fora).</summary>
    internal static IEnumerable<int> MembersOf(SteelConnection c)
    {
        var ids = new List<int>();
        c.WithMembers(id => { ids.Add(id); return id; });
        return ids.Where(id => id != 0);
    }
}
