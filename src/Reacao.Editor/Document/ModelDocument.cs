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

    /// <summary>Descrição livre do caso, para a tela e o memorial (formato 6, ADR 0049).</summary>
    public string Description { get; init; } = string.Empty;

    /// <summary>Classe da ação para os ψ, pela chave da norma; nulo = a norma escolhe.</summary>
    public string? PsiClass { get; init; }

    /// <summary>Preenchido quando o caso é uma imperfeição global gerada a partir de outro caso (pela chave).</summary>
    public ImperfectionEntry? Imperfection { get; init; }

    /// <summary>Origem do caso de vento gerado (formato 15, ADR 0059); nulo = caso do usuário.</summary>
    public WindCaseOrigin? WindOrigin { get; init; }

    /// <summary>Cor do caso na tela, em <c>#RRGGBB</c> (formato 17); nula = a cor automática.</summary>
    public string? Color { get; init; }
}

/// <summary>Vínculo de imperfeição global: caso de origem (pela chave), direção e ângulo.</summary>
public sealed record ImperfectionEntry(int SourceKey, LoadDirection Direction, double Angle);

/// <summary>Grupo de cargas: casos (pela chave) que formam uma única ação nas combinações.</summary>
public sealed record LoadGroupEntry(string Name, LoadGroupRelation Relation, ImmutableArray<int> CaseKeys);

/// <summary>Termo de combinação: caso (pela chave) e fator.</summary>
public readonly record struct CombinationTerm(int CaseKey, double Factor);

/// <summary>
/// Casos de carga citados nas configurações de análise, pela chave do documento: origem das massas do modal (caso
/// e fator), caso da rigidez do modal e caso da flambagem (ADR 0050).
/// </summary>
public sealed record AnalysisCaseKeys(ImmutableArray<CombinationTerm> ModalMass, int? ModalStiffnessCaseKey, int? BucklingCaseKey)
{
    /// <summary>Nenhum caso citado.</summary>
    public static AnalysisCaseKeys Empty { get; } = new(ImmutableArray<CombinationTerm>.Empty, null, null);

    /// <inheritdoc/>
    public bool Equals(AnalysisCaseKeys? other) =>
        other is not null && ModalMass.SequenceEqual(other.ModalMass)
        && ModalStiffnessCaseKey == other.ModalStiffnessCaseKey && BucklingCaseKey == other.BucklingCaseKey;

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(ModalMass.Length, ModalStiffnessCaseKey, BucklingCaseKey);
}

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
public sealed record ModelDocument
{
    /// <summary>
    /// Dados gerais do projeto (só para o memorial e o cabeçalho). É o <see cref="ProjectInfo"/> do núcleo, gravado
    /// pelo <c>ModelFile</c> desde o formato 4 (ADR 0047).
    /// </summary>
    public ProjectInfo Project { get; init; } = ProjectInfo.Empty;

    /// <summary>Casos sísmicos por espectro de resposta (formato 16, ADR 0240).</summary>
    public ImmutableList<SeismicCase> SeismicCases { get; init; } = ImmutableList<SeismicCase>.Empty;

    /// <summary>Ligações de aço (formato 18, ADR 0242).</summary>
    public ImmutableList<SteelConnection> Connections { get; init; } = ImmutableList<SteelConnection>.Empty;

    /// <summary>Resultados do túnel virtual por direção (formato 22, ADR 0246).</summary>
    public ImmutableList<WindTunnelDirection> WindTunnel { get; init; } = ImmutableList<WindTunnelDirection>.Empty;

    /// <summary>Edificações vizinhas (formato 41).</summary>
    public ImmutableList<NeighborBuilding> NeighborBuildings { get; init; } = ImmutableList<NeighborBuilding>.Empty;

    /// <summary>Fundações (formato 24, ADR 0248).</summary>
    public ImmutableList<Foundation> Foundations { get; init; } = ImmutableList<Foundation>.Empty;

    /// <summary>Estacas em grupo (formato 44, ADR 0268).</summary>
    public ImmutableList<PileGroup> PileGroups { get; init; } = ImmutableList<PileGroup>.Empty;

    /// <summary>Sapatas corridas sob parede (formato 69, ADR 0293).</summary>
    public ImmutableList<StripFooting> StripFootings { get; init; } = ImmutableList<StripFooting>.Empty;

    /// <summary>Armaduras editadas das barras de concreto (formato 26, ADR 0250).</summary>
    public ImmutableList<MemberReinforcement> Reinforcements { get; init; } = ImmutableList<MemberReinforcement>.Empty;

    /// <summary>Armaduras adotadas das lajes (formato 34, ADR 0258).</summary>
    public ImmutableList<SlabReinforcement> SlabReinforcements { get; init; } = ImmutableList<SlabReinforcement>.Empty;

    /// <summary>Peças compostas de madeira (formato 40).</summary>
    public ImmutableList<MemberTimberBuiltUp> TimberBuiltUps { get; init; } = ImmutableList<MemberTimberBuiltUp>.Empty;

    /// <summary>Ligações de madeira nos nós (formato 40).</summary>
    public ImmutableList<TimberJoint> TimberJoints { get; init; } = ImmutableList<TimberJoint>.Empty;

    /// <summary>Perfis do usuário levados no arquivo (formato 37, ADR 0261).</summary>
    public ImmutableList<ProfileDefinition> ProfileDefinitions { get; init; } = ImmutableList<ProfileDefinition>.Empty;

    /// <summary>Dados do vento pela NBR 6123 (formato 15, ADR 0059); nulo = sem vento.</summary>
    public WindSettings? Wind { get; init; }

