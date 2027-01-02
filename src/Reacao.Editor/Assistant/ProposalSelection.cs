using System.Collections.Immutable;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.Editor.Assistant;

/// <summary>
/// O que uma proposta toca no modelo, para o painel selecionar na vista (issue #89): nós, barras, lajes e panos que ela muda,
/// remove ou cria, mais os elementos das cargas novas, desde que existam em <c>current</c>. Antes da aprovação, o que ela
/// cria ainda não existe e fica de fora; depois, entra.
/// </summary>
public static class ProposalSelection
{
    public static SelectionSet Touched(ModelDocument before, ModelDocument after, ModelDocument current)
    {
        static IEnumerable<int> Diff<T>(ImmutableSortedDictionary<int, T> a, ImmutableSortedDictionary<int, T> b) where T : class =>
            a.Keys.Union(b.Keys).Where(id => !(a.TryGetValue(id, out var x) && b.TryGetValue(id, out var y) && (ReferenceEquals(x, y) || Equals(x, y))));

        var nodes = Diff(before.Nodes, after.Nodes).ToHashSet();
        var members = Diff(before.Members, after.Members).ToHashSet();
        // Apoios e fundações ficam no nó: a vista mostra o nó do apoio mudado e os dos pilares da fundação nova ou mudada.
        nodes.UnionWith(Diff(before.Supports, after.Supports));
        var oldFoundations = before.Foundations.ToHashSet(ReferenceEqualityComparer.Instance);
        var newFoundations = after.Foundations.ToHashSet(ReferenceEqualityComparer.Instance);
        nodes.UnionWith(after.Foundations.Where(f => !oldFoundations.Contains(f)).Concat(before.Foundations.Where(f => !newFoundations.Contains(f)))
            .SelectMany(f => f.Columns.Select(c => c.Node)));
        var old = before.LoadCases.SelectMany(c => c.Loads).ToHashSet(ReferenceEqualityComparer.Instance);
        foreach (var load in after.LoadCases.SelectMany(c => c.Loads).Where(l => !old.Contains(l)))
        {
            foreach (var p in load.GetType().GetProperties())
            {
                switch (p.GetValue(load))
                {
                    case Member m: members.Add(m.Id); break;
                    case Node n: nodes.Add(n.Id); break;
                }
            }
        }

        return SelectionSet.Of(
            nodes: nodes.Where(current.Nodes.ContainsKey),
            members: members.Where(current.Members.ContainsKey),
            panels: Diff(before.LoadPanels, after.LoadPanels).Where(current.LoadPanels.ContainsKey),
            plates: Diff(before.Plates, after.Plates).Where(current.Plates.ContainsKey));
    }
}
