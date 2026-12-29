using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Contagens do modelo mostradas no painel Projeto.</summary>
public sealed record ModelSummary(int Nodes, int Members, int Supports, int Shells, int Solids,
    int Sections, int Materials, int LoadCases, int Combinations, int GridLines, int Levels)
{
    /// <summary>Nenhum modelo aberto.</summary>
    public static ModelSummary Empty { get; } = new(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
}

/// <summary>
/// Grupos do modelo para as setinhas do painel: cada lista é (rótulo, quantidade, chave do clique). Montado pela
/// janela a cada mudança do documento.
/// </summary>
public sealed record ProjectTree(
    IReadOnlyList<(string Label, int Count, string Key)> GridAxes,
    IReadOnlyList<(string Label, int Count, string Key)> Levels,
    IReadOnlyList<(string Label, int Count, string Key)> NodeGroups,
    IReadOnlyList<(string Label, int Count, string Key)> MemberGroups,
    IReadOnlyList<(string Label, int Count, string Key)> SupportGroups)
{
    public static ProjectTree Empty { get; } = new([], [], [], [], []);

    /// <summary>Plantas, uma por nível (rótulo, nós no nível, chave "view:plan:z"), ADR 0038.</summary>
    public IReadOnlyList<(string Label, int Count, string Key)> PlanViews { get; init; } = [];

    /// <summary>Elevações e cortes, um por eixo (rótulo, nós no eixo, chave "view:elev:y" ou "view:sect:x").</summary>
    public IReadOnlyList<(string Label, int Count, string Key)> AxisViews { get; init; } = [];

    /// <summary>Vistas criadas pelo usuário e abertas agora (rótulo, −1, chave "view:open:Id").</summary>
    public IReadOnlyList<(string Label, int Count, string Key)> CustomViews { get; init; } = [];

    /// <summary>Camadas (nome, objetos, chave de seleção), na ordem do modelo (ADR 0026).</summary>
    public IReadOnlyList<(string Label, int Count, string Key)> Layers { get; init; } = [];

    /// <summary>Grupos de barras do usuário (nome, barras, chave de seleção), formato 29.</summary>
    public IReadOnlyList<(string Label, int Count, string Key)> UserMemberGroups { get; init; } = [];

    /// <summary>Panos de carga (rótulo, área arredondada, chave de seleção), ADR 0031.</summary>
    public IReadOnlyList<(string Label, int Count, string Key)> Panels { get; init; } = [];

    /// <summary>Lajes (rótulo com espessura, casos com carga, chave de seleção), ADR 0036.</summary>
    public IReadOnlyList<(string Label, int Count, string Key)> Plates { get; init; } = [];

    /// <summary>Lances de escada (rótulo, espelhos, chave de seleção).</summary>
    public IReadOnlyList<(string Label, int Count, string Key)> Stairs { get; init; } = [];

    /// <summary>Cor #RRGGBB de cada camada, na mesma ordem.</summary>
    public IReadOnlyList<string> LayerColors { get; init; } = [];
}

/// <summary>Linha da lista do painel Projeto.</summary>
public sealed partial class ProjectItemViewModel(string label, string icon, string count, int level = 0, string key = "",
    string group = "", bool expanded = false) : ObservableObject
{
    /// <summary>Vista guardada: o botão direito oferece renomear, copiar e apagar (tela de 07/12).</summary>
    public bool IsSavedView => Key.StartsWith(ProjectPaneViewModel.SavedViewPrefix, StringComparison.Ordinal);

    public string ViewName => IsSavedView ? Key[ProjectPaneViewModel.SavedViewPrefix.Length..] : "";

    /// <summary>Renomeando aqui mesmo na lista.</summary>
    [ObservableProperty]
    private bool _isRenaming;

    [ObservableProperty]
    private string _renameText = "";

    [ObservableProperty]
    private string _renameError = "";

    /// <summary>Grupo que a setinha abre e fecha; vazio = linha sem filhos.</summary>
    public string Group { get; } = group;

    public bool HasChildren => Group.Length > 0;

    public bool IsExpanded { get; } = expanded;

    /// <summary>Setinha: ▾ aberta, ▸ fechada.</summary>
    public string Chevron => HasChildren ? (IsExpanded ? "▾" : "▸") : "";

    /// <summary>O que o clique faz (selecionar nós, barras de uma seção, ativar um caso...); vazio = nada.</summary>
    public string Key { get; } = key;

    public bool IsActionable => Key.Length > 0;

    public string Label { get; } = label;

    /// <summary>Tipo que o olho da linha mostra ou oculta nas vistas ("nodes", "members"...); nulo sem olho.</summary>
    public string? VisibilityKind { get; init; }

    public bool CanHide => VisibilityKind is not null;

    /// <summary>O olho: desmarcado, o tipo some das vistas (só tela, nada muda no modelo).</summary>
    [ObservableProperty]
    private bool _isShown = true;

    /// <summary>Quem guarda os tipos ocultos (o painel).</summary>
    public Action<string, bool>? ShownChanged { get; init; }

    partial void OnIsShownChanged(bool value)
    {
        if (VisibilityKind is { } k)
            ShownChanged?.Invoke(k, value);
    }

    public string Icon { get; } = icon;

    public string Count { get; } = count;

    public int Level { get; } = level;

    /// <summary>Cor do caso de carga (bolinha antes do nome); nula nas outras linhas.</summary>
    public string? Swatch { get; init; }

    public bool HasSwatch => Swatch is not null;

    /// <summary>Recuo em pixels, pelo nível.</summary>
    public double Indent => 8 + Level * 14;
}

/// <summary>Seção da lista (Referências, Elementos, Atributos...).</summary>
public sealed class ProjectSectionViewModel(string header, IReadOnlyList<ProjectItemViewModel> items)
{
    public string Header { get; } = header;

    public IReadOnlyList<ProjectItemViewModel> Items { get; } = items;
}

/// <summary>Opção do seletor no topo do painel.</summary>
public sealed partial class ProjectSegmentViewModel(string key) : ObservableObject
{
    public string Key { get; } = key;

    [ObservableProperty]
    private string _label = "";

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>
/// Painel Projeto: seletor Modelo · Vistas · Cargas · Grupos, filtro, lista por seções e caso ativo no rodapé
/// (identidade visual da ADR 0020). Sem modelo aberto, mostra as categorias zeradas.
/// </summary>
public sealed partial class ProjectPaneViewModel : Tool
{
    /// <summary>Começo da chave das linhas de vista guardada ("view:saved:Nome").</summary>
    public const string SavedViewPrefix = "view:saved:";

    /// <summary>Renomeia a vista guardada (nome atual, novo); devolve a chave do erro ou nulo.</summary>
    public Func<string, string, string?>? RenameView { get; set; }

    /// <summary>Copia a vista guardada com outro nome.</summary>
    public Action<string>? CopyView { get; set; }

    /// <summary>Apaga a vista guardada do arquivo.</summary>
    public Action<string>? DeleteView { get; set; }

    [RelayCommand]
    private void StartRename(ProjectItemViewModel item)
    {
        item.RenameText = item.ViewName;
        item.RenameError = "";
        item.IsRenaming = true;
    }

    [RelayCommand]
    private void CommitRename(ProjectItemViewModel item)
    {
        if (!item.IsRenaming)
            return;
        if (RenameView?.Invoke(item.ViewName, item.RenameText) is { } error)
        {
            item.RenameError = _l[error];
            return;
        }

        item.IsRenaming = false;
    }

    [RelayCommand]
    private void CancelRename(ProjectItemViewModel item) => item.IsRenaming = false;

    [RelayCommand]
    private void CopySavedView(ProjectItemViewModel item) => CopyView?.Invoke(item.ViewName);

    [RelayCommand]
    private void DeleteSavedView(ProjectItemViewModel item) => DeleteView?.Invoke(item.ViewName);

    private readonly Localizer _l;
    private ModelSummary _summary = ModelSummary.Empty;

    public ProjectPaneViewModel(Localizer l)
    {
        _l = l;
        Id = "Project";
        CanClose = false;
        Segments = [new("project.segment.model"), new("project.segment.views"), new("project.segment.loads"), new("project.segment.groups")];
        _selectedSegment = Segments[0];
        _selectedSegment.IsSelected = true;
        Refresh();
        _l.OnLanguageChange(this, () => Refresh());
    }

    public IReadOnlyList<ProjectSegmentViewModel> Segments { get; }

    public ObservableCollection<ProjectSectionViewModel> Sections { get; } = [];

    [ObservableProperty]
    private ProjectSegmentViewModel _selectedSegment;

    [ObservableProperty]
    private string _filterText = "";

    [ObservableProperty]
    private string _activeCase = "—";

    /// <summary>Casos de carga para escolher o ativo (o das ferramentas de carga e o mostrado nas vistas).</summary>
    public System.Collections.ObjectModel.ObservableCollection<Choice<int>> Cases { get; } = [];

    [ObservableProperty]
    private Choice<int>? _selectedCase;

    partial void OnSelectedCaseChanged(Choice<int>? value) => ActiveCase = value?.Label ?? "—";

    /// <summary>Atualiza a lista de casos, mantendo o escolhido se ele ainda existir.</summary>
    public void SetCases(IEnumerable<(int Key, string Name)> cases)
    {
        var keep = SelectedCase?.Value;
        Cases.Clear();
        foreach (var (key, name) in cases)
            Cases.Add(new Choice<int>(name, key));
        SelectedCase = Cases.FirstOrDefault(c => c.Value == keep) ?? Cases.FirstOrDefault();
    }

    [ObservableProperty]
    private string _activeLabel = "";

    /// <summary>Rodapé do caso ativo: só com as cargas à vista ou na aba Cargas (a janela decide).</summary>
    [ObservableProperty]
    private bool _showActiveCase = true;

    [ObservableProperty]
    private string _filterWatermark = "";

    [ObservableProperty]
    private string _emptyText = "";

    /// <summary>Não há nenhuma linha para mostrar (filtro sem resultado ou segmento vazio).</summary>
    public bool HasNoRows => Sections.Count == 0;

    [RelayCommand]
    private void SelectSegment(ProjectSegmentViewModel segment) => SelectedSegment = segment;

    partial void OnSelectedSegmentChanged(ProjectSegmentViewModel? oldValue, ProjectSegmentViewModel newValue)
    {
        if (oldValue is not null)
            oldValue.IsSelected = false;
        newValue.IsSelected = true;
        Refresh();
    }

    partial void OnFilterTextChanged(string value) => Refresh();

    /// <summary>Atualiza as contagens (chamado ao abrir ou editar um modelo).</summary>
    public void SetSummary(ModelSummary summary)
    {
        _summary = summary;
        Refresh();
    }

    /// <summary>Seções e materiais em uso (com quantas barras) e casos (com quantas cargas), para as linhas filhas.</summary>
    public void SetDetails(IReadOnlyList<(string Name, int Count)> sections, IReadOnlyList<(string Name, int Count)> materials,
        IReadOnlyList<(int Key, string Name, int Loads, string Swatch)> cases)
    {
        _sectionDetails = sections;
        _materialDetails = materials;
        _caseDetails = cases;
        Refresh();
    }

    private ProjectTree _tree = ProjectTree.Empty;

    // Grupos abertos (seções, materiais e casos começam abertos, como antes das setinhas).
    private readonly HashSet<string> _expanded = new(StringComparer.Ordinal) { "sections", "materials", "cases" };

    /// <summary>Grupos de eixos, níveis, nós, barras e apoios, para as setinhas.</summary>
    public void SetTree(ProjectTree tree)
    {
        _tree = tree;
        Refresh();
    }

    /// <summary>Abre ou fecha o grupo da linha.</summary>
    [RelayCommand]
    public void Toggle(ProjectItemViewModel item)
    {
        if (!item.HasChildren)
            return;
        if (!_expanded.Remove(item.Group))
            _expanded.Add(item.Group);
        Refresh();
    }

    public bool IsExpanded(string group) => _expanded.Contains(group);

    private IReadOnlyList<(string Name, int Count)> _sectionDetails = [];
    private IReadOnlyList<(string Name, int Count)> _materialDetails = [];
    private IReadOnlyList<(int Key, string Name, int Loads, string Swatch)> _caseDetails = [];

    /// <summary>Clique numa linha do inspetor, com a chave da linha.</summary>
    public event EventHandler<string>? ItemActivated;

    [RelayCommand]
    private void Activate(ProjectItemViewModel item)
    {
        if (item.IsActionable)
            ItemActivated?.Invoke(this, item.Key);
        else if (item.HasChildren)
            Toggle(item);
    }

    private void Refresh()
    {
        Title = _l["pane.project"];
        ActiveLabel = _l["project.active"];
        FilterWatermark = _l["project.filter"];
        EmptyText = _l["project.empty"];
        foreach (var s in Segments)
            s.Label = _l[s.Key];

        var s0 = _summary;
        string N(int n) => n.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var sections = SelectedSegment.Key switch
        {
            "project.segment.model" => new List<(string, List<ProjectItemViewModel>)>
            {
                ("project.section.references",
                [
                    .. Group("project.item.grid", "grid", N(s0.GridLines), "", "grid", _tree.GridAxes, "grid"),
                    .. Group("project.item.levels", "level", N(s0.Levels), "", "levels", _tree.Levels, "level"),
                ]),
                ("project.section.elements",
                [
                    .. Eye("nodes", Group("project.item.nodes", "node", N(s0.Nodes), "select:nodes", "nodes", _tree.NodeGroups, "node")),
                    .. Eye("members", Group("project.item.members", "beam", N(s0.Members), "select:members", "members", _tree.MemberGroups, "beam")),
                    .. Eye("supports", Group("project.item.supports", "support", N(s0.Supports), "select:supports", "supports", _tree.SupportGroups, "support")),
                    .. Eye("plates", Group("project.item.plates", "slab", N(_tree.Plates.Count), _tree.Plates.Count == 0 ? "" : "select:plates", "plates",
                        _tree.Plates, "slab")),
                    .. Eye("stairs", Group("project.item.stairs", "stairStraight", N(_tree.Stairs.Count), _tree.Stairs.Count == 0 ? "" : "select:stairs", "stairs",
                        _tree.Stairs, "stairStraight")),
                    .. Eye("shells", [Item("project.item.shells", "slab", N(s0.Shells))]),
                    .. Eye("panels", Group("project.item.panels", "loadSurface", N(_tree.Panels.Count), _tree.Panels.Count == 0 ? "" : "select:panels", "panels",
                        _tree.Panels, "loadSurface")),
                    .. Eye("solids", [Item("project.item.solids", "cube", N(s0.Solids))]),
                ]),
                ("project.section.attributes",
                [
                    .. Group("project.item.sections", "section", N(s0.Sections), "", "sections",
                        _sectionDetails.Select(x => (x.Name, x.Count, "select:section:" + x.Name)).ToList(), "beam"),
                    .. Group("project.item.materials", "material", N(s0.Materials), "", "materials",
                        _materialDetails.Select(x => (x.Name, x.Count, "select:material:" + x.Name)).ToList(), "material"),
                    .. Group("project.item.layers", "layers", N(_tree.Layers.Count), _tree.Layers.Count == 0 ? "layers" : "", "layers",
                        _tree.Layers, "layers", _tree.LayerColors),
                ]),
            },
            "project.segment.views" => [("project.section.views",
                [
                    Item("project.item.view3d", "cube", "", "view:3d"),
                    .. Group("project.item.planViews", "plan", N(_tree.PlanViews.Count), "", "planViews", _tree.PlanViews, "plan"),
                    .. Group("project.item.axisViews", "elevation", N(_tree.AxisViews.Count), "", "axisViews", _tree.AxisViews, "elevation"),
                    .. Group("project.item.customViews", "cut", N(_tree.CustomViews.Count), "", "customViews", _tree.CustomViews, "cut"),
                ])],
            "project.segment.loads" => [("project.section.loads",
                [
                    .. Group("project.item.loadCases", "loadCase", N(s0.LoadCases), "tables:cases", "cases",
                        _caseDetails.Select(x => (x.Name, x.Loads, "case:" + N(x.Key))).ToList(), "loadMember", _caseDetails.Select(x => x.Swatch).ToList()),
                    Item("project.item.combinations", "combination", N(s0.Combinations), "tables:combinations"),
                ])],
            "project.segment.groups" => [("project.section.memberGroups",
                _tree.UserMemberGroups.Count == 0
                    ? [Item("project.item.noMemberGroups", "beam", "")]
                    : [.. _tree.UserMemberGroups.Select(g => new ProjectItemViewModel(g.Label, "beam", N(g.Count), 0, g.Key))])],
            _ => [],
        };

        var filter = CommandSearchViewModel.Fold(FilterText.Trim());
        Sections.Clear();
        foreach (var (header, items) in sections)
        {
            // Com filtro, os filhos aparecem mesmo com o grupo fechado (Group já os inclui quando há filtro).
            var visible = filter.Length == 0 ? items : items.Where(i => CommandSearchViewModel.Fold(i.Label).Contains(filter, StringComparison.Ordinal)).ToList();
            if (visible.Count > 0)
                Sections.Add(new ProjectSectionViewModel(_l[header], visible));
        }
        OnPropertyChanged(nameof(HasNoRows));
    }

    private ProjectItemViewModel Item(string key, string icon, string count, string action = "") => new(_l[key], icon, count, 0, action);

    private readonly HashSet<string> _hidden = [];

    /// <summary>Tipos ocultos pelos olhos das linhas de Elementos (só tela).</summary>
    public IReadOnlySet<string> HiddenKinds => _hidden;

    /// <summary>Um olho mudou: a janela aplica <see cref="HiddenKinds"/> às vistas.</summary>
    public event EventHandler? HiddenKindsChanged;

    // Põe o olho na primeira linha (a do tipo); as filhas seguem sem olho.
    private IEnumerable<ProjectItemViewModel> Eye(string kind, IEnumerable<ProjectItemViewModel> rows)
    {
        var first = true;
        foreach (var r in rows)
        {
            if (!first)
            {
                yield return r;
                continue;
            }

            first = false;
            var eye = new ProjectItemViewModel(r.Label, r.Icon, r.Count, r.Level, r.Key, r.Group, r.IsExpanded)
            {
                VisibilityKind = kind,
                IsShown = !_hidden.Contains(kind),
                ShownChanged = SetShown,
            };
            yield return eye;
        }
    }

    private void SetShown(string kind, bool shown)
    {
        if (shown ? _hidden.Remove(kind) : _hidden.Add(kind))
            HiddenKindsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Linha com setinha e, se aberta (ou com filtro), as linhas filhas.</summary>
    private IEnumerable<ProjectItemViewModel> Group(string key, string icon, string count, string action, string group,
        IReadOnlyList<(string Label, int Count, string Key)> children, string childIcon, IReadOnlyList<string>? swatches = null)
    {
        var open = _expanded.Contains(group) || FilterText.Trim().Length > 0;
        yield return new ProjectItemViewModel(_l[key], icon, count, 0, action, children.Count > 0 ? group : "", open);
        if (!open)
            yield break;
        var i = 0;
        foreach (var c in children)
        {
            yield return new ProjectItemViewModel(c.Label, childIcon, c.Count < 0 ? "" : c.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), 1, c.Key)
            {
                Swatch = swatches is not null && i < swatches.Count ? swatches[i] : null,
            };
            i++;
        }
    }
}
