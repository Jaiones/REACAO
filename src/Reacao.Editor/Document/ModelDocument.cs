using System.Collections.Immutable;
using Reacao.Core.Model;

namespace Reacao.Editor.Document;

/// <summary>
/// Caso de carga dentro do documento. A <see cref="Key"/> é interna ao documento e estável entre edições
/// (os nomes podem repetir); as combinações apontam para ela.
/// As cargas são os registros do núcleo (<see cref="NodalLoad"/>, <see cref="MemberUniformLoad"/>...);
/// as referências a nós, barras, cascas e sólidos valem pelo número (ver <see cref="ModelDocument"/>).
/// </summary>
public sealed record LoadCaseEntry(int Key, string Name, bool IncludeSelfWeight, double SelfWeightFactor, ImmutableList<object> Loads);

/// <summary>Termo de combinação: caso (pela chave) e fator.</summary>
public readonly record struct CombinationTerm(int CaseKey, double Factor);

/// <summary>Combinação de casos.</summary>
public sealed record CombinationEntry(string Name, ImmutableArray<CombinationTerm> Terms);

/// <summary>
/// Documento editável do modelo (ADR 0020, decisão 5): imutável, com coleções persistentes, de modo que cada
/// edição gera um documento novo que compartilha quase tudo com o anterior. Desfazer é voltar ao anterior.
/// <para>
/// As entidades são os objetos imutáveis do núcleo, guardados pelo número. Regra do documento: uma referência
/// de uma entidade a outra (o nó inicial de uma barra, a barra de uma carga) vale só pelo número; o objeto
/// referenciado pode ser de uma versão anterior. A <see cref="ModelBridge"/> religa tudo pelo número ao montar
/// o <see cref="StructuralModel"/>.
/// </para>
/// </summary>
public sealed record ModelDocument
{
    public ModelSpace Space { get; init; } = ModelSpace.Space;

    public ImmutableSortedDictionary<int, Node> Nodes { get; init; } = ImmutableSortedDictionary<int, Node>.Empty;

    public ImmutableSortedDictionary<int, Member> Members { get; init; } = ImmutableSortedDictionary<int, Member>.Empty;

    /// <summary>Apoios, pelo número do nó.</summary>
    public ImmutableSortedDictionary<int, Support> Supports { get; init; } = ImmutableSortedDictionary<int, Support>.Empty;

    public ImmutableSortedDictionary<int, ShellElement> Shells { get; init; } = ImmutableSortedDictionary<int, ShellElement>.Empty;

    public ImmutableSortedDictionary<int, SolidElement> Solids { get; init; } = ImmutableSortedDictionary<int, SolidElement>.Empty;

    public ImmutableList<RigidDiaphragm> Diaphragms { get; init; } = ImmutableList<RigidDiaphragm>.Empty;

    public ImmutableList<RigidBodyConstraint> RigidBodies { get; init; } = ImmutableList<RigidBodyConstraint>.Empty;

    public ImmutableList<EqualConstraint> EqualConstraints { get; init; } = ImmutableList<EqualConstraint>.Empty;

    public ImmutableList<LoadCaseEntry> LoadCases { get; init; } = ImmutableList<LoadCaseEntry>.Empty;

    public ImmutableList<CombinationEntry> Combinations { get; init; } = ImmutableList<CombinationEntry>.Empty;

    /// <summary>Próxima chave livre para um caso de carga.</summary>
    public int NextLoadCaseKey { get; init; } = 1;

    /// <summary>Documento vazio.</summary>
    public static ModelDocument Empty(ModelSpace space = ModelSpace.Space) => new() { Space = space };

    /// <summary>Próximo número livre de nó.</summary>
    public int NextNodeId => Nodes.Count == 0 ? 1 : Nodes.Keys.Max() + 1;

    /// <summary>Próximo número livre de barra.</summary>
    public int NextMemberId => Members.Count == 0 ? 1 : Members.Keys.Max() + 1;

    /// <summary>Seções usadas pelas barras (distintas).</summary>
    public IReadOnlyList<Section> SectionsInUse =>
        Members.Values.SelectMany(m => m.SectionAtEnd is null ? new[] { m.Section } : new[] { m.Section, m.SectionAtEnd }).Distinct().ToList();

    /// <summary>Materiais usados por barras, cascas e sólidos (distintos).</summary>
    public IReadOnlyList<Material> MaterialsInUse =>
        Members.Values.Select(m => m.Material)
            .Concat(Shells.Values.Select(s => s.Material))
            .Concat(Solids.Values.Select(s => s.Material))
            .Distinct().ToList();
}
