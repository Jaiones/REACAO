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
    All = Nodes | Members,
}

/// <summary>
/// Conjunto selecionado, imutável. É estado de tela: não entra no <c>.reacao</c> nem no histórico. As cascas, sólidos,
/// apoios e cargas entram quando as ferramentas deles chegarem (roteiro v0.2, itens 5 e 6).
/// </summary>
public sealed record SelectionSet
{
    public static SelectionSet Empty { get; } = new();

    public ImmutableSortedSet<int> Nodes { get; init; } = ImmutableSortedSet<int>.Empty;

    public ImmutableSortedSet<int> Members { get; init; } = ImmutableSortedSet<int>.Empty;

    public bool IsEmpty => Nodes.IsEmpty && Members.IsEmpty;

    public int Count => Nodes.Count + Members.Count;

    public static SelectionSet Of(IEnumerable<int>? nodes = null, IEnumerable<int>? members = null) => new()
    {
        Nodes = (nodes ?? []).ToImmutableSortedSet(),
        Members = (members ?? []).ToImmutableSortedSet(),
    };

    public bool Contains(ElementKinds kind, int id) => kind switch
    {
        ElementKinds.Nodes => Nodes.Contains(id),
        ElementKinds.Members => Members.Contains(id),
        _ => false,
    };

    public SelectionSet Union(SelectionSet other) => new() { Nodes = Nodes.Union(other.Nodes), Members = Members.Union(other.Members) };

    public SelectionSet Except(SelectionSet other) => new() { Nodes = Nodes.Except(other.Nodes), Members = Members.Except(other.Members) };

    /// <summary>Tira os que estão em <paramref name="other"/> e põe os que não estão (Ctrl + clique).</summary>
    public SelectionSet Toggle(SelectionSet other) => Except(other).Union(other.Except(this));

    /// <summary>Só os tipos permitidos pelo filtro.</summary>
    public SelectionSet Filter(ElementKinds kinds) => new()
    {
        Nodes = kinds.HasFlag(ElementKinds.Nodes) ? Nodes : ImmutableSortedSet<int>.Empty,
        Members = kinds.HasFlag(ElementKinds.Members) ? Members : ImmutableSortedSet<int>.Empty,
    };

    /// <summary>Tira o que não existe mais no documento (depois de apagar, desfazer ou abrir outro projeto).</summary>
    public SelectionSet Prune(ModelDocument document)
    {
        var nodes = Nodes.Where(document.Nodes.ContainsKey).ToImmutableSortedSet();
        var members = Members.Where(document.Members.ContainsKey).ToImmutableSortedSet();
        return nodes.Count == Nodes.Count && members.Count == Members.Count ? this : new SelectionSet { Nodes = nodes, Members = members };
    }

    /// <summary>Tudo do documento, respeitando o filtro.</summary>
    public static SelectionSet All(ModelDocument document, ElementKinds kinds = ElementKinds.All) =>
        Of(document.Nodes.Keys, document.Members.Keys).Filter(kinds);

    /// <summary>O que não está selecionado, respeitando o filtro.</summary>
    public SelectionSet Invert(ModelDocument document, ElementKinds kinds = ElementKinds.All) => All(document, kinds).Except(this);

    /// <summary>Barras com as mesmas seções das barras selecionadas.</summary>
    public SelectionSet SameSection(ModelDocument document)
    {
        var names = Members.Where(document.Members.ContainsKey).Select(id => document.Members[id].Section.Name).ToHashSet(StringComparer.Ordinal);
        return Of(members: document.Members.Values.Where(m => names.Contains(m.Section.Name)).Select(m => m.Id));
    }

    public override string ToString() => $"{Nodes.Count} nó(s), {Members.Count} barra(s)";
}
