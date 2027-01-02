using Reacao.Core.Validation;

namespace Reacao.Core.Model;

/// <summary>Espaço de trabalho do modelo.</summary>
public enum ModelSpace
{
    /// <summary>Modelo espacial completo: seis graus de liberdade por nó.</summary>
    Space,

    /// <summary>
    /// Modelo plano no plano XZ (Y = 0): caso particular do modelo espacial em que Uy, Rx e Rz ficam
    /// impedidos em todos os nós. Restam Ux, Uz e Ry.
    /// </summary>
    PlaneXZ,
}

/// <summary>
/// Modelo estrutural de barras: nós, barras, apoios e casos de carga. O modelo é sempre espacial;
/// pórtico plano e treliça plana são o caso particular <see cref="ModelSpace.PlaneXZ"/>.
/// </summary>
public sealed class StructuralModel
{
    private readonly Dictionary<int, Node> _nodes = new();
    private Dictionary<int, Member> _members = new();
    private readonly Dictionary<int, Support> _supports = new();
    private readonly List<LoadCase> _loadCases = new();
    private readonly Dictionary<int, SolidElement> _solids = new();
    private readonly List<RigidDiaphragm> _diaphragms = new();
    private readonly List<EqualConstraint> _equalConstraints = new();
    private readonly List<RigidBodyConstraint> _rigidBodies = new();
    private readonly List<LoadCombination> _combinations = new();
    private readonly List<LoadGroup> _loadGroups = new();
    private readonly List<GridAxis> _gridAxes = new();
    private readonly List<Level> _levels = new();
    private readonly List<Layer> _layers = new();
    private readonly Dictionary<(LayerTarget, int), string> _layerOf = new();
    private readonly List<DeflectionGroup> _deflectionGroups = new();
    private readonly List<MemberGroup> _memberGroups = new();
    private readonly List<MemberPiece> _pieces = new();
    private readonly List<DesignCriterion> _designCriteria = new();
    private readonly List<AssistantEntry> _assistantLog = new();
    private readonly List<ModelView> _views = new();
    private readonly List<ModelUnderlay> _underlays = new();
    private readonly SortedDictionary<int, Plate> _plates = new();
    private readonly SortedDictionary<int, LoadPanel> _panels = new();
    private readonly Dictionary<int, ShellElement> _shells = new();

    public StructuralModel(ModelSpace space = ModelSpace.Space)
    {
        Space = space;
    }

    public ModelSpace Space { get; }

    /// <summary>Cria um modelo plano no plano XZ.</summary>
    public static StructuralModel Plane() => new(ModelSpace.PlaneXZ);

    public IReadOnlyCollection<Node> Nodes => _nodes.Values;
    public IReadOnlyCollection<Member> Members => _members.Values;
    public IReadOnlyCollection<Support> Supports => _supports.Values;
    public IReadOnlyList<LoadCase> LoadCases => _loadCases;
    public IReadOnlyList<RigidDiaphragm> Diaphragms => _diaphragms;
    public IReadOnlyList<EqualConstraint> EqualConstraints => _equalConstraints;
    public IReadOnlyList<RigidBodyConstraint> RigidBodies => _rigidBodies;
    public IReadOnlyList<LoadCombination> Combinations => _combinations;

    /// <summary>Grupos de cargas: casos que formam uma única ação nas combinações.</summary>
    public IReadOnlyList<LoadGroup> LoadGroups => _loadGroups;

    /// <summary>Casos sísmicos por espectro de resposta (formato 16, ADR 0240), na ordem de entrada.</summary>
    public IReadOnlyList<SeismicCase> SeismicCases { get; set; } = Array.Empty<SeismicCase>();

    /// <summary>Ligações de aço entre barras (formato 18, ADR 0242), na ordem de entrada.</summary>
    public IReadOnlyList<SteelConnection> Connections { get; set; } = Array.Empty<SteelConnection>();

    /// <summary>
    /// Cópia rasa com outras ligações, para verificar ligações propostas sem gravá-las no modelo. Nós, barras, cargas e
    /// o resto são os mesmos objetos: não edite a cópia.
    /// </summary>
    public StructuralModel WithConnections(IReadOnlyList<SteelConnection> connections)
    {
        var copy = (StructuralModel)MemberwiseClone();
        copy.Connections = connections;
        return copy;
    }

    /// <summary>
    /// Cópia rasa com a barra de mesmo número trocada e sem a armadura gravada dela, para verificar outra seção sem gravá-la.
    /// O resto são os mesmos objetos, inclusive as cargas, que seguem na barra original: não edite a cópia.
    /// </summary>
    public StructuralModel WithMember(Member member)
    {
        var copy = (StructuralModel)MemberwiseClone();
        copy._members = new(_members) { [member.Id] = member };
        copy.Reinforcements = [.. Reinforcements.Where(r => r.Member != member.Id)];
        return copy;
    }

    /// <summary>Cópia rasa com outras fundações, como <see cref="WithConnections"/>: não edite a cópia.</summary>
    public StructuralModel WithFoundations(IReadOnlyList<Foundation> foundations)
    {
        var copy = (StructuralModel)MemberwiseClone();
        copy.Foundations = foundations;
        return copy;
    }

    /// <summary>Resultados do túnel virtual por direção (formato 22, ADR 0246), na ordem de entrada.</summary>
    public IReadOnlyList<WindTunnelDirection> WindTunnel { get; set; } = Array.Empty<WindTunnelDirection>();

    /// <summary>Fundações do módulo Fundações (formato 24, ADR 0248), na ordem de entrada.</summary>
    public IReadOnlyList<Foundation> Foundations { get; set; } = Array.Empty<Foundation>();

