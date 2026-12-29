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

    /// <summary>Cascas (elementos de casca do modelo, 5.4a).</summary>
    Shells = 32,

    /// <summary>Cargas do caso mostrado (5.4a), pela própria carga do documento.</summary>
    Loads = 64,

    /// <summary>Sólidos (hexaedros e tetraedros do modelo), pelo número.</summary>
    Solids = 128,

    /// <summary>Lances de escada, pelo número.</summary>
    Stairs = 256,
    All = Nodes | Members | Panels | Plates | Supports | Shells | Loads | Solids | Stairs,
}

/// <summary>
/// Conjunto selecionado, imutável. É estado de tela: não entra no <c>.reacao</c> nem no histórico.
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

    /// <summary>Cascas selecionadas, pelo número (5.4a).</summary>
    public ImmutableSortedSet<int> Shells { get; init; } = ImmutableSortedSet<int>.Empty;

    /// <summary>Sólidos selecionados, pelo número.</summary>
    public ImmutableSortedSet<int> Solids { get; init; } = ImmutableSortedSet<int>.Empty;

    /// <summary>Lances de escada selecionados, pelo número.</summary>
    public ImmutableSortedSet<int> Stairs { get; init; } = ImmutableSortedSet<int>.Empty;

    /// <summary>
    /// Cargas selecionadas, pela própria carga do documento (comparada por referência: duas cargas iguais no mesmo nó
    /// são duas). As cargas não têm número; a referência continua valendo enquanto a carga não muda.
    /// </summary>
    public ImmutableHashSet<object> Loads { get; init; } = LoadSet([]);

    public static ImmutableHashSet<object> LoadSet(IEnumerable<object> loads) => ImmutableHashSet.CreateRange(ReferenceEqualityComparer.Instance, loads);

    public bool IsEmpty => Nodes.IsEmpty && Members.IsEmpty && Panels.IsEmpty && Plates.IsEmpty && Supports.IsEmpty && Shells.IsEmpty && Loads.IsEmpty && Solids.IsEmpty && Stairs.IsEmpty;

    public int Count => Nodes.Count + Members.Count + Panels.Count + Plates.Count + Supports.Count + Shells.Count + Loads.Count + Solids.Count + Stairs.Count;

    public static SelectionSet Of(IEnumerable<int>? nodes = null, IEnumerable<int>? members = null, IEnumerable<int>? panels = null,
        IEnumerable<int>? plates = null, IEnumerable<int>? supports = null, IEnumerable<int>? shells = null, IEnumerable<int>? solids = null,
        IEnumerable<int>? stairs = null) => new()
    {
        Stairs = (stairs ?? []).ToImmutableSortedSet(),
        Solids = (solids ?? []).ToImmutableSortedSet(),
        Shells = (shells ?? []).ToImmutableSortedSet(),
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
        ElementKinds.Shells => Shells.Contains(id),
        ElementKinds.Solids => Solids.Contains(id),
        ElementKinds.Stairs => Stairs.Contains(id),
        _ => false,
    };

    public SelectionSet Union(SelectionSet other) =>
        new()
        {
            Nodes = Nodes.Union(other.Nodes), Members = Members.Union(other.Members), Panels = Panels.Union(other.Panels),
            Plates = Plates.Union(other.Plates), Supports = Supports.Union(other.Supports), Shells = Shells.Union(other.Shells),
            Loads = Loads.Union(other.Loads), Solids = Solids.Union(other.Solids), Stairs = Stairs.Union(other.Stairs),
        };

    public SelectionSet Except(SelectionSet other) =>
        new()
        {
            Nodes = Nodes.Except(other.Nodes), Members = Members.Except(other.Members), Panels = Panels.Except(other.Panels),
            Plates = Plates.Except(other.Plates), Supports = Supports.Except(other.Supports), Shells = Shells.Except(other.Shells),
            Loads = Loads.Except(other.Loads), Solids = Solids.Except(other.Solids), Stairs = Stairs.Except(other.Stairs),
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
        Shells = kinds.HasFlag(ElementKinds.Shells) ? Shells : ImmutableSortedSet<int>.Empty,
        Loads = kinds.HasFlag(ElementKinds.Loads) ? Loads : Loads.Clear(),
        Solids = kinds.HasFlag(ElementKinds.Solids) ? Solids : ImmutableSortedSet<int>.Empty,
        Stairs = kinds.HasFlag(ElementKinds.Stairs) ? Stairs : ImmutableSortedSet<int>.Empty,
    };

    /// <summary>Tira o que não existe mais no documento (depois de apagar, desfazer ou abrir outro projeto).</summary>
    public SelectionSet Prune(ModelDocument document)
    {
        var nodes = Nodes.Where(document.Nodes.ContainsKey).ToImmutableSortedSet();
        var members = Members.Where(document.Members.ContainsKey).ToImmutableSortedSet();
        var panels = Panels.Where(document.LoadPanels.ContainsKey).ToImmutableSortedSet();
        var plates = Plates.Where(document.Plates.ContainsKey).ToImmutableSortedSet();
        var supports = Supports.Where(document.Supports.ContainsKey).ToImmutableSortedSet();
        var shells = Shells.Where(document.Shells.ContainsKey).ToImmutableSortedSet();
        var solids = Solids.Where(document.Solids.ContainsKey).ToImmutableSortedSet();
        var stairs = Stairs.IsEmpty ? Stairs : Stairs.Intersect(document.Stairs.Select(s => s.Id));
        var loads = Loads.IsEmpty ? Loads : Loads.Intersect(document.LoadCases.SelectMany(c => c.Loads));
        return nodes.Count == Nodes.Count && members.Count == Members.Count && panels.Count == Panels.Count && plates.Count == Plates.Count
            && supports.Count == Supports.Count && shells.Count == Shells.Count && loads.Count == Loads.Count
            && solids.Count == Solids.Count && stairs.Count == Stairs.Count
            ? this
            : new SelectionSet { Nodes = nodes, Members = members, Panels = panels, Plates = plates, Supports = supports, Shells = shells, Loads = loads, Solids = solids, Stairs = stairs };
    }

    /// <summary>Tudo do documento, respeitando o filtro. Apoios e cargas ficam de fora: vão junto com os nós e as barras.</summary>
    public static SelectionSet All(ModelDocument document, ElementKinds kinds = ElementKinds.All) =>
        Of(document.Nodes.Keys, document.Members.Keys, document.LoadPanels.Keys, document.Plates.Keys, shells: document.Shells.Keys, solids: document.Solids.Keys, stairs: document.Stairs.Select(s => s.Id)).Filter(kinds);

    /// <summary>O que não está selecionado, respeitando o filtro.</summary>
    public SelectionSet Invert(ModelDocument document, ElementKinds kinds = ElementKinds.All) => All(document, kinds).Except(this);

    /// <summary>Barras com as mesmas seções das barras selecionadas.</summary>
    public SelectionSet SameSection(ModelDocument document)
    {
        var names = Members.Where(document.Members.ContainsKey).Select(id => document.Members[id].Section.Name).ToHashSet(StringComparer.Ordinal);
        return Of(members: document.Members.Values.Where(m => names.Contains(m.Section.Name)).Select(m => m.Id));
    }

    public override string ToString() => $"{Nodes.Count} nó(s), {Members.Count} barra(s), {Panels.Count} pano(s), {Plates.Count} laje(s), {Supports.Count} apoio(s), {Shells.Count} casca(s), {Loads.Count} carga(s), {Solids.Count} sólido(s), {Stairs.Count} escada(s)";
}
