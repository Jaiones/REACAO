using System.Collections.Immutable;
using Reacao.Core.Model;
using Reacao.Editor.Catalog;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Interop.Revit;

namespace Reacao.Editor.Editing;

/// <summary>O que a atualização pelo Revit mudou.</summary>
/// <param name="NotInRevit">Barras do modelo que o pacote não traz: lançadas no Reação ou apagadas no Revit.</param>
public sealed record RevitUpdate(ModelDocument Document, int Added, int Changed, int Unchanged, IReadOnlyList<int> NotInRevit, IReadOnlyList<string> Warnings);

/// <summary>
/// Atualiza o documento aberto pelo pacote do Revit (ADR 0180, 10.1c). A barra casa pelo número: posição, seção, material e
/// giro vêm do Revit; cargas, critérios, ligações das pontas e tudo o mais ficam. Barra nova entra; nenhuma é apagada.
/// </summary>
public static class RevitEdits
{
    /// <summary>A atualização como edição, para o desfazer. Sem nada a mudar, não entra no histórico.</summary>
    public static EditCommand Command(RevitUpdate update) => new("edit.revitUpdate", _ => update.Document);

    public static RevitUpdate Update(ModelDocument d, RevitPackage package)
    {
        ArgumentNullException.ThrowIfNull(d);
        ArgumentNullException.ThrowIfNull(package);
        var original = d;
        var (created, profileNotes) = RevitProfiles.Missing(package, d.ProfileDefinitions);
        d = created.Count > 0 ? d with { ProfileDefinitions = d.ProfileDefinitions.AddRange(created) } : d;
        using var scope = ProfileScope.For(d);
        var (fresh, imported) = RevitExchange.Import(package, RevitProfiles.Compose);
        var warnings = profileNotes.Concat(imported).ToList();
        var model = ModelBridge.ToModel(d);
        var current = RevitExchange.Export(model).Package;
        var here = current.Bars.ToDictionary(b => b.Id);
        var read = fresh.Members.ToDictionary(m => m.Id);

        var updates = new List<Bar>();
        var added = new List<RevitBar>();
        var unchanged = 0;
        foreach (var b in package.Bars.Where(b => read.ContainsKey(b.Id)))
        {
            if (here.TryGetValue(b.Id, out var old))
            {
                var bar = BarOf(model, fresh, here.Keys, old, b);
                var section = !current.SectionOf(old).Matches(package.SectionOf(b));
                var material = !current.MaterialOf(old).Matches(package.MaterialOf(b));
                var turned = old.Up.X * b.Up.X + old.Up.Y * b.Up.Y + old.Up.Z * b.Up.Z <= 0.9999;
                var moved = Far(bar.OldStart, bar.Start) || Far(bar.OldEnd, bar.End);
                updates.Add(bar with { NewSection = section, NewMaterial = material, Turned = turned || moved, Moved = moved });
                if (!(section || material || turned || moved))
                    unchanged++;
            }
            else if (d.Members.ContainsKey(b.Id))
            {
                warnings.Add($"Barra {b.Id} do Revit: o número já é de um trecho de outra barra no Reação; não entrou. Envie de novo pelo Revit depois de receber o modelo do Reação.");
            }
            else
            {
                added.Add(b);
            }
        }

        // 1. Nós: cada ponta vai para o nó lido do Revit; onde as pontas de um nó se separam, a que saiu ganha outro nó.
        var nodeOf = new Dictionary<Node, int>(ReferenceEqualityComparer.Instance);
        d = DrawEdits.LoadsFollowMembers(d, MoveNodes(d, updates, nodeOf));

        // 2. Propriedades das barras que já existem.
        foreach (var u in updates.Where(u => u.NewSection || u.NewMaterial || u.Turned))
        {
            foreach (var id in u.Segments)
            {
                var source = read[u.Incoming.Id];
                var m = d.Members[id];
                m = m.With(d.Nodes[m.Start.Id], d.Nodes[m.End.Id], u.NewSection ? source.Section : null, u.NewMaterial ? source.Material : null,
                    sectionProfile: u.NewSection ? (null, null) : null);
                if (u.Turned || u.NewSection)
                    m = m.With(rollAngle: RevitExchange.RollFor(m, u.Incoming.Up));
                d = d with { Members = d.Members.SetItem(id, m) };
            }
        }

        // 3. Barras novas, inteiras; a divisão nos nós vem depois, junto com a das que já existiam.
        foreach (var b in added)
        {
            var (start, end, last) = EndsIn(fresh, b);
            (d, var a) = Ensure(d, nodeOf, start);
            (d, var z) = Ensure(d, nodeOf, end);
            if (a == z)
                continue;
            var m = read[b.Id].With(d.Nodes[a], d.Nodes[z], connectionAtEnd: last.ConnectionAtEnd);
            d = d with { Members = d.Members.Add(b.Id, m.With(rollAngle: RevitExchange.RollFor(m, b.Up))) };
        }

        if (added.Count > 0 || updates.Any(u => u.Moved))
            d = Split(d, package.Bars.Select(b => b.Id).ToHashSet());

        // 4. Referências e apoios que faltam. Os apoios do modelo ficam como estão.
        d = d with
        {
            Levels = [.. d.Levels.Select(l => fresh.Levels.FirstOrDefault(n => SameName(n.Name, l.Name)) is { } n ? l with { Elevation = n.Elevation } : l),
                .. fresh.Levels.Where(n => !d.Levels.Any(l => SameName(l.Name, n.Name)))],
            GridAxes = [.. d.GridAxes, .. fresh.GridAxes.Where(n => !d.GridAxes.Any(g => SameName(g.Name, n.Name)))],
        };
        foreach (var s in fresh.Supports)
        {
            if (FindNode(d, s.Node) is { } node && !d.Supports.ContainsKey(node))
                d = d with { Supports = d.Supports.Add(node, new Support(d.Nodes[node], s.Fixes)) };
        }

        d = DropLooseNodes(d, original);
        if (added.Count == 0 && unchanged == updates.Count && SameReferences(d, original))
            d = original;
        if (d.Plates.Count + d.LoadPanels.Count > 0 && updates.Any(u => u.Moved))
            warnings.Add("Lajes, paredes e panos de carga não acompanham as barras que mudaram de lugar: confira os contornos.");
        if (package.Connections.Count > 0)
        {
            var (joints, notes) = RevitJoints.Read(package, ModelBridge.ToModel(d));
            warnings.AddRange(notes);
            d = joints.Count > 0 ? d with { Connections = d.Connections.AddRange(joints) } : d;
        }

        if (d.Members.Count > 0 && d.Supports.Count > 0)
            warnings.RemoveAll(w => w == RevitExchange.NoSupports);
        var incoming = package.Bars.Select(b => b.Id).ToHashSet();
        return new RevitUpdate(d, added.Count, updates.Count - unchanged, unchanged, here.Keys.Where(id => !incoming.Contains(id)).Order().ToList(), warnings);
    }