    /// <summary>Estacas que trabalham em grupo (formato 44, ADR 0268), na ordem de entrada.</summary>
    public IReadOnlyList<PileGroup> PileGroups { get; set; } = Array.Empty<PileGroup>();

    /// <summary>Sapatas corridas sob parede (formato 69, ADR 0293), na ordem de entrada.</summary>
    public IReadOnlyList<StripFooting> StripFootings { get; set; } = Array.Empty<StripFooting>();

    /// <summary>Armaduras editadas das barras de concreto (formato 26, ADR 0250).</summary>
    public IReadOnlyList<MemberReinforcement> Reinforcements { get; set; } = Array.Empty<MemberReinforcement>();

    /// <summary>Armaduras adotadas das lajes (formato 34, ADR 0258).</summary>
    public IReadOnlyList<SlabReinforcement> SlabReinforcements { get; set; } = Array.Empty<SlabReinforcement>();

    /// <summary>Edificações vizinhas (formato 41, ADR 0265), para o vento e o túnel virtual.</summary>
    public IReadOnlyList<NeighborBuilding> NeighborBuildings { get; set; } = Array.Empty<NeighborBuilding>();

    /// <summary>Peças compostas de madeira (formato 40, ADR 0264).</summary>
    public IReadOnlyList<MemberTimberBuiltUp> TimberBuiltUps { get; set; } = Array.Empty<MemberTimberBuiltUp>();

    /// <summary>Ligações de madeira nos nós (formato 40, ADR 0264).</summary>
    public IReadOnlyList<TimberJoint> TimberJoints { get; set; } = Array.Empty<TimberJoint>();

    /// <summary>Perfis do usuário levados no arquivo (formato 37, ADR 0261); valem no modelo sobre o cadastro do computador.</summary>
    public IReadOnlyList<ProfileDefinition> ProfileDefinitions { get; set; } = Array.Empty<ProfileDefinition>();

    /// <summary>Dados do vento pela NBR 6123 (formato 15, ADR 0059); nulo = o projeto não tem vento.</summary>
    public WindSettings? Wind { get; set; }

    /// <summary>Lances de escada (formato 61, ADR 0283): sem rigidez; as reações vão às vigas e lajes no modelo de análise.</summary>
    public IReadOnlyList<StairRun> Stairs { get; set; } = Array.Empty<StairRun>();

    /// <summary>Uso de cada piso na redução das cargas da NBR 6120, pela cota (formato 15, ADR 0059).</summary>
    public IReadOnlyList<LoadReductionFloor> LoadReductionFloors { get; set; } = Array.Empty<LoadReductionFloor>();

    /// <summary>
    /// Nível das correções contra a segurança com que o projeto foi conferido (formato 68, ADR 0291; <see cref="SafetyFixLevel"/>);
    /// nulo nos arquivos de antes; modelo montado no programa nasce no nível atual. Gravar não muda o valor: só quem refaz a
    /// conferência (ou dispensa o aviso) o sobe.
    /// </summary>
    public SafetyFixLevel? SavedFixLevel { get; set; } = SafetyFixLevel.Current;

    /// <summary>Critérios de projeto (norma de ações, nível do perfil, opções e desvios); nulo = sem norma escolhida.</summary>
    public ProjectCriteria? Criteria { get; set; }

    /// <summary>Dados gerais do projeto (obra, cliente, responsável…). Só para o memorial e o cabeçalho: o solver os ignora.</summary>
    public ProjectInfo Project
    {
        get => _project;
        set => _project = value ?? throw new ArgumentNullException(nameof(value));
    }

    private ProjectInfo _project = ProjectInfo.Empty;

    /// <summary>
    /// Escolhas de análise do projeto: o motor oficial (Reação, OpenSees ou Comparação). O solver do Reação não as
    /// lê; servem à interface e ao memorial, que diz com que motor os números foram obtidos (ADR 0017).
    /// </summary>
    public AnalysisSettings Analysis
    {
        get => _analysis;
        set => _analysis = value ?? throw new ArgumentNullException(nameof(value));
    }

    private AnalysisSettings _analysis = AnalysisSettings.Default;

    /// <summary>Eixos estruturais, na ordem de entrada. Só referência de desenho: o solver os ignora.</summary>
    public IReadOnlyList<GridAxis> GridAxes => _gridAxes;

    /// <summary>Níveis com nome, na ordem de entrada. Só referência de desenho: o solver os ignora.</summary>
    public IReadOnlyList<Level> Levels => _levels;

    /// <summary>
    /// Acrescenta um eixo estrutural. O nome precisa ser único (sem diferenciar maiúsculas), os pontos distintos e
    /// finitos, e a faixa em Z, quando houver, com a cota inferior abaixo da superior.
    /// </summary>
    public GridAxis AddGridAxis(GridAxis axis)
    {
        ArgumentNullException.ThrowIfNull(axis);
        CheckName(axis.Name, _gridAxes.Select(a => a.Name), "eixo");
        if (!new[] { axis.StartX, axis.StartY, axis.EndX, axis.EndY }.All(double.IsFinite) || !(axis.Length > 0))
        {
            throw new ArgumentException($"O eixo \"{axis.Name}\" precisa de dois pontos distintos no plano XY.", nameof(axis));
        }

        if (axis.MinZ is { } low && axis.MaxZ is { } high && !(low < high))
        {
            throw new ArgumentException($"No eixo \"{axis.Name}\", a cota inferior precisa ficar abaixo da superior.", nameof(axis));
        }

        _gridAxes.Add(axis);
        return axis;
    }

