using System.Collections.Immutable;
using Reacao.Core.Model;
using Reacao.Editor.Document;

namespace Reacao.Editor.Editing;

/// <summary>
/// Grupos de barras do usuário (pedido do João, 20/12, como o "agrupar" dos programas de pórtico): criar, desfazer e
/// manter as barras de cada grupo com as mesmas propriedades. A geometria (nós) de cada barra é dela.
/// </summary>
public static class MemberGroupEdits
{
    /// <summary>Cria (ou troca) o grupo com as barras dadas; elas saem de outros grupos e ficam com as propriedades da primeira.</summary>
    public static EditCommand Create(string name, IReadOnlyList<int> members) => new("edit.memberGroup.create", d =>
    {
        var ids = members.Where(d.Members.ContainsKey).Distinct().ToList();
        if (ids.Count < 2 || string.IsNullOrWhiteSpace(name))
            return d;
        var groups = d.MemberGroups
            .Where(g => g.Name != name)
            .Select(g => g.Members.Any(ids.Contains) ? g with { Members = g.Members.Except(ids).ToList() } : g)
            .Where(g => g.Members.Count >= 2 || d.MemberGroups.Contains(g))
            .Append(new MemberGroup(name.Trim(), ids))
            .ToImmutableList();
        var source = d.Members[ids[0]];
        var all = d.Members.SetItems(ids.Skip(1).Select(id => KeyValuePair.Create(id, d.Members[id].ShareFrom(source))));
        return d with { MemberGroups = groups, Members = all };
    }, name);

    /// <summary>Desfaz o grupo; as barras ficam como estão.</summary>
    public static EditCommand Remove(string name) => new("edit.memberGroup.remove",
        d => d.MemberGroups.FindIndex(g => g.Name == name) is var i and >= 0 ? d with { MemberGroups = d.MemberGroups.RemoveAt(i) } : d, name);

    /// <summary>Grupo da barra, ou nulo.</summary>
    public static MemberGroup? GroupOf(ModelDocument d, int member) => d.MemberGroups.FirstOrDefault(g => g.Members.Contains(member));

    /// <summary>
    /// Depois de uma edição: a barra do grupo que mudou de propriedade passa a mudança para as outras do grupo. Grupo
    /// sem mudança fica como está, também o de uma barra só (a viga de um vão com nome); barras apagadas saem do grupo, e
    /// grupo que ficou com menos de duas por isso some.
    /// </summary>
    public static ModelDocument Sync(ModelDocument before, ModelDocument after)
    {
        if (after.MemberGroups.IsEmpty)
            return after;
        var single = before.MemberGroups.Where(g => g.Members.Count == 1).Select(g => g.Name).ToHashSet();
        var groups = after.MemberGroups.Select(g => g with { Members = g.Members.Where(after.Members.ContainsKey).ToList() })
            .Where(g => g.Members.Count >= 2 || (g.Members.Count == 1 && single.Contains(g.Name))).ToImmutableList();
        var members = after.Members;
        foreach (var g in groups)
        {
            var changed = g.Members.FirstOrDefault(id => before.Members.TryGetValue(id, out var old) && !Same(old, after.Members[id]));
            if (changed == 0)
                continue;
            var source = after.Members[changed];
            members = members.SetItems(g.Members.Where(id => id != changed && !Same(members[id], source))
                .Select(id => KeyValuePair.Create(id, members[id].ShareFrom(source))));
        }

        var sameGroups = groups.Count == after.MemberGroups.Count && groups.Zip(after.MemberGroups).All(p => p.First.Members.Count == p.Second.Members.Count);
        return ReferenceEquals(members, after.Members) && sameGroups ? after
            : after with { Members = members, MemberGroups = sameGroups ? after.MemberGroups : groups };
    }

    // Mesmas propriedades de grupo (tudo menos número, nós e excentricidades).
    private static bool Same(Member a, Member b) =>
        Equals(a.Section, b.Section) && Equals(a.Material, b.Material) && a.Behavior == b.Behavior && a.RollAngle.Equals(b.RollAngle)
        && Equals(a.ConnectionAtStart, b.ConnectionAtStart) && Equals(a.ConnectionAtEnd, b.ConnectionAtEnd)
        && Equals(a.WarpingRestraint, b.WarpingRestraint) && Equals(a.SectionAtEnd, b.SectionAtEnd)
        && ReferenceEquals(a.SectionStations, b.SectionStations) && a.InertiaVariation == b.InertiaVariation
        && Equals(a.AxialLimit, b.AxialLimit) && Equals(a.Modifiers, b.Modifiers) && Equals(a.Foundation, b.Foundation)
        && Equals(a.Design, b.Design) && Equals(a.Criterion, b.Criterion) && Equals(a.Placement, b.Placement);
}
