using System.Collections.Immutable;
using Reacao.Core.Model;
using Reacao.Editor.Document;

namespace Reacao.Editor.Editing;

/// <summary>
/// Edições básicas do documento. As ferramentas de desenho e edição (roteiro v0.2, item 5) montam sobre estas.
/// </summary>
public static class ModelEdits
{
    /// <summary>Acrescenta um nó (número automático se não informado).</summary>
    public static EditCommand AddNode(double x, double y, double z, int? id = null) =>
        new("edit.addNode", d =>
        {
            var n = id ?? d.NextNodeId;
            if (d.Nodes.ContainsKey(n))
                throw new InvalidOperationException($"Já existe um nó com número {n}.");
            return d with { Nodes = d.Nodes.Add(n, new Node(n, x, y, z)) };
        });

    /// <summary>Move nós por um vetor.</summary>
    public static EditCommand MoveNodes(IReadOnlyCollection<int> ids, double dx, double dy, double dz) =>
        new("edit.moveNodes", d =>
        {
            if (ids.Count == 0 || (dx == 0 && dy == 0 && dz == 0))
                return d;
            var nodes = d.Nodes;
            foreach (var id in ids)
            {
                var n = d.Nodes[id];
                nodes = nodes.SetItem(id, new Node(id, n.X + dx, n.Y + dy, n.Z + dz));
            }

            return d with { Nodes = nodes };
        }, ids.Count);

    /// <summary>
    /// Apaga barras e, junto, as cargas aplicadas nelas. Os nós ficam.
    /// </summary>
    public static EditCommand DeleteMembers(IReadOnlyCollection<int> ids) =>
        new("edit.deleteMembers", d =>
        {
            var set = ids.Where(d.Members.ContainsKey).ToHashSet();
            if (set.Count == 0)
                return d;
            return d with
            {
                Members = d.Members.RemoveRange(set),
                LoadCases = d.LoadCases.Select(c => c with { Loads = c.Loads.RemoveAll(l => MemberOf(l) is { } m && set.Contains(m)) }).ToImmutableList(),
            };
        }, ids.Count);

    /// <summary>Troca a seção das barras informadas.</summary>
    public static EditCommand SetSection(IReadOnlyCollection<int> ids, Section section) =>
        new("edit.setSection", d =>
        {
            var members = d.Members;
            var changed = false;
            foreach (var id in ids)
            {
                var m = d.Members[id];
                if (m.Section == section)
                    continue;
                members = members.SetItem(id, m.With(section: section));
                changed = true;
            }

            return changed ? d with { Members = members } : d;
        }, ids.Count, section.Name);

    /// <summary>Renomeia um caso de carga.</summary>
    public static EditCommand RenameLoadCase(int key, string name) =>
        new("edit.renameLoadCase", d =>
        {
            var i = d.LoadCases.FindIndex(c => c.Key == key);
            if (i < 0 || d.LoadCases[i].Name == name)
                return d;
            return d with { LoadCases = d.LoadCases.SetItem(i, d.LoadCases[i] with { Name = name }) };
        }, name);

    private static int? MemberOf(object load) => load switch
    {
        MemberUniformLoad l => l.Member.Id,
        MemberDistributedLoad l => l.Member.Id,
        MemberPointLoad l => l.Member.Id,
        MemberPointMoment l => l.Member.Id,
        MemberDistributedMoment l => l.Member.Id,
        MemberTemperatureLoad l => l.Member.Id,
        MemberElongation l => l.Member.Id,
        _ => null,
    };
}
