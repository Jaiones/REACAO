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

/// <summary>Linha da lista do painel Projeto.</summary>
public sealed class ProjectItemViewModel(string label, string icon, string count, int level = 0, string key = "")
{
    /// <summary>O que o clique faz (selecionar nós, barras de uma seção, ativar um caso...); vazio = nada.</summary>
    public string Key { get; } = key;

    public bool IsActionable => Key.Length > 0;

    public string Label { get; } = label;

    public string Icon { get; } = icon;

    public string Count { get; } = count;

    public int Level { get; } = level;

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
        _l.LanguageChanged += (_, _) => Refresh();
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
        IReadOnlyList<(int Key, string Name, int Loads)> cases)
    {
        _sectionDetails = sections;
        _materialDetails = materials;
        _caseDetails = cases;
        Refresh();
    }

    private IReadOnlyList<(string Name, int Count)> _sectionDetails = [];
    private IReadOnlyList<(string Name, int Count)> _materialDetails = [];
    private IReadOnlyList<(int Key, string Name, int Loads)> _caseDetails = [];

    /// <summary>Clique numa linha do inspetor, com a chave da linha.</summary>
    public event EventHandler<string>? ItemActivated;

    [RelayCommand]
    private void Activate(ProjectItemViewModel item)
    {
        if (item.IsActionable)
            ItemActivated?.Invoke(this, item.Key);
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
                ("project.section.references", [Item("project.item.grid", "grid", N(s0.GridLines)), Item("project.item.levels", "level", N(s0.Levels))]),
                ("project.section.elements",
                [
                    Item("project.item.nodes", "node", N(s0.Nodes), "select:nodes"),
                    Item("project.item.members", "beam", N(s0.Members), "select:members"),
                    Item("project.item.supports", "support", N(s0.Supports), "select:supports"),
                    Item("project.item.shells", "slab", N(s0.Shells)),
                    Item("project.item.solids", "cube", N(s0.Solids)),
                ]),
                ("project.section.attributes",
                [
                    Item("project.item.sections", "section", N(s0.Sections)),
                    .. _sectionDetails.Select(x => new ProjectItemViewModel(x.Name, "beam", N(x.Count), 1, "select:section:" + x.Name)),
                    Item("project.item.materials", "material", N(s0.Materials)),
                    .. _materialDetails.Select(x => new ProjectItemViewModel(x.Name, "material", N(x.Count), 1, "select:material:" + x.Name)),
                ]),
            },
            "project.segment.views" => [("project.section.views", [Item("project.item.view3d", "cube", "")])],
            "project.segment.loads" => [("project.section.loads",
                [
                    Item("project.item.loadCases", "loadCase", N(s0.LoadCases), "tables:cases"),
                    .. _caseDetails.Select(x => new ProjectItemViewModel(x.Name, "loadMember", N(x.Loads), 1, "case:" + N(x.Key))),
                    Item("project.item.combinations", "combination", N(s0.Combinations), "tables:combinations"),
                ])],
            _ => [],
        };

        var filter = CommandSearchViewModel.Fold(FilterText.Trim());
        Sections.Clear();
        foreach (var (header, items) in sections)
        {
            var visible = filter.Length == 0 ? items : items.Where(i => CommandSearchViewModel.Fold(i.Label).Contains(filter, StringComparison.Ordinal)).ToList();
            if (visible.Count > 0)
                Sections.Add(new ProjectSectionViewModel(_l[header], visible));
        }
        OnPropertyChanged(nameof(HasNoRows));
    }

    private ProjectItemViewModel Item(string key, string icon, string count, string action = "") => new(_l[key], icon, count, 0, action);
}
