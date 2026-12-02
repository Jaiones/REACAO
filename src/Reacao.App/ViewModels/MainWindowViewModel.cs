using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Controls;
using Reacao.App.Commands;
using Reacao.App.Docking;
using Reacao.App.Localization;
using Reacao.App.Settings;
using Reacao.App.Themes;
using Reacao.App.ViewModels.Panes;

namespace Reacao.App.ViewModels;

/// <summary>
/// Janela principal: barra de título, faixa, painéis acopláveis e barra de status (roteiro v0.2, item 1).
/// </summary>
public sealed partial class MainWindowViewModel : ObservableObject, IShellActions
{
    private readonly Localizer _l;
    private readonly UserSettingsStore _store;
    private readonly IThemeHost _themeHost;
    private UserSettings _settings;

    public MainWindowViewModel(Localizer localizer, UserSettingsStore store, IThemeHost themeHost)
    {
        _l = localizer;
        _store = store;
        _themeHost = themeHost;
        _settings = store.Load();

        _l.SetLanguage(_settings.Language);
        _themeHost.Apply(_settings.Theme);

        Registry = BuiltInCommands.Create(this);
        Ribbon = new RibbonViewModel(Registry, _l, _settings.ShowFutureFeatures);
        Search = new CommandSearchViewModel(Registry, _l);
        StatusBar = new StatusBarViewModel(_l);

        Dock = new ReacaoDockFactory(new ProjectPaneViewModel(_l), new PropertiesPaneViewModel(_l), new ViewDocumentViewModel(_l, ViewKind.ThreeD));
        Layout = Dock.CreateLayout();
        Dock.InitLayout(Layout);

        RefreshTexts();
        _l.LanguageChanged += (_, _) => RefreshTexts();
    }

    public CommandRegistry Registry { get; }

    public RibbonViewModel Ribbon { get; }

    public CommandSearchViewModel Search { get; }

    public StatusBarViewModel StatusBar { get; }

    public ReacaoDockFactory Dock { get; }

    public IRootDock Layout { get; }

    /// <summary>Versão mostrada ao lado do nome.</summary>
    public string Version => "v" + CommandRegistry.CurrentVersion;

    public AppTheme Theme => _settings.Theme;

    public bool IsDark => _settings.Theme == AppTheme.Dark;

    public bool ShowFutureFeatures => _settings.ShowFutureFeatures;

    [ObservableProperty]
    private string _projectName = "";

    [ObservableProperty]
    private ResultsState _results = ResultsState.None;

    [ObservableProperty]
    private string _resultsText = "";

    [ObservableProperty]
    private string _themeLabel = "";

    [ObservableProperty]
    private string _searchWatermark = "";

    partial void OnResultsChanged(ResultsState value) => RefreshTexts();

    // Ações dos comandos prontos (IShellActions)

    public void ToggleTheme()
    {
        Update(_settings with { Theme = IsDark ? AppTheme.Light : AppTheme.Dark });
        _themeHost.Apply(_settings.Theme);
        OnPropertyChanged(nameof(Theme));
        OnPropertyChanged(nameof(IsDark));
        RefreshTexts();
    }

    public void ToggleLanguage()
    {
        _l.NextLanguage();
        Update(_settings with { Language = _l.Language });
    }

    public void ToggleFutureFeatures()
    {
        Update(_settings with { ShowFutureFeatures = !_settings.ShowFutureFeatures });
        Ribbon.ShowFuture = _settings.ShowFutureFeatures;
        OnPropertyChanged(nameof(ShowFutureFeatures));
    }

    [RelayCommand]
    private void RunCommand(string id) => Registry.Run(id);

    [RelayCommand]
    private void ToggleStatus(string key) => StatusBar.Toggle(key);

    private void Update(UserSettings settings)
    {
        _settings = settings;
        try
        {
            _store.Save(settings);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Preferência não gravada não impede o uso; vale só para esta sessão.
        }
    }

    private void RefreshTexts()
    {
        ProjectName = _l["title.untitled"];
        ResultsText = _l["results." + Results.ToString().ToLowerInvariant()];
        ThemeLabel = _l[IsDark ? "status.theme.dark" : "status.theme.light"];
        SearchWatermark = _l["title.search"];
    }
}