    /// <summary>Retira o eixo estrutural com o nome dado; devolve falso se não existir.</summary>
    public bool RemoveGridAxis(string name) => _gridAxes.RemoveAll(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase)) > 0;

    /// <summary>Acrescenta um nível com nome. O nome precisa ser único (sem diferenciar maiúsculas) e a cota, finita.</summary>
    public Level AddLevel(Level level)
    {
        ArgumentNullException.ThrowIfNull(level);
        CheckName(level.Name, _levels.Select(l => l.Name), "nível");
        if (!double.IsFinite(level.Elevation))
        {
            throw new ArgumentException($"O nível \"{level.Name}\" precisa de uma cota finita.", nameof(level));
        }

        _levels.Add(level);
        return level;
    }

    /// <summary>Camadas de desenho, na ordem de entrada. Só organizam a tela: o solver as ignora (ADR 0049).</summary>
    public IReadOnlyList<Layer> Layers => _layers;

    /// <summary>Camada de cada objeto que está numa camada; os demais não aparecem aqui.</summary>
    public IReadOnlyDictionary<(LayerTarget Target, int Id), string> LayerAssignments => _layerOf;

    /// <summary>
    /// Acrescenta uma camada. O nome precisa ser único (sem diferenciar maiúsculas) e a cor, no formato <c>#RRGGBB</c>.
    /// </summary>
    public Layer AddLayer(Layer layer)
    {
        ArgumentNullException.ThrowIfNull(layer);
        CheckName(layer.Name, _layers.Select(l => l.Name), "camada");
        if (!IsColor(layer.Color))
        {
            throw new ArgumentException($"A cor da camada \"{layer.Name}\" precisa estar no formato #RRGGBB.", nameof(layer));
        }

        _layers.Add(layer);
        return layer;
    }

    /// <summary>Troca a cor ou a visibilidade de uma camada existente, pelo nome.</summary>
    public Layer UpdateLayer(Layer layer)
    {
        ArgumentNullException.ThrowIfNull(layer);
        var index = _layers.FindIndex(l => string.Equals(l.Name, layer.Name, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            throw new ArgumentException($"Não existe camada chamada \"{layer.Name}\".", nameof(layer));
        }

        if (!IsColor(layer.Color))
        {
            throw new ArgumentException($"A cor da camada \"{layer.Name}\" precisa estar no formato #RRGGBB.", nameof(layer));
        }

        _layers[index] = layer with { Name = _layers[index].Name };
        return _layers[index];
    }

    /// <summary>Retira a camada e tira dela todos os objetos (que continuam no modelo); devolve falso se não existir.</summary>
    public bool RemoveLayer(string name)
    {
        var layer = FindLayer(name);
        if (layer is null)
        {
            return false;
        }

        _layers.Remove(layer);
        foreach (var key in _layerOf.Where(p => p.Value == layer.Name).Select(p => p.Key).ToList())
        {
            _layerOf.Remove(key);
        }

        return true;
    }

    /// <summary>
    /// Põe o objeto numa camada, ou o tira de qualquer camada quando <paramref name="layer"/> é nulo. A camada precisa
    /// existir; o objeto, não: o vínculo de um objeto que não está no modelo é descartado na gravação.
    /// </summary>
    public void SetLayer(LayerTarget target, int id, string? layer)
    {
        if (layer is null)
        {
            _layerOf.Remove((target, id));
            return;
        }

        var found = FindLayer(layer) ?? throw new ArgumentException($"Não existe camada chamada \"{layer}\".", nameof(layer));
        _layerOf[(target, id)] = found.Name;
    }

    /// <summary>Nome da camada do objeto, ou nulo quando ele não está em camada.</summary>
    public string? LayerOf(LayerTarget target, int id) => _layerOf.TryGetValue((target, id), out var name) ? name : null;

    private Layer? FindLayer(string name) => _layers.FirstOrDefault(l => string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase));

    internal static bool IsColor(string? color) =>
        color is { Length: 7 } && color[0] == '#' && color.Skip(1).All(Uri.IsHexDigit);

    /// <summary>Propostas do assistente aplicadas ao modelo, na ordem de aprovação (formato 8, ADR 0092).</summary>
    public IReadOnlyList<AssistantEntry> AssistantLog => _assistantLog;

    /// <summary>Acrescenta ao registro do assistente uma proposta aplicada; a data precisa ser UTC.</summary>
    public AssistantEntry AddAssistantEntry(AssistantEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.Date.Kind != DateTimeKind.Utc)
            throw new ArgumentException("A data do registro do assistente precisa ser UTC.", nameof(entry));
        if (string.IsNullOrWhiteSpace(entry.Proposal) || entry.Changes is null || entry.Changes.Count == 0)
            throw new ArgumentException("O registro do assistente precisa da proposta e de pelo menos uma alteração.", nameof(entry));
        _assistantLog.Add(entry);
        return entry;
    }

    /// <summary>Vistas com nome guardadas no arquivo, na ordem de entrada (formato 9, ADR 0039). O cálculo as ignora.</summary>
    public IReadOnlyList<ModelView> Views => _views;

    /// <summary>
    /// Acrescenta uma vista. Confere só o que a vista precisa para ser aberta: nome não vazio e único (sem diferenciar
    /// maiúsculas), tipo válido, números finitos, três pontos de três números no tipo plano e alvo da câmera com três.
    /// </summary>
    public ModelView AddView(ModelView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        CheckName(view.Name, _views.Select(v => v.Name), "vista");
        if (!Enum.IsDefined(view.Kind))
            throw new ArgumentException($"A vista \"{view.Name}\" tem um tipo desconhecido.", nameof(view));
        if (view.Numbers().Any(x => !double.IsFinite(x)))
            throw new ArgumentException($"A vista \"{view.Name}\" tem um número que não é finito.", nameof(view));
        if (view.Kind == ModelViewKind.Plane && (view.Points is not { Length: 3 } pts || pts.Any(p => p is not { Length: 3 })))
            throw new ArgumentException($"A vista \"{view.Name}\" é de plano e precisa de três pontos (x, y, z).", nameof(view));
        if (view.Camera is { } cam && cam.Target is not { Length: 3 })
            throw new ArgumentException($"A câmera da vista \"{view.Name}\" precisa do alvo (x, y, z).", nameof(view));
        _views.Add(view);
        return view;
    }

    /// <summary>Máscaras DWG de lançamento, na ordem de entrada (formato 10, ADR 0038). O cálculo as ignora.</summary>
    public IReadOnlyList<ModelUnderlay> Underlays => _underlays;

    /// <summary>
    /// Acrescenta uma máscara. Confere só o que ela precisa para ser desenhada: caminho não vazio, escala finita e
    /// positiva, base com dois números e origem com três, todos finitos.
    /// </summary>
    public ModelUnderlay AddUnderlay(ModelUnderlay underlay)
    {
        ArgumentNullException.ThrowIfNull(underlay);
        if (string.IsNullOrWhiteSpace(underlay.Path))
            throw new ArgumentException("A máscara precisa do caminho do desenho.", nameof(underlay));
        if (!double.IsFinite(underlay.Scale) || underlay.Scale <= 0)
            throw new ArgumentException($"A máscara \"{underlay.Path}\" precisa de escala positiva.", nameof(underlay));
        if (underlay.Base is not { Length: 2 } || underlay.Origin is not { Length: 3 } || underlay.Base.Concat(underlay.Origin).Any(x => !double.IsFinite(x)))
            throw new ArgumentException($"A máscara \"{underlay.Path}\" precisa da base (x, y) e da origem (x, y, z) com números finitos.", nameof(underlay));
        _underlays.Add(underlay);
        return underlay;
    }

    /// <summary>Grupos de flecha (vãos de várias barras), na ordem de entrada (formato 7, ADR 0050).</summary>
    public IReadOnlyList<DeflectionGroup> DeflectionGroups => _deflectionGroups;

    /// <summary>
    /// Acrescenta ou troca (pelo nome) um grupo de flecha. O nome é único sem diferenciar maiúsculas; as barras são
    /// números, distintos, e não precisam existir ainda (as que não existem saem na gravação). Uma barra fica em um
    /// grupo só.
    /// </summary>
    public DeflectionGroup SetDeflectionGroup(DeflectionGroup group)
    {
        ArgumentNullException.ThrowIfNull(group);
        if (string.IsNullOrWhiteSpace(group.Name))
        {
            throw new ArgumentException("O grupo de flecha precisa de nome.", nameof(group));
        }

        if (group.Members is null || group.Members.Count == 0 || group.Members.Distinct().Count() != group.Members.Count)
        {
            throw new ArgumentException($"O grupo de flecha \"{group.Name}\" precisa de barras, sem repetição.", nameof(group));
        }

        var errors = new List<string>();
        MemberDesign.CheckLimits(group.Limits, errors);
        if (errors.Count > 0)
        {
            throw new ArgumentException($"Grupo de flecha \"{group.Name}\": {errors[0]}", nameof(group));
        }

        var index = _deflectionGroups.FindIndex(g => string.Equals(g.Name, group.Name, StringComparison.OrdinalIgnoreCase));
        var other = _deflectionGroups.Where((g, i) => i != index).SelectMany(g => g.Members.Select(m => (m, g.Name)))
            .FirstOrDefault(x => group.Members.Contains(x.m));
        if (other.Name is not null)
        {
            throw new ArgumentException($"A barra {other.m} já está no grupo de flecha \"{other.Name}\".", nameof(group));
        }

        if (index < 0)
        {
            _deflectionGroups.Add(group);
            return group;
        }

        _deflectionGroups[index] = group with { Name = _deflectionGroups[index].Name };
        return _deflectionGroups[index];
    }

    /// <summary>Retira o grupo de flecha com o nome dado; devolve falso se não existir.</summary>
    public bool RemoveDeflectionGroup(string name) =>
        _deflectionGroups.RemoveAll(g => string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase)) > 0;

    /// <summary>Grupo de flecha da barra, ou nulo.</summary>
    public DeflectionGroup? DeflectionGroupOf(int memberId) => _deflectionGroups.FirstOrDefault(g => g.Members.Contains(memberId));

    /// <summary>Grupos de barras do usuário, na ordem de entrada (formato 29, ADR 0253).</summary>
    public IReadOnlyList<MemberGroup> MemberGroups => _memberGroups;

    /// <summary>
    /// Acrescenta ou troca (pelo nome) um grupo de barras. O nome é único sem diferenciar maiúsculas; as barras são
    /// números distintos, que não precisam existir ainda (as que não existem saem na gravação). Uma barra fica em um
    /// grupo só.
    /// </summary>
    public MemberGroup SetMemberGroup(MemberGroup group)
    {
        ArgumentNullException.ThrowIfNull(group);
        if (string.IsNullOrWhiteSpace(group.Name))
        {
            throw new ArgumentException("O grupo de barras precisa de nome.", nameof(group));
        }

        if (group.Members is null || group.Members.Count == 0 || group.Members.Distinct().Count() != group.Members.Count)
        {
            throw new ArgumentException($"O grupo de barras \"{group.Name}\" precisa de barras, sem repetição.", nameof(group));
        }

        var index = _memberGroups.FindIndex(g => string.Equals(g.Name, group.Name, StringComparison.OrdinalIgnoreCase));
        var other = _memberGroups.Where((g, i) => i != index).SelectMany(g => g.Members.Select(m => (m, g.Name)))
            .FirstOrDefault(x => group.Members.Contains(x.m));
        if (other.Name is not null)
        {
            throw new ArgumentException($"A barra {other.m} já está no grupo \"{other.Name}\".", nameof(group));
        }

        if (index < 0)
        {
            _memberGroups.Add(group);
            return group;
        }

        _memberGroups[index] = group with { Name = _memberGroups[index].Name };
        return _memberGroups[index];
    }

    /// <summary>Retira o grupo de barras com o nome dado; devolve falso se não existir.</summary>
    public bool RemoveMemberGroup(string name) =>
        _memberGroups.RemoveAll(g => string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase)) > 0;

    /// <summary>Grupo de barras da barra, ou nulo.</summary>
    public MemberGroup? MemberGroupOf(int memberId) => _memberGroups.FirstOrDefault(g => g.Members.Contains(memberId));

    /// <summary>Peças definidas à mão, na ordem de entrada (formato 29, ADR 0253).</summary>
    public IReadOnlyList<MemberPiece> Pieces => _pieces;

    /// <summary>
    /// Acrescenta ou troca (pelo nome) uma peça. Nome único sem diferenciar maiúsculas; duas ou mais barras distintas,
    /// na ordem da cadeia; uma barra fica em uma peça só. A geometria não é conferida aqui.
    /// </summary>
    public MemberPiece SetPiece(MemberPiece piece)
    {
        ArgumentNullException.ThrowIfNull(piece);
        if (string.IsNullOrWhiteSpace(piece.Name))
        {
            throw new ArgumentException("A peça precisa de nome.", nameof(piece));
        }

        if (piece.Members is null || piece.Members.Count < 2 || piece.Members.Distinct().Count() != piece.Members.Count)
        {
            throw new ArgumentException($"A peça \"{piece.Name}\" precisa de duas ou mais barras, sem repetição.", nameof(piece));
        }

        var index = _pieces.FindIndex(p => string.Equals(p.Name, piece.Name, StringComparison.OrdinalIgnoreCase));
        var other = _pieces.Where((p, i) => i != index).SelectMany(p => p.Members.Select(m => (m, p.Name)))
            .FirstOrDefault(x => piece.Members.Contains(x.m));
        if (other.Name is not null)
        {
            throw new ArgumentException($"A barra {other.m} já está na peça \"{other.Name}\".", nameof(piece));
        }

        if (index < 0)
        {
            _pieces.Add(piece);
            return piece;
        }

        _pieces[index] = piece with { Name = _pieces[index].Name };
        return _pieces[index];
    }

    /// <summary>Retira a peça com o nome dado; devolve falso se não existir.</summary>
    public bool RemovePiece(string name) =>
        _pieces.RemoveAll(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) > 0;

    /// <summary>Peça da barra, ou nulo.</summary>
    public MemberPiece? PieceOf(int memberId) => _pieces.FirstOrDefault(p => p.Members.Contains(memberId));

    /// <summary>Critérios de projeto por material e tipo de barra, na ordem de entrada (formato 14, ADR 0058).</summary>
    public IReadOnlyList<DesignCriterion> DesignCriteria => _designCriteria;

    /// <summary>Acrescenta ou troca (pelo nome, sem diferenciar maiúsculas) um critério de projeto.</summary>
    public DesignCriterion SetDesignCriterion(DesignCriterion criterion)
    {
        ArgumentNullException.ThrowIfNull(criterion);
        if (criterion.Validate() is { Count: > 0 } errors)
        {
            throw new ArgumentException(errors[0], nameof(criterion));
        }

        var index = _designCriteria.FindIndex(c => string.Equals(c.Name, criterion.Name, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            _designCriteria.Add(criterion);
            return criterion;
        }

        _designCriteria[index] = criterion with { Name = _designCriteria[index].Name };
        return _designCriteria[index];
    }

    /// <summary>Critério de projeto pelo nome (sem diferenciar maiúsculas), ou nulo.</summary>
    public DesignCriterion? FindDesignCriterion(string name) =>
        _designCriteria.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Retira o critério com o nome dado; devolve falso se não existir. Recusa o critério que ainda tem barras ligadas:
    /// elas perderiam os valores herdados.
    /// </summary>
    public bool RemoveDesignCriterion(string name)
    {
        if (FindDesignCriterion(name) is not { } c)
        {
            return false;
        }

        if (Members.FirstOrDefault(m => m.Criterion is { } l && string.Equals(l.Name, c.Name, StringComparison.OrdinalIgnoreCase)) is { } used)
        {
            throw new InvalidOperationException($"O critério \"{c.Name}\" ainda é usado pela barra {used.Id}.");
        }

        return _designCriteria.Remove(c);
    }

    /// <summary>
    /// Projeto que vale para a barra: o do critério ligado, com os campos próprios da barra por cima; sem critério (ou
    /// com um critério que não existe), o <see cref="Member.Design"/> da barra.
    /// </summary>
    public MemberDesign EffectiveDesign(Member member)
    {
        ArgumentNullException.ThrowIfNull(member);
        var own = member.Design ?? MemberDesign.Default;
        return member.Criterion is { } link && FindDesignCriterion(link.Name) is { } c
            ? c.Design.Override(own, link.Own ?? Array.Empty<string>())
            : own;
    }

    /// <summary>Opções da norma que valem para a barra: as do critério, com as da própria barra por cima.</summary>
    public IReadOnlyDictionary<string, string> EffectiveDesignOptions(Member member)
    {
        ArgumentNullException.ThrowIfNull(member);
        var options = new SortedDictionary<string, string>(StringComparer.Ordinal);
        if (member.Criterion is not { } link)
        {
            return options;
        }

        foreach (var kv in FindDesignCriterion(link.Name)?.Options ?? new Dictionary<string, string>())
        {
            options[kv.Key] = kv.Value;
        }

        foreach (var kv in link.Options ?? new Dictionary<string, string>())
        {
            options[kv.Key] = kv.Value;
        }

        return options;
    }

    private readonly List<BracingPair> _bracingPairs = new();

    /// <summary>
    /// Pares de contraventamento (as duas diagonais de um X de tirantes): quando as duas ficam com o esforço
    /// proibido no mesmo caso, continuam ativas com metade da rigidez axial em vez de saírem (ADR 00191). Sem
    /// pares, nada muda.
    /// </summary>
    public IReadOnlyList<BracingPair> BracingPairs => _bracingPairs;

    /// <summary>
    /// Declara o par. As duas barras precisam existir, ser de treliça, de um só sentido (o mesmo) e não estar em
    /// outro par. Declarar de novo o mesmo par não faz nada.
    /// </summary>
    public BracingPair AddBracingPair(int memberA, int memberB)
    {
        var pair = new BracingPair(Math.Min(memberA, memberB), Math.Max(memberA, memberB));
        if (_bracingPairs.Contains(pair))
        {
            return pair;
        }

        if (memberA == memberB || !_members.TryGetValue(memberA, out var a) || !_members.TryGetValue(memberB, out var b))
        {
            throw new ArgumentException($"O par de contraventamento precisa de duas barras diferentes do modelo ({memberA} e {memberB}).");
        }

        if (a.Behavior != MemberBehavior.Truss || b.Behavior != MemberBehavior.Truss || a.AxialLimit == AxialLimit.None || a.AxialLimit != b.AxialLimit)
        {
            throw new ArgumentException($"As barras {memberA} e {memberB} do par precisam ser de treliça e de um só sentido, o mesmo nas duas.");
        }

        if (_bracingPairs.Any(q => q.Contains(memberA) || q.Contains(memberB)))
        {
            throw new ArgumentException($"A barra {memberA} ou a {memberB} já está em outro par de contraventamento.");
        }

        _bracingPairs.Add(pair);
        return pair;
    }

    /// <summary>Desfaz o par que contém a barra; devolve falso se não havia.</summary>
    public bool RemoveBracingPair(int member) => _bracingPairs.RemoveAll(q => q.Contains(member)) > 0;

    /// <summary>Placas, pelo número (formato 7, ADR 0050). A malha é gerada no modelo de análise.</summary>
    public IReadOnlyCollection<Plate> Plates => _plates.Values;

    /// <summary>Acrescenta ou troca (pelo número) uma placa; a geometria e os valores são conferidos.</summary>
    public Plate SetPlate(Plate plate)
    {
        ArgumentNullException.ThrowIfNull(plate);
        var errors = plate.Validate();
        if (errors.Count > 0)
        {
            throw new ArgumentException(errors[0], nameof(plate));
        }

        _plates[plate.Id] = plate;
        return plate;
    }

    /// <summary>Placa pelo número, ou nula.</summary>
    public Plate? FindPlate(int id) => _plates.GetValueOrDefault(id);

    /// <summary>Retira a placa (as cargas dela nos casos ficam sem efeito e saem na gravação); devolve falso se não existir.</summary>
    public bool RemovePlate(int id) => _plates.Remove(id);

    /// <summary>Panos de distribuição de carga, pelo número (formato 7, ADR 0050).</summary>
    public IReadOnlyCollection<LoadPanel> LoadPanels => _panels.Values;

    /// <summary>Acrescenta ou troca (pelo número) um pano de carga; a geometria e a direção são conferidas.</summary>
    public LoadPanel SetLoadPanel(LoadPanel panel)
    {
        ArgumentNullException.ThrowIfNull(panel);
        var errors = panel.Validate();
        if (errors.Count > 0)
        {
            throw new ArgumentException(errors[0], nameof(panel));
        }

        _panels[panel.Id] = panel;
        return panel;
    }

    /// <summary>Pano pelo número, ou nulo.</summary>
    public LoadPanel? FindLoadPanel(int id) => _panels.GetValueOrDefault(id);

    /// <summary>Retira o pano (as cargas dele nos casos ficam sem efeito e saem na gravação); devolve falso se não existir.</summary>
    public bool RemoveLoadPanel(int id) => _panels.Remove(id);

    /// <summary>Retira o nível com o nome dado; devolve falso se não existir.</summary>
    public bool RemoveLevel(string name) => _levels.RemoveAll(l => string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase)) > 0;

    private static void CheckName(string name, IEnumerable<string> existing, string what)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException($"O {what} precisa de um nome.", nameof(name));
        }

        if (existing.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ArgumentException($"Já existe um {what} chamado \"{name}\".", nameof(name));
        }
    }

    /// <summary>Verdadeiro quando há diafragma, igualdade de graus de liberdade ou corpo rígido.</summary>
    public bool HasConstraints => _diaphragms.Count + _equalConstraints.Count + _rigidBodies.Count > 0;
    public IReadOnlyCollection<ShellElement> Shells => _shells.Values;

    public Node AddNode(int id, double x, double y, double z)
    {
        if (_nodes.ContainsKey(id))
        {
            throw new ArgumentException($"Já existe um nó com id {id}.", nameof(id));
        }

        var node = new Node(id, x, y, z);
        _nodes.Add(id, node);
        return node;
    }

    /// <summary>Adiciona um nó no plano XZ (Y = 0): <paramref name="x"/> horizontal e <paramref name="z"/> vertical.</summary>
    public Node AddPlaneNode(int id, double x, double z) => AddNode(id, x, 0.0, z);

    public Member AddMember(Member member)
    {
        if (_members.ContainsKey(member.Id))
        {
            throw new ArgumentException($"Já existe uma barra com id {member.Id}.", nameof(member));
        }

        EnsureNodeBelongs(member.Start);
        EnsureNodeBelongs(member.End);
        _members.Add(member.Id, member);
        return member;
    }

    /// <summary>
    /// Troca a barra de mesmo número pela dada, que tem de ir entre os mesmos nós; as cargas dos casos passam para a nova.
    /// </summary>
    public Member ReplaceMember(Member member)
    {
        ArgumentNullException.ThrowIfNull(member);
        var old = _members[member.Id];
        if (old.Start.Id != member.Start.Id || old.End.Id != member.End.Id)
        {
            throw new ArgumentException($"A barra {member.Id} nova não liga os mesmos nós.", nameof(member));
        }

        EnsureNodeBelongs(member.Start);
        EnsureNodeBelongs(member.End);
        _members[member.Id] = member;
        foreach (var c in _loadCases)
        {
            c.ReplaceMember(old, new[] { (member, 0.0, 1.0) });
        }

        return member;
    }

    /// <summary>Retira uma barra do modelo (usado ao dividir barras nos nós de uma malha).</summary>
    public bool RemoveMember(int id) => _members.Remove(id);

    public Support AddSupport(Support support)
    {
        EnsureNodeBelongs(support.Node);
        if (_supports.ContainsKey(support.Node.Id))
        {
            throw new ArgumentException($"O nó {support.Node.Id} já tem apoio.", nameof(support));
        }

        _supports.Add(support.Node.Id, support);
        return support;
    }

    public ShellElement AddShell(ShellElement shell)
    {
        if (_shells.ContainsKey(shell.Id))
        {
            throw new ArgumentException($"Já existe uma casca com id {shell.Id}.", nameof(shell));
        }

        foreach (var n in shell.Nodes)
        {
            EnsureNodeBelongs(n);
        }

        _shells.Add(shell.Id, shell);
        return shell;
    }

    public ShellElement GetShell(int id) => _shells[id];

    internal bool RemoveShell(int id) => _shells.Remove(id);

    /// <summary>Retira um nó que nenhum elemento usa mais (renumeração da malha das placas).</summary>
    internal bool RemoveNode(int id) => _nodes.Remove(id);

    public IReadOnlyCollection<SolidElement> Solids => _solids.Values;

    public SolidElement AddSolid(SolidElement solid)
    {
        if (_solids.ContainsKey(solid.Id))
        {
            throw new ArgumentException($"Já existe um sólido com id {solid.Id}.", nameof(solid));
        }

        foreach (var n in solid.Nodes)
        {
            EnsureNodeBelongs(n);
        }

        _solids.Add(solid.Id, solid);
        return solid;
    }

    public SolidElement GetSolid(int id) => _solids[id];

    /// <summary>Põe outros nós no diafragma deste; falso quando ele não está em diafragma.</summary>
    internal bool ExtendDiaphragm(Node node, IEnumerable<Node> added)
    {
        var i = _diaphragms.FindIndex(d => d.Nodes.Contains(node));
        if (i >= 0)
        {
            _diaphragms[i] = _diaphragms[i] with { Nodes = [.. _diaphragms[i].Nodes, .. added] };
        }

        return i >= 0;
    }

    /// <summary>Acrescenta um diafragma rígido horizontal; o primeiro nó é o de referência.</summary>
    public RigidDiaphragm AddDiaphragm(string name, params Node[] nodes)
    {
        foreach (var n in nodes)
        {
            EnsureNodeBelongs(n);
        }

        var diaphragm = new RigidDiaphragm(name, nodes.ToList());
        _diaphragms.Add(diaphragm);
        return diaphragm;
    }

    /// <summary>Iguala graus de liberdade (Ux, Uy, Uz, Rx, Ry, Rz) dos nós aos do primeiro.</summary>
    public EqualConstraint AddEqualConstraint(string name, IReadOnlyList<bool> dofs, params Node[] nodes)
    {
        if (dofs.Count != 6)
        {
            throw new ArgumentException("Informe seis graus de liberdade: Ux, Uy, Uz, Rx, Ry, Rz.", nameof(dofs));
        }

        foreach (var n in nodes)
        {
            EnsureNodeBelongs(n);
        }

        var constraint = new EqualConstraint(name, nodes.ToList(), dofs.ToArray());
        _equalConstraints.Add(constraint);
        return constraint;
    }

    /// <summary>Liga os nós ao primeiro como corpo rígido.</summary>
    public RigidBodyConstraint AddRigidBody(string name, params Node[] nodes)
    {
        foreach (var n in nodes)
        {
            EnsureNodeBelongs(n);
        }

        var body = new RigidBodyConstraint(name, nodes.ToList());
        _rigidBodies.Add(body);
        return body;
    }

    public LoadCombination AddCombination(string name, params (LoadCase Case, double Factor)[] terms)
    {
        var combination = new LoadCombination(name, terms.ToList());
        _combinations.Add(combination);
        return combination;
    }

    /// <summary>Acrescenta uma combinação pronta (com tipo e descrição). Os casos precisam estar no modelo.</summary>
    public LoadCombination AddCombination(LoadCombination combination)
    {
        ArgumentNullException.ThrowIfNull(combination);
        foreach (var (c, _) in combination.Terms)
        {
            EnsureCaseBelongs(c);
        }

        _combinations.Add(combination);
        return combination;
    }

    /// <summary>Retira as combinações que atendem à condição e devolve quantas saíram.</summary>
    public int RemoveCombinations(Predicate<LoadCombination> match) => _combinations.RemoveAll(match);

    /// <summary>
    /// Cria um grupo de cargas. Os casos precisam estar no modelo, ter a mesma natureza e a mesma ocorrência e não
    /// pertencer a outro grupo. Casos de imperfeição não entram em grupo.
    /// </summary>
    public LoadGroup AddLoadGroup(string name, LoadGroupRelation relation, params LoadCase[] cases)
    {
        if (cases.Length == 0)
        {
            throw new ArgumentException($"O grupo de cargas \"{name}\" não tem casos.", nameof(cases));
        }

        foreach (var c in cases)
        {
            EnsureCaseBelongs(c);
            if (c.Imperfection is not null)
            {
                throw new ArgumentException($"O caso de imperfeição \"{c.Name}\" não pode entrar em grupo de cargas.", nameof(cases));
            }

            if (_loadGroups.Any(g => g.Cases.Any(x => ReferenceEquals(x, c))) || cases.Count(x => ReferenceEquals(x, c)) > 1)
            {
                throw new ArgumentException($"O caso \"{c.Name}\" já pertence a um grupo de cargas.", nameof(cases));
            }

            if (c.Nature != cases[0].Nature || c.Occurrence != cases[0].Occurrence)
            {
                throw new ArgumentException(
                    $"O grupo de cargas \"{name}\" mistura naturezas ou ocorrências diferentes (\"{cases[0].Name}\" e \"{c.Name}\").", nameof(cases));
            }
        }

        var group = new LoadGroup(name, relation, cases.ToList());
        _loadGroups.Add(group);
        return group;
    }

    /// <summary>Grupo de cargas a que o caso pertence, ou nulo.</summary>
    public LoadGroup? GroupOf(LoadCase loadCase) => _loadGroups.FirstOrDefault(g => g.Cases.Any(c => ReferenceEquals(c, loadCase)));

    /// <summary>
    /// Arranjo parcial de uma sobrecarga que está inteira em outro caso (<see cref="LoadGroup.IsArrangement"/>): quem soma os casos
    /// para achar a carga do piso não pode contá-lo.
    /// </summary>
    public bool IsPartialArrangement(LoadCase loadCase) =>
        GroupOf(loadCase) is { IsArrangement: true } g && !ReferenceEquals(g.Cases[0], loadCase);

    /// <summary>Desfaz um grupo de cargas (os casos continuam no modelo).</summary>
    public bool RemoveLoadGroup(LoadGroup group) => _loadGroups.Remove(group);

    private void EnsureCaseBelongs(LoadCase loadCase)
    {
        if (!_loadCases.Any(c => ReferenceEquals(c, loadCase)))
        {
            throw new ArgumentException($"O caso \"{loadCase.Name}\" não pertence a este modelo.", nameof(loadCase));
        }
    }

    public LoadCase AddLoadCase(LoadCase loadCase)
    {
        ArgumentNullException.ThrowIfNull(loadCase);
        var foreign = ModelValidator.ValidateLoadCase(this, loadCase);
        if (foreign.Count > 0)
        {
            throw new ArgumentException(string.Join(" ", foreign.Select(i => i.Message)), nameof(loadCase));
        }

        _loadCases.Add(loadCase);
        return loadCase;
    }

    public Node GetNode(int id) => _nodes[id];

    public Member GetMember(int id) => _members[id];

    /// <summary>O nó pelo número, ou nulo (busca direta, sem percorrer a lista).</summary>
    public Node? FindNode(int id) => _nodes.GetValueOrDefault(id);

    /// <summary>A barra pelo número, ou nula (busca direta, sem percorrer a lista).</summary>
    public Member? FindMember(int id) => _members.GetValueOrDefault(id);

    public Support? GetSupport(int nodeId) => _supports.TryGetValue(nodeId, out var s) ? s : null;

    /// <summary>Verifica a consistência do modelo antes do cálculo.</summary>
    public IReadOnlyList<ModelIssue> Validate() => ModelValidator.Validate(this);

    /// <summary>Verdadeiro se este nó (o mesmo objeto, não só o mesmo número) pertence ao modelo.</summary>
    public bool Contains(Node node) => _nodes.TryGetValue(node.Id, out var existing) && ReferenceEquals(existing, node);

    /// <summary>Verdadeiro se esta barra (o mesmo objeto, não só o mesmo número) pertence ao modelo.</summary>
    public bool Contains(Member member) => _members.TryGetValue(member.Id, out var existing) && ReferenceEquals(existing, member);

    /// <summary>Verdadeiro se esta casca (o mesmo objeto, não só o mesmo número) pertence ao modelo.</summary>
    public bool Contains(ShellElement shell) => _shells.TryGetValue(shell.Id, out var existing) && ReferenceEquals(existing, shell);

    /// <summary>Verdadeiro se este sólido (o mesmo objeto, não só o mesmo número) pertence ao modelo.</summary>
    public bool Contains(SolidElement solid) => _solids.TryGetValue(solid.Id, out var existing) && ReferenceEquals(existing, solid);

    private void EnsureNodeBelongs(Node node)
    {
        if (!_nodes.TryGetValue(node.Id, out var existing) || !ReferenceEquals(existing, node))
        {
            throw new ArgumentException($"O nó {node.Id} não pertence a este modelo.", nameof(node));
        }
    }
}
