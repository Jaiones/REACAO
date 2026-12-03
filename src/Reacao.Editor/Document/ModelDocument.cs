using System.Collections.Immutable;
using Reacao.Core.Model;

namespace Reacao.Editor.Document;

/// <summary>
/// Caso de carga dentro do documento. A <see cref="Key"/> é interna ao documento e estável entre edições
/// (os nomes podem repetir); as combinações apontam para ela.
/// As cargas são os registros do núcleo (<see cref="NodalLoad"/>, <see cref="MemberUniformLoad"/>...);
/// as referências a nós, barras, cascas e sólidos valem pelo número (ver <see cref="ModelDocument"/>).
/// </summary>
public sealed record LoadCaseEntry(int Key, string Name, bool IncludeSelfWeight, double SelfWeightFactor, ImmutableList<object> Loads)
{
    /// <summary>Natureza da ação (frente de normas, ADR 0015).</summary>
    public LoadNature Nature { get; init; }

    /// <summary>Situação em que a ação variável ocorre.</summary>
    public LoadOccurrence Occurrence { get; init; }

    /// <summary>Classe da ação para o γ, pela chave da norma; nulo = a norma escolhe.</summary>
    public string? GammaClass { get; init; }

    /// <summary>Classe da ação para os ψ, pela chave da norma; nulo = a norma escolhe.</summary>
    public string? PsiClass { get; init; }

    /// <summary>Preenchido quando o caso é uma imperfeição global gerada a partir de outro caso (pela chave).</summary>
    public ImperfectionEntry? Imperfection { get; init; }
}

/// <summary>Vínculo de imperfeição global: caso de origem (pela chave), direção e ângulo.</summary>
public sealed record ImperfectionEntry(int SourceKey, LoadDirection Direction, double Angle);

/// <summary>Grupo de cargas: casos (pela chave) que formam uma única ação nas combinações.</summary>
public sealed record LoadGroupEntry(string Name, LoadGroupRelation Relation, ImmutableArray<int> CaseKeys);

/// <summary>Termo de combinação: caso (pela chave) e fator.</summary>
public readonly record struct CombinationTerm(int CaseKey, double Factor);

/// <summary>Combinação de casos.</summary>
public sealed record CombinationEntry(string Name, ImmutableArray<CombinationTerm> Terms)
{
    /// <summary>Tipo da combinação (do usuário ou gerada pela norma).</summary>
    public CombinationKind Kind { get; init; } = CombinationKind.User;

    /// <summary>Descrição, quando gerada pela norma.</summary>
    public string? Description { get; init; }
}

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
/// <summary>
/// Dados gerais do projeto (obra, cliente, responsável técnico...). Não entram no cálculo. Enquanto o formato do
/// núcleo não tem lugar para eles, vão num bloco "projeto" do .reacao gravado pela sessão (ADR 0021, provisório).
/// </summary>
public sealed record ProjectInfo
{
    public string Work { get; init; } = "";

    public string Client { get; init; } = "";

    public string Location { get; init; } = "";

    public string Engineer { get; init; } = "";

    /// <summary>Registro profissional (CREA, CAU...).</summary>
    public string Registration { get; init; } = "";

    public string Revision { get; init; } = "";

    public string Date { get; init; } = "";

    public string Description { get; init; } = "";

    public bool IsEmpty => this == new ProjectInfo();
}

public sealed record ModelDocument
{
    /// <summary>Dados gerais do projeto (só para o memorial e o cabeçalho).</summary>
    public ProjectInfo Project { get; init; } = new();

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

    /// <summary>Grupos de cargas.</summary>
    public ImmutableList<LoadGroupEntry> LoadGroups { get; init; } = ImmutableList<LoadGroupEntry>.Empty;

    /// <summary>
    /// Critérios de projeto. O <see cref="ProjectCriteria"/> do núcleo é mutável: o documento guarda uma cópia só
    /// dele (<see cref="CoreCopy.Clone(ProjectCriteria)"/>) e nunca a altera; editar é trocar por outra cópia.
    /// </summary>
    public ProjectCriteria? Criteria { get; init; }

    /// <summary>Eixos estruturais (só referência de desenho; o solver os ignora).</summary>
    public ImmutableList<GridAxis> GridAxes { get; init; } = ImmutableList<GridAxis>.Empty;

    /// <summary>Níveis com nome (só referência de desenho; o solver os ignora).</summary>
    public ImmutableList<Level> Levels { get; init; } = ImmutableList<Level>.Empty;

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