    /// <summary>Lances de escada (formato 61, ADR 0283).</summary>
    public ImmutableList<StairRun> Stairs { get; init; } = ImmutableList<StairRun>.Empty;

    /// <summary>Uso de cada piso na redução da NBR 6120 (formato 15, ADR 0059).</summary>
    public ImmutableList<LoadReductionFloor> LoadReductionFloors { get; init; } = ImmutableList<LoadReductionFloor>.Empty;

    /// <summary>
    /// Nível das correções contra a segurança com que o projeto foi conferido (formato 50, ADR 0274). Projeto novo nasce no
    /// nível atual; o aberto de arquivo fica com o do arquivo (nulo nos antigos) até alguém refazer a conferência.
    /// </summary>
    public SafetyFixLevel? SavedFixLevel { get; init; } = SafetyFixLevel.Current;

    /// <summary>
    /// Escolhas de análise do projeto: o motor oficial (formato 5, ADR 0048) e P-Delta, modal e flambagem (formato
    /// 7, ADR 0050). É o <see cref="AnalysisSettings"/> do núcleo, mas sem as referências a casos de carga
    /// (<see cref="ModalSettings.MassFromLoads"/>, <see cref="ModalSettings.StiffnessCase"/> e
    /// <see cref="BucklingSettings.Case"/> ficam vazios aqui): os casos ficam em <see cref="AnalysisCases"/>, pela chave,
    /// porque os objetos de caso são refeitos a cada ida ao núcleo.
    /// </summary>
    public AnalysisSettings Analysis { get; init; } = AnalysisSettings.Default;

    /// <summary>Casos citados nas configurações de análise, pela chave do documento (ADR 0050).</summary>
    public AnalysisCaseKeys AnalysisCases { get; init; } = AnalysisCaseKeys.Empty;

    /// <summary>
    /// Registro do assistente: propostas aplicadas, só com as linhas aprovadas (formato 8, ADR 0092). Entra no
    /// documento no mesmo passo do desfazer que aplica a proposta, então desfazer antes de salvar tira a entrada.
    /// </summary>
    public ImmutableList<AssistantEntry> AssistantLog { get; init; } = ImmutableList<AssistantEntry>.Empty;

    /// <summary>Vistas com nome guardadas no arquivo (formato 9, ADR 0039). Só desenho.</summary>
    public ImmutableList<ModelView> Views { get; init; } = ImmutableList<ModelView>.Empty;

    /// <summary>Máscaras DWG de lançamento (formato 10, ADR 0038). Só desenho.</summary>
    public ImmutableList<ModelUnderlay> Underlays { get; init; } = ImmutableList<ModelUnderlay>.Empty;

    /// <summary>Critérios de projeto por material e tipo de barra (formato 14, ADR 0058).</summary>
    public ImmutableList<DesignCriterion> DesignCriteria { get; init; } = ImmutableList<DesignCriterion>.Empty;

    /// <summary>Grupos de flecha (formato 7, ADR 0050).</summary>
    public ImmutableList<DeflectionGroup> DeflectionGroups { get; init; } = ImmutableList<DeflectionGroup>.Empty;

    /// <summary>Grupos de barras do usuário (formato 29, ADR 0253).</summary>
    public ImmutableList<MemberGroup> MemberGroups { get; init; } = ImmutableList<MemberGroup>.Empty;

    /// <summary>Peças definidas à mão (formato 29, ADR 0253).</summary>
    public ImmutableList<MemberPiece> Pieces { get; init; } = ImmutableList<MemberPiece>.Empty;

    /// <summary>
    /// Pares de contraventamento (issue #101; gravados no formato 12, ADR 0056): ficam no documento para não se perderem ao editar na tela. Par que deixou
    /// de valer (barra apagada ou que não é mais tirante) não vai para o modelo de análise.
    /// </summary>
    public ImmutableList<BracingPair> BracingPairs { get; init; } = ImmutableList<BracingPair>.Empty;

    /// <summary>Placas, pelo número (formato 7, ADR 0050). A malha não fica no documento: é gerada no modelo de análise.</summary>
    public ImmutableSortedDictionary<int, Plate> Plates { get; init; } = ImmutableSortedDictionary<int, Plate>.Empty;

    /// <summary>Panos de carga, pelo número (formato 7, ADR 0050).</summary>
    public ImmutableSortedDictionary<int, LoadPanel> LoadPanels { get; init; } = ImmutableSortedDictionary<int, LoadPanel>.Empty;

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

    /// <summary>Camadas de desenho (formato 6, ADR 0049); o solver as ignora.</summary>
    public ImmutableList<Layer> Layers { get; init; } = ImmutableList<Layer>.Empty;

    /// <summary>
    /// Camada de cada nó, barra, casca e apoio (apoio pelo número do nó), pelo nome da camada. Fica fora das
    /// entidades de propósito: refazer um nó ou uma barra no editor não tira o objeto da camada.
    /// </summary>
    public ImmutableDictionary<(LayerTarget Target, int Id), string> LayerAssignments { get; init; } =
        ImmutableDictionary<(LayerTarget Target, int Id), string>.Empty;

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

    /// <summary>Materiais usados por barras, cascas, sólidos e lajes (distintos).</summary>
    public IReadOnlyList<Material> MaterialsInUse =>
        Members.Values.Select(m => m.Material)
            .Concat(Shells.Values.Select(s => s.Material))
            .Concat(Solids.Values.Select(s => s.Material))
            .Concat(Plates.Values.Select(p => p.Material))
            .Distinct().ToList();
}