    /// <summary>Barra que está nos dois lados. As pontas novas são nós do modelo lido do Revit, comuns às barras que se encontram.</summary>
    private sealed record Bar(RevitBar Incoming, IReadOnlyList<int> Segments, Node OldStart, Node OldEnd, Node Start, Node End)
    {
        public bool NewSection { get; init; }
        public bool NewMaterial { get; init; }
        public bool Turned { get; init; }
        public bool Moved { get; init; }
    }

    private static Bar BarOf(StructuralModel model, StructuralModel fresh, IEnumerable<int> bars, RevitBar old, RevitBar b)
    {
        // A peça só virou uma barra na exportação se os outros trechos não saíram sozinhos.
        var segments = model.PieceOf(old.Id) is { } piece && !piece.Members.Any(id => id != old.Id && bars.Contains(id)) ? piece.Members : [old.Id];
        var nodes = segments.Select(model.GetMember).SelectMany(m => new[] { m.Start, m.End }).ToList();
        Node At(RevitPoint p) => nodes.MinBy(n => p.DistanceTo(PointOf(n)))!;
        var (s, e, _) = EndsIn(fresh, b);
        var reversed = old.Start.DistanceTo(b.End) + old.End.DistanceTo(b.Start) < old.Start.DistanceTo(b.Start) + old.End.DistanceTo(b.End);
        return new Bar(b, segments, At(old.Start), At(old.End), reversed ? e : s, reversed ? s : e);
    }

