using System.Collections.Immutable;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Editing;

/// <summary>Um pavimento: nome, cota do piso e cota do piso de baixo (o pavimento vai de uma à outra, os pilares inclusos).</summary>
public sealed record Story(string Name, double Elevation, double Below);

public static partial class DrawEdits
{
    private const double StoryTolerance = 1e-3;

    /// <summary>
    /// Pavimentos do modelo, de baixo para cima: pelos níveis cadastrados, quando há; senão pelas cotas onde há laje, pano ou
    /// viga (barra horizontal), acima da base. A base (cota mais baixa dos nós) não é pavimento.
    /// </summary>
    public static IReadOnlyList<Story> Stories(ModelDocument d)
    {
        if (d.Nodes.Count == 0)
            return [];
        var z0 = d.Nodes.Values.Min(n => n.Z);
        List<(string Name, double Z)> levels = d.Levels.Count > 0
            ? [.. d.Levels.Where(l => l.Elevation > z0 + StoryTolerance).Select(l => (l.Name, l.Elevation))]
            : [.. d.Members.Values.Where(m => Math.Abs(N(d, m.Start).Z - N(d, m.End).Z) < StoryTolerance).Select(m => N(d, m.Start).Z)
                .Concat(d.Plates.Values.Where(p => Flat(p.Outline)).Select(p => p.Outline[0].Z))
                .Concat(d.LoadPanels.Values.Where(p => Flat(p.Outline)).Select(p => p.Outline[0].Z))
                .Where(z => z > z0 + StoryTolerance).Select(z => Math.Round(z, 3)).Distinct().Select(z => ("", z))];
        var sorted = levels.OrderBy(l => l.Z).ToList();
        return [.. sorted.Select((l, i) => new Story(l.Name.Length > 0 ? l.Name : $"{l.Z:0.###}", l.Z, i == 0 ? z0 : sorted[i - 1].Z))];

        static bool Flat(IReadOnlyList<Vector3> o) => o.All(v => Math.Abs(v.Z - o[0].Z) < StoryTolerance);
    }

    private static Node N(ModelDocument d, Node n) => d.Nodes.GetValueOrDefault(n.Id) ?? n;

    /// <summary>
    /// O que é do pavimento: barras com as duas pontas entre a cota de baixo (exclusive, a não ser pilar que nasce nela) e a
    /// do piso, lajes e panos planos na cota do piso, e os nós dessas barras. A viga do piso de baixo é do pavimento de baixo.
    /// </summary>
    public static SelectionSet StorySelection(ModelDocument d, Story s)
    {
        bool In(double z) => z > s.Below + StoryTolerance && z < s.Elevation + StoryTolerance;
        bool AtFloor(IReadOnlyList<Vector3> o) => o.All(v => Math.Abs(v.Z - s.Elevation) < StoryTolerance);
        var members = d.Members.Values.Where(m =>
        {
            var (a, b) = (N(d, m.Start).Z, N(d, m.End).Z);
            return (In(a) && In(b)) || (In(Math.Max(a, b)) && Math.Min(a, b) > s.Below - StoryTolerance);
        }).ToList();
        var nodes = members.SelectMany(m => new[] { m.Start.Id, m.End.Id }).Distinct();
        return SelectionSet.Of(nodes: nodes, members: members.Select(m => m.Id),
            plates: d.Plates.Values.Where(p => AtFloor(p.Outline)).Select(p => p.Id),
            panels: d.LoadPanels.Values.Where(p => AtFloor(p.Outline)).Select(p => p.Id),
            stairs: d.Stairs.Where(x => In(x.End.Z) && x.Start.Z > s.Below - StoryTolerance).Select(x => x.Id));
    }

