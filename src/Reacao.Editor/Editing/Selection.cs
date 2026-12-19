using System.Collections.Immutable;
using Reacao.Editor.Document;

namespace Reacao.Editor.Editing;

/// <summary>Tipos de elemento que a seleção aceita (filtro de seleção).</summary>
[Flags]
public enum ElementKinds
{
    None = 0,
    Nodes = 1,
    Members = 2,

    /// <summary>Panos de carga (formato 7, ADR 0031).</summary>
    Panels = 4,

    /// <summary>Lajes (placas do formato 7, desenhadas como um objeto só).</summary>
    Plates = 8,

    /// <summary>Apoios, pelo número do nó (5.4a).</summary>
    Supports = 16,
    All = Nodes | Members | Panels | Plates | Supports,
}

/// <summary>
/// Conjunto selecionado, imutável. É estado de tela: não entra no <c>.reacao</c> nem no histórico. Cascas, sólidos e
/// cargas ainda não são selecionáveis.
/// </summary>
public sealed record SelectionSet
{
    public static SelectionSet Empty { get; } = new();

    public ImmutableSortedSet<int> Nodes { get; init; } = ImmutableSortedSet<int>.Empty;

    public ImmutableSortedSet<int> Members { get; init; } = ImmutableSortedSet<int>.Empty;

    /// <summary>Panos de carga selecionados, pelo número.</summary>
    public ImmutableSortedSet<int> Panels { get; init; } = ImmutableSortedSet<int>.Empty;

    /// <summary>Lajes (placas) selecionadas, pelo número.</summary>
    public ImmutableSortedSet<int> Plates { get; init; } = ImmutableSortedSet<int>.Empty;

    /// <summary>Apoios selecionados, pelo número do nó (5.4a). O nó em si não fica selecionado.</summary>
    public ImmutableSortedSet<int> Supports { get; init; } = ImmutableSortedSet<int>.Empty;

    public bool IsEmpty => Nodes.IsEmpty && Members.IsEmpty && Panels.IsEmpty && Plates.IsEmpty && Supports.IsEmpty;

    public int Count => Nodes.Count + Members.Count + Panels.Count + Plates.Count + Supports.Count;

    public static SelectionSet Of(IEnumerable<int>? nodes = null, IEnumerable<int>? members = null, IEnumerable<int>? panels = null,
        IEnumerable<int>? plates = null, IEnumerable<int>? supports = null) => new()
    {
        Nodes = (nodes ?? []).ToImmutableSortedSet(),
        Members = (members ?? []).ToImmutableSortedSet(),
        Panels = (panels ?? []).ToImmutableSortedSet(),
        Plates = (plates ?? []).ToImmutableSortedSet(),
        Supports = (supports ?? []).ToImmutableSortedSet(),
    };

    public bool Contains(ElementKinds kind, int id) => kind switch
    {
        ElementKinds.Nodes => Nodes.Contains(id),
        ElementKinds.Members => Members.Contains(id),
        ElementKinds.Panels => Panels.Contains(id),
        ElementKinds.Plates => Plates.Contains(id),
        ElementKinds.Supports => Supports.Contains(id),
        _ => false,
    };

    public SelectionSet Union(SelectionSet other) =>
        new()
        {
            Nodes = Nodes.Union(other.Nodes), Members = Members.Union(other.Members), Panels = Panels.Union(other.Panels),
            Plates = Plates.Union(other.Plates), Supports = Supports.Union(other.Supports),
        };

    public SelectionSet Except(SelectionSet other) =>
        new()
        {
            Nodes = Nodes.Except(other.Nodes), Members = Members.Except(other.Members), Panels = Panels.Except(other.Panels),
            Plates = Plates.Except(other.Plates), Supports = Supports.Except(other.Supports),
        };

    /// <summary>Tira os que estão em <paramref name="other"/> e põe os que não estão (Ctrl + clique).</summary>
    public SelectionSet Toggle(SelectionSet other) => Except(other).Union(other.Except(this));

    /// <summary>Só os tipos permitidos pelo filtro.</summary>
    public SelectionSet Filter(ElementKinds kinds) => new()
    {
        Nodes = kinds.HasFlag(ElementKinds.Nodes) ? Nodes : ImmutableSortedSet<int>.Empty,
        Members = kinds.HasFlag(ElementKinds.Members) ? Members : ImmutableSortedSet<int>.Empty,
        Panels = kinds.HasFlag(ElementKinds.Panels) ? Panels : ImmutableSortedSet<int>.Empty,
        Plates = kinds.HasFlag(ElementKinds.Plates) ? Plates : ImmutableSortedSet<int>.Empty,
        Supports = kinds.HasFlag(ElementKinds.Supports) ? Supports : ImmutableSortedSet<int>.Empty,
    };

    /// <summary>Tira o que não existe mais no documento (depois de apagar, desfazer ou abrir outro projeto).</summary>
    public SelectionSet Prune(ModelDocument document)
    {
        var nodes = Nodes.Where(document.Nodes.ContainsKey).ToImmutableSortedSet();
        var members = Members.Where(document.Members.ContainsKey).ToImmutableSortedSet();
        var panels = Panels.Where(document.LoadPanels.ContainsKey).ToImmutableSortedSet();
        var plates = Plates.Where(document.Plates.ContainsKey).ToImmutableSortedSet();
        var supports = Supports.Where(document.Supports.ContainsKey).ToImmutableSortedSet();
        return nodes.Count == Nodes.Count && members.Count == Members.Count && panels.Count == Panels.Count && plates.Count == Plates.Count
            && supports.Count == Supports.Count
            ? this
            : new SelectionSet { Nodes = nodes, Members = members, Panels = panels, Plates = plates, Supports = supports };
    }

    /// <summary>Tudo do documento, respeitando o filtro. Os apoios ficam de fora: vão junto com os nós.</summary>
    public static SelectionSet All(ModelDocument document, ElementKinds kinds = ElementKinds.All) =>
        Of(document.Nodes.Keys, document.Members.Keys, document.LoadPanels.Keys, document.Plates.Keys).Filter(kinds);

    /// <summary>O que não está selecionado, respeitando o filtro.</summary>
    public SelectionSet Invert(ModelDocument document, ElementKinds kinds = ElementKinds.All) => All(document, kinds).Except(this);

    /// <summary>Barras com as mesmas seções das barras selecionadas.</summary>
    public SelectionSet SameSection(ModelDocument document)
    {
        var names = Members.Where(document.Members.ContainsKey).Select(id => document.Members[id].Section.Name).ToHashSet(StringComparer.Ordinal);
        return Of(members: document.Members.Values.Where(m => names.Contains(m.Section.Name)).Select(m => m.Id));
    }

    public override string ToString() => $"{Nodes.Count} nó(s), {Members.Count} barra(s), {Panels.Count} pano(s), {Plates.Count} laje(s), {Supports.Count} apoio(s)";
}