    /// <summary>Pontas da barra física no modelo lido do Revit, e o trecho final.</summary>
    private static (Node Start, Node End, Member Last) EndsIn(StructuralModel fresh, RevitBar b)
    {
        var first = fresh.GetMember(b.Id);
        var last = fresh.PieceOf(b.Id)?.Members.Select(fresh.GetMember).MinBy(m => b.End.DistanceTo(PointOf(m.End))) ?? first;
        return (first.Start, last.End, last);
    }

    private static ModelDocument MoveNodes(ModelDocument d, List<Bar> bars, Dictionary<Node, int> nodeOf)
    {
        var wishes = bars.SelectMany(b => new[] { (Bar: b, Node: b.OldStart.Id, Target: b.Start), (Bar: b, Node: b.OldEnd.Id, Target: b.End) })
            .GroupBy(w => w.Node)
            .Select(g => (Node: g.Key, Targets: g.GroupBy(w => w.Target).OrderBy(t => Distance(d.Nodes[g.Key], t.Key)).ToList()))
            .OrderBy(g => Distance(d.Nodes[g.Node], g.Targets[0].Key)).ToList();
        var inside = bars.Where(b => b.Segments.Count > 1)
            .SelectMany(b => b.Segments.Select(id => d.Members[id]).SelectMany(m => new[] { m.Start.Id, m.End.Id }).Distinct()
                .Where(n => n != b.OldStart.Id && n != b.OldEnd.Id).Select(n => (Node: n, Bar: b))).ToLookup(x => x.Node, x => x.Bar);

        var leaving = new List<(Bar Bar, int Node, Node Target)>();
        foreach (var (node, targets) in wishes)
        {
            // O nó acompanha a ponta mais próxima, desde que não saia do eixo da barra contínua que passa por ele.
            var target = targets[0].Key;
            var stays = nodeOf.ContainsKey(target) || inside[node].Any(b => !OnAxis(b, target));
            if (!stays)
            {
                nodeOf[target] = node;
                if (Far(d.Nodes[node], target))
                    d = d with { Nodes = d.Nodes.SetItem(node, new Node(node, target.X, target.Y, target.Z)) };
            }

            leaving.AddRange(targets.Skip(stays ? 0 : 1).SelectMany(t => t).Select(w => (w.Bar, w.Node, w.Target)));
        }

        // Nós do meio da barra contínua que nenhuma ponta levou: ficam se ainda estão no eixo; senão, vão para ele.
        var taken = nodeOf.Values.ToHashSet();
        foreach (var g in inside.Where(g => !taken.Contains(g.Key)))
        {
            var (bar, n) = (g.First(), d.Nodes[g.Key]);
            if (bar.Moved && !OnAxis(bar, n))
                d = d with { Nodes = d.Nodes.SetItem(n.Id, Project(bar, n)) };
        }

        foreach (var (bar, node, target) in leaving)
        {
            (d, var to) = Ensure(d, nodeOf, target);
            var id = bar.Segments.First(s => d.Members[s].Start.Id == node || d.Members[s].End.Id == node);
            var m = d.Members[id];
            if (to != node && (m.Start.Id == node ? m.End.Id : m.Start.Id) != to)
                d = d with { Members = d.Members.SetItem(id, m.Start.Id == node ? m.With(start: d.Nodes[to]) : m.With(end: d.Nodes[to])) };
        }

        return d;
    }

    private static bool OnAxis(Bar b, Node n)
    {
        var p = Project(b, n);
        return Distance(p, n) <= RevitPlan.Tolerance;
    }

