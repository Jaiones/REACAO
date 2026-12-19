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
                BracingPairs = d.BracingPairs.RemoveAll(q => set.Contains(q.MemberA) || set.Contains(q.MemberB)),
                LoadCases = d.LoadCases.Select(c => c with { Loads = c.Loads.RemoveAll(l => MemberOf(l) is { } m && set.Contains(m)) }).ToImmutableList(),
            };
        }, ids.Count);

    /// <summary>
    /// Apaga nós e tudo o que depende deles: barras, apoios, cascas e sólidos ligados, as cargas desses elementos e
    /// dos nós; os nós saem também dos diafragmas e vínculos (que somem se ficarem com menos de dois nós).
    /// </summary>
    public static EditCommand DeleteNodes(IReadOnlyCollection<int> ids) =>
        new("edit.deleteNodes", d => DeleteCore(d, ids, []), ids.Count);

    /// <summary>Apaga a seleção (nós em cascata e barras); o nome do passo traz quantos elementos foram.</summary>
    public static EditCommand DeleteSelection(SelectionSet selection) =>
        new("edit.deleteSelection", d =>
        {
            var next = DeleteCore(d, selection.Nodes, selection.Members);
            foreach (var id in selection.Panels)
                next = PanelEdits.Delete(id).Apply(next);
            if (!selection.Plates.IsEmpty)
                next = PlateEdits.DeletePlates(selection.Plates).Apply(next);
            if (!selection.Supports.IsEmpty)
                next = DrawEdits.SetSupports(selection.Supports, SupportType.None).Apply(next);
            if (!selection.Shells.IsEmpty)
                next = DeleteShells(next, selection.Shells);
            if (!selection.Solids.IsEmpty)
                next = DeleteSolids(next, selection.Solids);
            if (!selection.Loads.IsEmpty)
                next = next with { LoadCases = next.LoadCases.Select(c => c with { Loads = c.Loads.RemoveAll(selection.Loads.Contains) }).ToImmutableList() };
            return next;
        }, selection.Count);

    /// <summary>Apaga as cascas e as cargas delas; os nós ficam.</summary>
    internal static ModelDocument DeleteShells(ModelDocument d, IEnumerable<int> ids)
    {
        var set = ids.Where(d.Shells.ContainsKey).ToHashSet();
        if (set.Count == 0)
            return d;
        return d with
        {
            Shells = d.Shells.RemoveRange(set),
            LoadCases = d.LoadCases.Select(c => c with { Loads = c.Loads.RemoveAll(l => ShellOf(l) is { } sh && set.Contains(sh)) }).ToImmutableList(),
        };
    }

    /// <summary>Apaga os sólidos e as cargas nas faces deles; os nós ficam.</summary>
    internal static ModelDocument DeleteSolids(ModelDocument d, IEnumerable<int> ids)
    {
        var set = ids.Where(d.Solids.ContainsKey).ToHashSet();
        if (set.Count == 0)
            return d;
        return d with
        {
            Solids = d.Solids.RemoveRange(set),
            LoadCases = d.LoadCases.Select(c => c with { Loads = c.Loads.RemoveAll(l => SolidOf(l) is { } so && set.Contains(so)) }).ToImmutableList(),
        };
    }

    internal static ModelDocument DeleteCore(ModelDocument d, IEnumerable<int> nodeIds, IEnumerable<int> memberIds)
    {
        var nodes = nodeIds.Where(d.Nodes.ContainsKey).ToHashSet();
        var members = memberIds.Where(d.Members.ContainsKey).ToHashSet();
        if (nodes.Count == 0 && members.Count == 0)
            return d;

        members.UnionWith(d.Members.Values.Where(m => nodes.Contains(m.Start.Id) || nodes.Contains(m.End.Id)).Select(m => m.Id));
        var shells = d.Shells.Values.Where(s => s.Nodes.Any(n => nodes.Contains(n.Id))).Select(s => s.Id).ToHashSet();
        var solids = d.Solids.Values.Where(s => s.Nodes.Any(n => nodes.Contains(n.Id))).Select(s => s.Id).ToHashSet();

        bool Dead(object load) =>
            (MemberOf(load) is { } m && members.Contains(m))
            || (NodeOf(load) is { } n && nodes.Contains(n))
            || (ShellOf(load) is { } sh && shells.Contains(sh))
            || (SolidOf(load) is { } so && solids.Contains(so));

        IReadOnlyList<Node> Keep(IReadOnlyList<Node> list) => list.Where(n => !nodes.Contains(n.Id)).ToList();

        return d with
        {
            Nodes = d.Nodes.RemoveRange(nodes),
            Members = d.Members.RemoveRange(members),
            BracingPairs = d.BracingPairs.RemoveAll(q => members.Contains(q.MemberA) || members.Contains(q.MemberB)),
            Supports = d.Supports.RemoveRange(nodes),
            Shells = d.Shells.RemoveRange(shells),
            Solids = d.Solids.RemoveRange(solids),
            Diaphragms = d.Diaphragms.Select(x => x with { Nodes = Keep(x.Nodes) }).Where(x => x.Nodes.Count >= 2).ToImmutableList(),
            RigidBodies = d.RigidBodies.Select(x => x with { Nodes = Keep(x.Nodes) }).Where(x => x.Nodes.Count >= 2).ToImmutableList(),
            EqualConstraints = d.EqualConstraints.Select(x => x with { Nodes = Keep(x.Nodes) }).Where(x => x.Nodes.Count >= 2).ToImmutableList(),
            LoadCases = d.LoadCases.Select(c => c with { Loads = c.Loads.RemoveAll(Dead) }).ToImmutableList(),
        };
    }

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

    internal static int? MemberOf(object load) => load switch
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

    internal static int? NodeOf(object load) => load switch
    {
        NodalLoad l => l.Node.Id,
        SupportDisplacement l => l.Node.Id,
        _ => null,
    };

    private static int? ShellOf(object load) => load switch
    {
        ShellPressure l => l.Shell.Id,
        ShellTemperature l => l.Shell.Id,
        ShellPointLoad l => l.Shell.Id,
        ShellEdgeLoad l => l.Shell.Id,
        _ => null,
    };

    private static int? SolidOf(object load) => load switch
    {
        SolidFaceLoad l => l.Solid.Id,
        SolidTemperature l => l.Solid.Id,
        SolidPressure l => l.Solid.Id,
        _ => null,
    };
}
