using System.Globalization;
using Reacao.OpenSees;
using Reacao.Editor.Results;
using Reacao.Editor.Catalog;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Controls;
using Reacao.App.Commands;
using Reacao.App.Docking;
using Reacao.App.Localization;
using Reacao.App.Services;
using Reacao.App.Settings;
using Reacao.App.Themes;
using Reacao.App.ViewModels.Panes;
using Reacao.Editor.Assistant;
using Reacao.Editor.Editing;
using Reacao.Editor.Session;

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

    /// <param name="profiles">Perfis do usuário desta sessão; o programa passa o registro compartilhado
    /// (<see cref="UserProfileRegistry.Shared"/>), os testes um próprio.</param>
    public MainWindowViewModel(Localizer localizer, UserSettingsStore store, IThemeHost themeHost, UserProfileRegistry? profiles = null)
    {
        _l = localizer;
        _store = store;
        _themeHost = themeHost;
        _settings = store.Load();
        ProfileStore = UserProfileStore.Beside(store);
        UserProfileRegistry = profiles ?? new UserProfileRegistry();
        var (userProfiles, profileError) = ProfileStore.Load();
        UserProfileRegistry.Set(userProfiles);

        _l.SetLanguage(_settings.Language);
        _themeHost.Apply(_settings.Theme);
        Reacao.App.Views.Controls.GpuView.Allowed = _settings.UseOpenGl;

        Registry = BuiltInCommands.Create(this);
        Ribbon = new RibbonViewModel(Registry, _l, _settings.ShowFutureFeatures);
        Search = new CommandSearchViewModel(Registry, _l);
        StatusBar = new StatusBarViewModel(_l);

        Display = new ViewDisplaySettings();
        Interaction = new InteractionState();
        Interaction.PropertyChanged += (_, e) => OnInteractionChanged(e.PropertyName);
        foreach (var t in StatusBar.Toggles)
            t.PropertyChanged += (_, _) => SyncDisplay();
        SyncDisplay();

        ResultsView = new ResultsDisplay(_l);
        var view3d = new ViewDocumentViewModel(_l, ViewKind.ThreeD, Display, interaction: Interaction, results: ResultsView);
        Dock = new ReacaoDockFactory(new ProjectPaneViewModel(_l), new PropertiesPaneViewModel(_l, Interaction), view3d,
            new MessagesPaneViewModel(_l));
        Dock.Messages!.EntitiesActivated += (_, row) => ShowMessageEntities(row);
        Layout = Dock.CreateLayout();
        Dock.InitLayout(Layout);
        Register(view3d);
        ActiveView = view3d;
        Dock.ActiveDockableChanged += (_, e) => OnDockableActivated(e.Dockable);
        Dock.FocusedDockableChanged += (_, e) => OnDockableActivated(e.Dockable);
        Dock.DockableClosed += (_, e) => OnDockableClosed(e.Dockable);

        Session = new DocumentSession { Profiles = UserProfileRegistry };
        Tools = new ToolRunner(Session, Interaction, new ToolOptions { UserProfiles = UserProfileRegistry }, _l, () => ActiveCaseKey);
        UserProfileRegistry.Changed += (_, _) => Tools.Options.Refresh(Session.Document, _l);
        Tools.ViewPlanePicked += OpenPlaneView;
        Tools.UnderlayPointsPicked += (tool, p) => Underlays?.PointsPicked(tool, p);
        Dock.Properties.SaveView = SaveActiveView;
        Dock.Properties.DeleteView = DeleteActiveView;
        Dock.Properties.SetCutDepth = SetActiveCutDepth;
        Dock.Properties.FlipCut = FlipActiveCut;
        Dock.View3D.OpenSection = OpenSavedView;
        Tools.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ToolRunner.Message))
                Message = Tools.Message;
        };
        Dock.Project.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ProjectPaneViewModel.SelectedCase))
            {
                Display.ActiveCaseKey = ActiveCaseKey;
                Tables?.Refresh(Session.Document, ActiveCaseKey);
                SyncCaseColor();
            }
        };
        Dock.Project.ItemActivated += (_, key) => ActivateProjectItem(key);
        Dock.Project.HiddenKindsChanged += (_, _) => Display.HiddenKinds = new HashSet<string>(Dock.Project.HiddenKinds);
        Ribbon.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(RibbonViewModel.SelectedTab))
                SyncActiveCase();
        };
        Display.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ViewDisplaySettings.ShowLoads))
                SyncActiveCase();
        };
        SyncActiveCase();
        Dock.Properties.Tools = Tools;
        Interaction.DynamicInput = new DynamicInputViewModel(_l, Interaction, () => (ActiveView ?? _views.FirstOrDefault())?.WorkPlane,
            (p, plane) => Tools.Point(p, plane), m => Message = m) { Units = () => Units };
        // Duplo clique numa barra com resultado na tela abre a folha da barra.
        Interaction.OpenMember = id =>
        {
            if (HasResults)
                Track(OpenMemberSheetAsync(id));
        };
        Interaction.OpenPlate = id =>
        {
            if (HasResults)
                Track(OpenSlabSheetAsync(id));
        };
        Dock.Properties.Execute = edit => Session.History.Execute(edit);
        Dock.Properties.ActiveCaseKey = () => ActiveCaseKey;
        Dock.Properties.OpenMemberDesign = OpenMemberDesign;
        Dock.Properties.OpenBehaviorHelp = OpenBehaviorHelp;
        // O 3D de partida nasce no leiaute da doca, fora do NewView: sem isto a barra da vista ficava vazia (tela de 07/12).
        Dock.View3D.ViewBar = Dock.Properties;
        Dock.Project.RenameView = RenameSavedView;
        Dock.Project.CopyView = CopySavedView;
        Dock.Project.DeleteView = DeleteSavedView;
        // Seção composta atual: a janela reabre na disposição gravada (formato 11); o perfil deitado, com Deitado marcado.
        Dock.Properties.PickSection = current => Session.Document.Members.Values.Select(m => m.Section).FirstOrDefault(s => s.Name == current) is { } now
            ? Dialogs.PickSectionAsync(current, now.Profile, now.AxisOnLocalY == Reacao.Core.Model.SectionAxis.Y)
            : Dialogs.PickSectionAsync(current);
        Session.Replacing += (_, _) =>
        {
            CancelAnalysis(); // o cálculo em andamento é do projeto que sai
            ForgetResults();
        };
        Session.Changed += (_, _) => OnSessionChanged();
        Assistant = new AssistantInbox(Session);
        // Received chega na thread do canal: a tela trata na sua.
        Assistant.Received += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(OnProposalReceived);

        RefreshTexts();
        _l.LanguageChanged += (_, _) => RefreshTexts();
        OnSessionChanged();
        if (profileError is not null)
            Message = _l.Format("userProfiles.loadFailed", profileError);
        ApplyUnits();
    }

    /// <summary>Arquivo dos perfis do usuário (ao lado das preferências).</summary>
    public UserProfileStore ProfileStore { get; }

    /// <summary>Perfis do usuário em uso (biblioteca da escolha de seção e desenho em perfil real).</summary>
    public UserProfileRegistry UserProfileRegistry { get; }

    /// <summary>Cadastro de perfis do usuário, dentro da Biblioteca de perfis da Configuração.</summary>
    public UserProfilesViewModel? UserProfiles => Criteria?.UserProfiles;

    /// <summary>Abre a Biblioteca de perfis na aba dos perfis do usuário.</summary>
    public void OpenUserProfiles()
    {
        OpenCriteria(CriteriaSection.Library);
        Criteria!.LibraryPage = 1;
    }

    /// <summary>Projeto aberto: documento, histórico e arquivo (Reacao.Editor).</summary>
    public DocumentSession Session { get; }

    /// <summary>Diálogos (a janela troca pelos de verdade; nos testes, por dublês).</summary>
    public IDialogs Dialogs { get; set; } = NullDialogs.Instance;

    /// <summary>Seleção de arquivos (a janela troca pela de verdade; nos testes, por dublês).</summary>
    public IFileDialogs Files { get; set; } = NullDialogs.Instance;

    /// <summary>Última operação assíncrona disparada por um comando (para os testes aguardarem).</summary>
    public Task LastOperation { get; private set; } = Task.CompletedTask;

    /// <summary>O projeto tem alterações não salvas.</summary>
    public bool IsDirty => Session.IsDirty;

    /// <summary>Título da janela do sistema.</summary>
    public string WindowTitle => $"{ProjectName}{(IsDirty ? " •" : "")} — Reação";

    public CommandRegistry Registry { get; }

    public RibbonViewModel Ribbon { get; }

    public CommandSearchViewModel Search { get; }

    public StatusBarViewModel StatusBar { get; }

    public ReacaoDockFactory Dock { get; }

    public IRootDock Layout { get; }

    /// <summary>O que as vistas mostram (ligado aos botões da barra de status).</summary>
    public ViewDisplaySettings Display { get; }

    /// <summary>Seleção, ferramenta e atração, comuns a todas as vistas.</summary>
    public InteractionState Interaction { get; }

    /// <summary>Texto da caixa de coordenadas da barra de status.</summary>
    [ObservableProperty]
    private string _coordinateText = "";

    partial void OnCoordinateTextChanged(string value) => Interaction.Typed = value;

    /// <summary>Texto que, digitado sobre a vista, começa uma coordenada ou um comprimento (números e separadores).</summary>
    public static bool IsCoordinateText(string t, bool first) =>
        t.All(c => char.IsAsciiDigit(c) || c is '.' or ',' or '-' or '@' or ';' or '<' || (c == ' ' && !first));

    /// <summary>Mensagem curta da última ação (erro de coordenada, nó repetido...).</summary>
    [ObservableProperty]
    private string _message = "";

    /// <summary>A caixa de coordenadas aparece com a entrada dinâmica ligada ou com uma ferramenta de desenho ativa.</summary>
    public bool ShowCoordinateBox => Interaction.IsPointTool || StatusBar.Toggles.First(t => t.Key == "status.dynamicInput").IsOn;

    /// <summary>Vistas abertas.</summary>
    public IReadOnlyList<ViewDocumentViewModel> Views => _views;

    private readonly List<ViewDocumentViewModel> _views = [];

    /// <summary>Vista ativa (a última que recebeu o foco).</summary>
    [ObservableProperty]
    private ViewDocumentViewModel? _activeView;

    /// <summary>Próxima troca de documento é um projeto novo ou aberto: as vistas reenquadram.</summary>
    private bool _refitViews = true;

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
    private string _searchWatermark = "";

    partial void OnResultsChanged(ResultsState value)
    {
        RefreshTexts();
        ProjectSteps?.Refresh();
    }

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

    private void Track(Task task) => LastOperation = task;

    private void OnSessionChanged()
    {
        var d = Session.Document;
        // Fundação ou ligação gravada não invalida os esforços: as telas de verificação só refazem a linha de cobertura.
        if ((MemberChecks ?? ConcreteChecks) is not null && CurrentResults(x => x with { Connections = [], Foundations = [], StripFootings = [] }) is { HasResults: true } current)
            foreach (var checks in new[] { MemberChecks, ConcreteChecks })
                checks?.RefreshCoverage(current, (d.Foundations, d.StripFootings, d.Connections), () => Reacao.Editor.Document.ModelBridge.ToModel(d));
        Dock.Project.SetSummary(new ModelSummary(d.Nodes.Count, d.Members.Count, d.Supports.Count, d.Shells.Count, d.Solids.Count,
            d.SectionsInUse.Count, d.MaterialsInUse.Count, d.LoadCases.Count, d.Combinations.Count, d.GridAxes.Count, d.Levels.Count));
        Dock.Project.SetCases(d.LoadCases.Select(c => (c.Key, c.Name)));
        Dock.Project.SetDetails(
            d.Members.Values.GroupBy(m => m.Section.Name).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => (g.Key, g.Count())).ToList(),
            d.Members.Values.GroupBy(m => m.Material.Name).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => (g.Key, g.Count())).ToList(),
            d.LoadCases.Select((c, i) => (c.Key, c.Name, c.Loads.Count, CasePalette.Hex(c, i))).ToList());
        Dock.Project.SetTree(BuildTree(d));
        UpdateActiveViewPanel();
        Display.ActiveCaseKey = ActiveCaseKey;
        SyncCaseColor();
        var refit = _refitViews;
        _refitViews = false;
        foreach (var v in _views)
            v.SetDocument(d, refit);
        Tables?.Refresh(d, ActiveCaseKey);
        Criteria?.Refresh(d);
        LoadCases?.Refresh(d);
        LoadLibrary?.Refresh();
        AxesPane?.Refresh(d);
        if (refit)
            LevelsPane?.ForgetOpened();
        LevelsPane?.Refresh(d);
        Stories?.Refresh(d);
        Layers?.Refresh(d);
        Underlays?.Refresh(d);
        // A máscara vem do arquivo (formato 10): aparece mesmo sem o painel aberto.
        Display.Underlay = d.Underlays.Count == 0 ? Reacao.Editor.Scene.UnderlayGeometry.Empty : UnderlayLibrary.Geometry(d);
        MemberDesign?.Refresh(d, Interaction?.Selection ?? SelectionSet.Empty);
        Wind?.Refresh(d);
        Seismic?.Refresh(d);
        Releases?.Refresh(d, Interaction?.Selection ?? SelectionSet.Empty);
        _engines?.Sync(d.Analysis.Engine);
        if (ResultsView is not null)
        {
            UpdateResultsState();
            Ribbon.RefreshState();
        }
        if (Interaction is not null)
        {
            var pruned = refit ? SelectionSet.Empty : Interaction.Selection.Prune(d);
            if (!ReferenceEquals(pruned, Interaction.Selection))
                Interaction.Selection = pruned;
            else
                Dock.Properties.Show(Interaction.Selection, d);
            if (refit)
            {
                Interaction.Tool = ToolMode.Select;
                Tools.Options.Reset();
                OpenSavedViews(d);
            }

            Tools.Options.Refresh(d, _l);
        }
        Ribbon.RefreshState();
        RefreshTexts();
    }

    private void RefreshTexts()
    {
        ProjectName = Session?.FileName ?? ExampleName ?? _l["title.untitled"];
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(WindowTitle));
        ResultsText = _l["results." + Results.ToString().ToLowerInvariant()];
        SearchWatermark = _l["title.search"];
    }
}