    /// <summary>O nó levado ao eixo novo da barra, sem passar das pontas (fica a pelo menos 1 % delas).</summary>
    private static Node Project(Bar b, Node n)
    {
        var (dx, dy, dz) = (b.End.X - b.Start.X, b.End.Y - b.Start.Y, b.End.Z - b.Start.Z);
        var t = ((n.X - b.Start.X) * dx + (n.Y - b.Start.Y) * dy + (n.Z - b.Start.Z) * dz) / (dx * dx + dy * dy + dz * dz);
        t = Math.Clamp(t, 0.01, 0.99);
        return new Node(n.Id, b.Start.X + t * dx, b.Start.Y + t * dy, b.Start.Z + t * dz);
    }

    private static ModelDocument Split(ModelDocument d, HashSet<int> fromRevit)
    {
        (d, var parts) = DrawEdits.SplitAtNodes(d, RevitExchange.Tolerance);
        foreach (var (id, list) in parts)
        {
            var name = $"Revit {id}";
            if (fromRevit.Contains(id) && !d.Pieces.Any(p => p.Members.Contains(id) || SameName(p.Name, name)))
                d = d with { Pieces = d.Pieces.Add(new MemberPiece(name, list.Select(m => m.Id).ToList())) };
        }

        return d;
    }

    private static (ModelDocument Doc, int Node) Ensure(ModelDocument d, Dictionary<Node, int> nodeOf, Node target)
    {
        if (nodeOf.TryGetValue(target, out var known))
            return (d, known);
        if (FindNode(d, target) is { } found)
            return (d, nodeOf[target] = found);
        var id = nodeOf[target] = d.NextNodeId;
        return (d with { Nodes = d.Nodes.Add(id, new Node(id, target.X, target.Y, target.Z)) }, id);
    }

    private static int? FindNode(ModelDocument d, Node target) =>
        d.Nodes.Values.Where(n => !Far(n, target)).MinBy(n => Distance(n, target))?.Id;

    /// <summary>Tira os nós que ficaram soltos por causa da atualização; os que já estavam soltos ficam.</summary>
    private static ModelDocument DropLooseNodes(ModelDocument d, ModelDocument before)
    {
        static HashSet<int> Used(ModelDocument x) =>
        [
            .. x.Members.Values.SelectMany(m => new[] { m.Start.Id, m.End.Id }), .. x.Supports.Keys, .. x.Shells.Values.SelectMany(s => s.Nodes.Select(n => n.Id)),
            .. x.Solids.Values.SelectMany(s => s.Nodes.Select(n => n.Id)), .. x.LoadCases.SelectMany(c => c.Loads).Select(ModelEdits.NodeOf).OfType<int>(),
            .. x.Diaphragms.SelectMany(c => c.Nodes.Select(n => n.Id)), .. x.RigidBodies.SelectMany(c => c.Nodes.Select(n => n.Id)),
            .. x.EqualConstraints.SelectMany(c => c.Nodes.Select(n => n.Id)), .. x.Foundations.SelectMany(f => f.Nodes), .. x.Connections.Select(c => c.Node),
        ];
        var used = Used(d);
        return d with { Nodes = d.Nodes.RemoveRange(Used(before).Where(n => !used.Contains(n) && d.Nodes.ContainsKey(n))) };
    }

    /// <summary>Níveis, eixos e apoios iguais aos de antes: sem barra mudada, não há o que desfazer.</summary>
    private static bool SameReferences(ModelDocument a, ModelDocument b) =>
        a.Levels.SequenceEqual(b.Levels) && a.GridAxes.Count == b.GridAxes.Count && a.Supports.Count == b.Supports.Count;

    private static bool Far(Node a, Node b) => Distance(a, b) > RevitPlan.Tolerance;

    private static double Distance(Node a, Node b) => PointOf(a).DistanceTo(PointOf(b));

    private static RevitPoint PointOf(Node n) => new(n.X, n.Y, n.Z);

    private static bool SameName(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
