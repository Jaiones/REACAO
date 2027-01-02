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

            return DrawEdits.SurfacesFollowNodes(d, d with { Nodes = nodes });
        }, ids.Count);

    /// <summary>
    /// Barras, apoios, cascas e sólidos guardam uma cópia dos seus nós. Quando a edição move nós, as cópias vão para a posição
    /// nova: sem isso, a edição seguinte que lê o comprimento ou os eixos da barra (carga no meio do vão, mísula, cabos da
    /// laje) usava a geometria de antes.
    /// </summary>
    internal static ModelDocument Reattach(ModelDocument before, ModelDocument after)
    {
        if (ReferenceEquals(before.Nodes, after.Nodes))
            return after;
        var moved = after.Nodes.Values.Where(n => before.Nodes.TryGetValue(n.Id, out var old) && !Same(old, n)).ToDictionary(n => n.Id);
        if (moved.Count == 0)
            return after;
        bool Stale(Node n) => moved.TryGetValue(n.Id, out var now) && !Same(n, now);
        Node N(Node n) => moved.GetValueOrDefault(n.Id, n);
        return after with
        {
            Members = after.Members.SetItems(after.Members.Where(p => Stale(p.Value.Start) || Stale(p.Value.End))
                .Select(p => KeyValuePair.Create(p.Key, p.Value.With(start: N(p.Value.Start), end: N(p.Value.End))))),
            Supports = after.Supports.SetItems(after.Supports.Where(p => Stale(p.Value.Node)).Select(p => KeyValuePair.Create(p.Key, p.Value.With(N(p.Value.Node))))),
            Shells = after.Shells.SetItems(after.Shells.Where(p => p.Value.Nodes.Any(Stale))
                .Select(p => KeyValuePair.Create(p.Key, p.Value.With([.. p.Value.Nodes.Select(N)])))),
            Solids = after.Solids.SetItems(after.Solids.Where(p => p.Value.Nodes.Any(Stale))
                .Select(p => KeyValuePair.Create(p.Key, p.Value.With([.. p.Value.Nodes.Select(N)])))),
        };

        static bool Same(Node a, Node b) => ReferenceEquals(a, b) || a.X == b.X && a.Y == b.Y && a.Z == b.Z;
    }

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
            next = selection.Stairs.Aggregate(next, (doc, id) => StairEdits.Remove(id).Apply(doc));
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

        var chosen = members.ToHashSet();
        members.UnionWith(d.Members.Values.Where(m => nodes.Contains(m.Start.Id) || nodes.Contains(m.End.Id)).Select(m => m.Id));
        nodes.UnionWith(Orphaned(d, chosen, members));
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

    /// <summary>
    /// Pontas apoiadas das barras escolhidas para apagar que ficam sem barra, casca, sólido, restrição nem canto de laje ou pano:
    /// vão junto, com o apoio e a fundação. Apagar um pórtico do galpão deixava os três apoios e as sapatas dele sem pilar
    /// (passeio do galpão, 02/01). Nó sem apoio fica, como antes; e quem apaga um nó leva só o apoio dele.
    /// </summary>
    private static IEnumerable<int> Orphaned(ModelDocument d, HashSet<int> chosen, HashSet<int> members)
    {
        if (chosen.Count == 0)
            return [];
        var ends = chosen.SelectMany(id => new[] { d.Members[id].Start.Id, d.Members[id].End.Id }).Where(d.Supports.ContainsKey).ToHashSet();
        ends.ExceptWith(d.Members.Values.Where(m => !members.Contains(m.Id)).SelectMany(m => new[] { m.Start.Id, m.End.Id }));
        ends.ExceptWith(d.Shells.Values.SelectMany(s => s.Nodes.Select(n => n.Id)));
        ends.ExceptWith(d.Solids.Values.SelectMany(s => s.Nodes.Select(n => n.Id)));
        ends.ExceptWith(d.Diaphragms.SelectMany(x => x.Nodes).Concat(d.RigidBodies.SelectMany(x => x.Nodes)).Concat(d.EqualConstraints.SelectMany(x => x.Nodes)).Select(n => n.Id));
        var corners = d.Plates.Values.SelectMany(p => p.Outline).Concat(d.LoadPanels.Values.SelectMany(p => p.Outline)).ToList();
        ends.RemoveWhere(id => d.Nodes[id] is var n && corners.Any(v => Math.Abs(v.X - n.X) < 1e-3 && Math.Abs(v.Y - n.Y) < 1e-3 && Math.Abs(v.Z - n.Z) < 1e-3));
        return ends;
    }

    /// <summary>
    /// Tira o que ficou apontando para nó, barra, laje ou pano que não existe mais (as mesmas regras com que o arquivo é
    /// gravado), para a tela não trabalhar com registros soltos até salvar. Chamado a cada edição; sem nada solto,
    /// devolve o mesmo documento.
    /// </summary>
    public static ModelDocument DropDangling(ModelDocument d)
    {
        bool M(int id) => d.Members.ContainsKey(id);
        bool At(int member, int node) => d.Members.TryGetValue(member, out var m) && d.Nodes.TryGetValue(node, out var n) && Passes(m, n);
        bool ConnectionOk(SteelConnection c) => d.Nodes.ContainsKey(c.Node) && (c.SupportingMember == 0 || At(c.SupportingMember, c.Node))
            && At(c.SupportedMember, c.Node) && ((c as GenericConnection)?.OtherMembers ?? []).All(M);
        ImmutableList<T> Keep<T>(ImmutableList<T> list, Func<T, bool> ok) => list.All(ok) ? list : list.Where(ok).ToImmutableList();
        ImmutableList<T> Trim<T>(ImmutableList<T> list, Func<T, IReadOnlyList<int>> members, Func<T, List<int>, T> with, int min) =>
            list.All(x => members(x).All(M)) ? list
            : list.Select(x => members(x).All(M) ? x : with(x, members(x).Where(M).ToList())).Where(x => members(x).Count >= min).ToImmutableList();

        var panels = d.LoadPanels;
        foreach (var p in d.LoadPanels.Values.Where(p => p.Members?.All(M) == false))
            panels = panels.SetItem(p.Id, p with { Members = p.Members!.Where(M).ToList() is { Count: > 0 } kept ? kept : null });
        var tunnel = Keep(d.WindTunnel, t => t.Panels.All(x => d.LoadPanels.ContainsKey(x.Panel)));
        if (!ReferenceEquals(tunnel, d.WindTunnel))
            tunnel = d.WindTunnel.Select(t => t with { Panels = t.Panels.Where(x => d.LoadPanels.ContainsKey(x.Panel)).ToList() }).ToImmutableList();

        var strips = Keep(d.StripFootings, s => s.Wall is not { } wall || d.Plates.ContainsKey(wall));
        bool Lost(StripFooting s) => s.Tie is { } t && (t.InnerStrip is { } i && strips.All(x => x.Id != i) || t.InnerNodes?.All(d.Nodes.ContainsKey) == false);
        if (strips.Any(Lost))
            strips = strips.Select(s => Lost(s) ? s with { Tie = s.Tie! with { InnerStrip = null, InnerNodes = null } } : s).ToImmutableList();

        var next = d with
        {
            Connections = Keep(d.Connections, ConnectionOk),
            Foundations = Keep(d.Foundations, f => f.Nodes.All(d.Nodes.ContainsKey)),
            PileGroups = d.PileGroups.All(g => g.Nodes.All(d.Supports.ContainsKey)) ? d.PileGroups
                : d.PileGroups.Select(g => g with { Nodes = g.Nodes.Where(d.Supports.ContainsKey).ToList() }).Where(g => g.Nodes.Count >= 2).ToImmutableList(),
            StripFootings = strips,
            Reinforcements = Keep(d.Reinforcements, r => M(r.Member)),
            SlabReinforcements = Keep(d.SlabReinforcements, r => d.Plates.ContainsKey(r.Plate)),
            TimberBuiltUps = Keep(d.TimberBuiltUps, t => M(t.Member)),
            TimberJoints = Keep(d.TimberJoints, j => d.Nodes.ContainsKey(j.Node) && j.Members.All(m => At(m, j.Node))),
            MemberGroups = Trim(d.MemberGroups, g => g.Members, (g, l) => g with { Members = l }, 1),
            DeflectionGroups = Trim(d.DeflectionGroups, g => g.Members, (g, l) => g with { Members = l }, 1),
            Pieces = Trim(d.Pieces, p => p.Members, (p, l) => p with { Members = l }, 2),
            LoadPanels = panels,
            WindTunnel = tunnel,
            Wind = d.Wind?.DominantOpening is { } o && !d.LoadPanels.ContainsKey(o.Panel) ? d.Wind with { DominantOpening = null } : d.Wind,
        };
        return next == d ? d : next;
    }

    /// <summary>
    /// A barra chega ao nó ou passa por ele (barra contínua pelo nó, como o pilar que apoia uma viga no meio).
    /// </summary>
    public static bool Passes(Member m, Node n)
    {
        if (m.Start.Id == n.Id || m.End.Id == n.Id)
            return true;
        var (ax, ay, az) = (m.End.X - m.Start.X, m.End.Y - m.Start.Y, m.End.Z - m.Start.Z);
        var (px, py, pz) = (n.X - m.Start.X, n.Y - m.Start.Y, n.Z - m.Start.Z);
        var l2 = ax * ax + ay * ay + az * az;
        var t = l2 > 0 ? (px * ax + py * ay + pz * az) / l2 : -1;
        var (dx, dy, dz) = (px - t * ax, py - t * ay, pz - t * az);
        return t is >= 0 and <= 1 && dx * dx + dy * dy + dz * dz <= 1e-12 * Math.Max(l2, 1);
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