    /// <summary>
    /// Copia um pavimento para outros (reaproveitar pavimento, 25/12): barras, lajes, panos, apoios, cargas, critérios,
    /// grupos, ligações e fundações, como a cópia comum. O pavimento de origem vai da cota de baixo à do piso e é esticado
    /// para a altura do destino (pilares com o pé-direito do destino). Com <paramref name="replace"/>, o que havia no
    /// destino sai antes: é assim que uma mudança no pavimento tipo se propaga para os iguais. Um passo do desfazer.
    /// </summary>
    public static EditCommand CopyStory(Story from, IReadOnlyList<Story> to, bool replace) =>
        new(replace ? "edit.propagateStory" : "edit.copyStory", d =>
        {
            var source = StorySelection(d, from);
            if (source.Members.IsEmpty && source.Plates.IsEmpty && source.Panels.IsEmpty)
                return d;
            var result = d;
            var copies = new List<int>();
            foreach (var target in to.Where(t => Math.Abs(t.Elevation - from.Elevation) > StoryTolerance))
            {
                if (replace)
                {
                    var old = StorySelection(result, target);
                    // Cargas nodais do piso (não as da cota de baixo, que são do pavimento de baixo) saem com ele.
                    var floor = old.Nodes.Where(id => Math.Abs(result.Nodes[id].Z - target.Elevation) < StoryTolerance);
                    result = LoadEdits.DeleteOn(SelectionSet.Of(nodes: floor)).Apply(result);
                    result = ModelEdits.DeleteSelection(SelectionSet.Of(members: old.Members, plates: old.Plates, panels: old.Panels, stairs: old.Stairs)).Apply(result);
                    // As cópias reaproveitam os números apagados: o que era das barras antigas (camada, grupo, armadura, ligação) sai antes.
                    result = ModelEdits.DropDangling(result with { LayerAssignments = LayerEdits.Prune(result) });
                }

                // A seleção de origem tem os números do documento original: as cópias anteriores não entram de novo.
                var height = from.Elevation - from.Below;
                var scale = height > StoryTolerance ? (target.Elevation - target.Below) / height : 1;
                var had = result.Supports;
                var footings = result.Foundations.Count;
                var plates = result.Plates;
                result = CopyCore(result, source, 1, (p, _) => new Vec3(p.X, p.Y, target.Below + (p.Z - from.Below) * scale));
                // O apoio do pé do pilar (base) não sobe com a cópia: o pilar de cima nasce no piso de baixo.
                result = result with { Supports = result.Supports.RemoveRange(result.Supports.Keys
                    .Where(id => !had.ContainsKey(id) && Math.Abs(result.Nodes[id].Z - target.Below) < StoryTolerance).ToList()),
                    // Nem a sapata: pilar de andar não tem fundação.
                    Foundations = result.Foundations.Take(footings).ToImmutableList() };
                copies.AddRange(result.Plates.Keys.Where(id => !plates.ContainsKey(id)));
                if (replace)
                    result = DropUnusedNodes(result, StorySelection(d, target).Nodes);
            }

            return NamingEdits.NameNewSlabs(result, copies);
        }, from.Name, to.Count);

    /// <summary>Tira os nós da lista que ficaram sem nada (barra, casca, sólido, apoio, vínculo) depois de substituir o pavimento.</summary>
    private static ModelDocument DropUnusedNodes(ModelDocument d, IEnumerable<int> candidates)
    {
        var used = new HashSet<int>(d.Members.Values.SelectMany(m => new[] { m.Start.Id, m.End.Id }));
        used.UnionWith(d.Shells.Values.SelectMany(x => x.Nodes.Select(n => n.Id)));
        used.UnionWith(d.Solids.Values.SelectMany(x => x.Nodes.Select(n => n.Id)));
        used.UnionWith(d.Supports.Keys);
        used.UnionWith(d.RigidBodies.SelectMany(x => x.Nodes).Concat(d.EqualConstraints.SelectMany(x => x.Nodes)).Concat(d.Diaphragms.SelectMany(x => x.Nodes)).Select(n => n.Id));
        var drop = candidates.Where(id => d.Nodes.ContainsKey(id) && !used.Contains(id)).ToList();
        return drop.Count == 0 ? d : ModelEdits.DeleteNodes(drop).Apply(d);
    }
}
