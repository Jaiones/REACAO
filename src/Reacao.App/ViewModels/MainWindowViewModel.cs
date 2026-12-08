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
        Dock.Messages!.EntitiesActivated += (_, entities) => SelectEntities(entities);
        Layout = Dock.CreateLayout();
        Dock.InitLayout(Layout);
        Register(view3d);
        ActiveView = view3d;
        Dock.ActiveDockableChanged += (_, e) => OnDockableActivated(e.Dockable);
        Dock.FocusedDockableChanged += (_, e) => OnDockableActivated(e.Dockable);
        Dock.DockableClosed += (_, e) => OnDockableClosed(e.Dockable);

        Session = new DocumentSession();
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
        Dock.Properties.Tools = Tools;
        Interaction.DynamicInput = new DynamicInputViewModel(_l, Interaction, () => (ActiveView ?? _views.FirstOrDefault())?.WorkPlane,
            (p, plane) => Tools.Point(p, plane), m => Message = m) { Units = () => Units };
        Dock.Properties.Execute = edit => Session.History.Execute(edit);
        Dock.Properties.ActiveCaseKey = () => ActiveCaseKey;
        Dock.Properties.OpenMemberDesign = OpenMemberDesign;
        Dock.Properties.OpenBehaviorHelp = OpenBehaviorHelp;
        // O 3D de partida nasce no leiaute da doca, fora do NewView: sem isto a barra da vista ficava vazia (tela de 07/12).
        Dock.View3D.ViewBar = Dock.Properties;
        Dock.Project.RenameView = RenameSavedView;
        Dock.Project.CopyView = CopySavedView;
        Dock.Project.DeleteView = DeleteSavedView;
        // Seção composta atual: a janela reabre na disposição gravada (formato 11).
        Dock.Properties.PickSection = current => Dialogs.PickSectionAsync(current,
            Session.Document.Members.Values.Select(m => m.Section).FirstOrDefault(s => s.Name == current)?.Profile);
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

    // Arquivo

    public void NewProject() => Track(NewProjectAsync());

    public void OpenProject() => Track(OpenProjectAsync());

    public void OpenExample() => Track(OpenExampleAsync());

    public void SaveProject() => Track(SaveProjectAsync(saveAs: false));

    public void SaveProjectAs() => Track(SaveProjectAsync(saveAs: true));

    public async Task NewProjectAsync()
    {
        if (!await ConfirmDiscardAsync())
            return;
        ExampleName = null;
        _refitViews = true;
        Session.New();
    }

    /// <summary>Abre um arquivo; sem caminho, pergunta qual.</summary>
    public async Task OpenProjectAsync(string? path = null)
    {
        if (!await ConfirmDiscardAsync())
            return;
        path ??= await Files.PickOpenAsync();
        if (path is null)
            return;
        try
        {
            _refitViews = true;
            Session.Open(path);
            ExampleName = null;
            RefreshTexts();
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            await Dialogs.ShowErrorAsync(_l["dialog.openError.title"], e.Message);
        }
    }

    /// <summary>Abre o galpão de exemplo embutido, como projeto ainda não salvo.</summary>
    public async Task OpenExampleAsync()
    {
        if (!await ConfirmDiscardAsync())
            return;
        ExampleName = _l["example.galpao"];
        _refitViews = true;
        Session.OpenJson(Examples.Read("galpao-20x18.reacao"));
    }

    /// <summary>Salva; devolve falso se o usuário cancelou ou se a gravação falhou.</summary>
    public async Task<bool> SaveProjectAsync(bool saveAs)
    {
        string? path = null;
        if (saveAs || Session.FilePath is null)
        {
            path = await Files.PickSaveAsync(Session.FileName ?? ExampleName ?? _l["title.untitled"]);
            if (path is null)
                return false;
        }

        try
        {
            Session.Save(path);
            ExampleName = null;
            RefreshTexts();
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            await Dialogs.ShowErrorAsync(_l["dialog.saveError.title"], e.Message);
            return false;
        }
    }

    /// <summary>
    /// Antes de trocar ou fechar o projeto: se há alterações, pergunta se salva. Devolve falso se o usuário cancelou.
    /// </summary>
    public async Task<bool> ConfirmDiscardAsync()
    {
        if (!Session.IsDirty)
            return true;
        return await Dialogs.AskSaveChangesAsync(ProjectName) switch
        {
            SaveChoice.Save => await SaveProjectAsync(saveAs: false),
            SaveChoice.Discard => true,
            _ => false,
        };
    }

    // Desfazer e refazer

    public void Undo() => Session.History.Undo();

    public void Redo() => Session.History.Redo();

    public bool CanUndo => Session.History.CanUndo;

    public bool CanRedo => Session.History.CanRedo;

    public string? UndoDetail => Session.History.UndoCommand is { } c ? _l.Format("undo.detail", Describe(c)) : null;

    public string? RedoDetail => Session.History.RedoCommand is { } c ? _l.Format("redo.detail", Describe(c)) : null;

    /// <summary>Nome traduzido de uma edição, com os argumentos.</summary>
    public string Describe(EditCommand command)
    {
        var name = _l.Format(command.NameKey, command.Args);
        return command.Actor.IsAssistant ? _l.Format("undo.byAssistant", name, command.Actor.Client) : name;
    }

    // Assistente (issue #89, ADR 0091)

    /// <summary>Caixa de propostas do assistente: guarda as pendentes até a tela aprovar ou recusar.</summary>
    public AssistantInbox Assistant { get; }

    /// <summary>Painel de propostas (criado na primeira proposta ou quando pedido).</summary>
    public AssistantProposalsViewModel? Proposals { get; private set; }

    private AssistantChannelHost? _channel;

    public void OpenProposals()
    {
        Proposals ??= new AssistantProposalsViewModel(_l, Assistant, m => Message = m);
        Proposals.Refresh();
        Dock.AddDocument(Proposals);
    }

    private void OnProposalReceived()
    {
        OpenProposals();
        Message = _l["assistant.received"];
    }

    /// <summary>Abre o canal com o servidor MCP. Se outro App já ocupa o canal, segue sem ele, com aviso na barra de status.</summary>
    public async Task StartAssistantChannelAsync(string? pipeName = null)
    {
        _channel = new AssistantChannelHost(Assistant, Session, pipeName);
        // shortcut: o host só preenche Error na thread do canal, logo após abrir; espera até 1 s. Trocar por um evento do host se ele ganhar um.
        for (var i = 0; i < 20 && _channel.Error is null; i++)
            await Task.Delay(50);
        if (_channel.Error is { } error)
        {
            // Um canal por usuário (ADR 0091): diz qual janela atende, para o usuário saber que modelo o assistente vê.
            var serving = await AssistantChannel.SendAsync(new ChannelRequest("janela"), pipeName);
            Message = serving is { Ok: true }
                ? _l.Format("assistant.channelServedBy", serving.Arquivo is { } file ? Path.GetFileName(file) : _l["assistant.unsavedModel"])
                : _l.Format("assistant.channelBusy", error);
        }
    }

    /// <summary>Erro do canal (outro App já o ocupa), ou nulo.</summary>
    public string? AssistantChannelError => _channel?.Error;

    public async Task StopAssistantChannelAsync()
    {
        if (_channel is not null)
            await _channel.DisposeAsync();
        _channel = null;
    }

    /// <summary>Nome do exemplo aberto (enquanto não for salvo com outro nome).</summary>
    public string? ExampleName { get; private set; }

    // Vistas

    public void OpenView(ViewKind kind)
    {
        var view = NewView(kind);
        Dock.AddView(view, ActiveView);
        ActiveView = view;
    }

    /// <summary>Nova vista 3D só dos elementos selecionados (CYPE 3D, "3D de uma seleção"), ADR 0038.</summary>
    public void OpenSelectionView()
    {
        if (Interaction.Selection.IsEmpty)
        {
            Message = _l["view.selection.empty"];
            return;
        }

        var view = NewView(ViewKind.ThreeD);
        var name = ViewEdits.NextName(Session.Document, _l["view.selection.prefix"]);
        view.Isolate(Interaction.Selection, name);
        Dock.AddView(view, ActiveView);
        ActiveView = view;
        SaveView(view, name);
    }

    /// <summary>
    /// Pontos dados na ferramenta de corte (a linha desenhada na planta) ou de plano por três pontos: abre a vista 2D e
    /// a guarda no arquivo com um nome livre, com desfazer (formato 9, ADR 0039).
    /// </summary>
    private void OpenPlaneView(ToolMode tool, Reacao.Editor.Scene.Vec3[] p)
    {
        var view = NewView(ViewKind.Section);
        var name = ViewEdits.NextName(Session.Document, _l[tool == ToolMode.ViewSection ? "view.cut.prefix" : "view.plane.prefix"]);
        if (tool == ToolMode.ViewSection)
        {
            // O terceiro ponto diz o lado e a profundidade; do outro lado, a linha é invertida (olha-se para a esquerda).
            var (a, b) = (p[0], p[1]);
            var mark = new Reacao.Editor.Scene.SectionMark(name, a, b, 0);
            var side = Reacao.Editor.Scene.Vec3.Dot(p[2] - a, mark.Look);
            if (side < 0)
                (a, b) = (b, a);
            view.UseCutLine(a, b, name);
            view.SetCutDepth(Math.Abs(side));
        }
        else
            view.UsePoints(p[0], p[1], p[2], name);
        Dock.AddView(view, ActiveView);
        ActiveView = view;
        SaveView(view, name);
    }

    /// <summary>Guarda a aba como vista com o nome dado (troca a de mesmo nome; renomeia se a aba já tinha outro).</summary>
    private string? SaveView(ViewDocumentViewModel view, string name)
    {
        var d = Session.Document;
        var target = name.Trim();
        var old = view.SavedName is { } s && ViewEdits.Find(d, s) is not null ? s : null;
        if (ViewEdits.NameProblem(d, target, old) is { } problem)
            return problem;
        var save = ViewEdits.Save(view.ToModelView(target));
        var edit = old is null || string.Equals(old, target, StringComparison.Ordinal)
            ? save
            : new Reacao.Editor.Editing.EditCommand("edit.saveView", x => save.Apply(ViewEdits.Rename(old, target).Apply(x)), target);
        if (!Session.History.Execute(edit))
            return "views.error.invalid";
        view.Link(target);
        Dock.Project.SetTree(BuildTree(Session.Document));
        UpdateActiveViewPanel();
        return null;
    }

    /// <summary>Salva a vista ativa (barra de propriedades sem seleção ou aba Vista): nome digitado ou o da aba.</summary>
    public string? SaveActiveView(string? name = null)
    {
        if (ActiveView is not { } v)
            return "views.error.noView";
        var target = string.IsNullOrWhiteSpace(name) ? v.SavedName ?? ViewEdits.NextName(Session.Document, v.Title) : name;
        return SaveView(v, target);
    }

    /// <summary>Apaga do arquivo a vista guardada da aba ativa (a aba continua aberta, sem nome guardado).</summary>
    public void DeleteActiveView()
    {
        if (ActiveView is not { SavedName: { } name } v)
            return;
        Session.History.Execute(ViewEdits.Delete(name));
        v.Link(null);
        Dock.Project.SetTree(BuildTree(Session.Document));
        UpdateActiveViewPanel();
    }

    /// <summary>Renomeia a vista guardada pela lista do Projeto (botão direito); a aba aberta acompanha.</summary>
    private string? RenameSavedView(string name, string newName)
    {
        if (string.IsNullOrWhiteSpace(newName))
            return "views.error.empty";
        try
        {
            if (!Session.History.Execute(ViewEdits.Rename(name, newName)))
                return "views.error.invalid";
        }
        catch (InvalidOperationException e)
        {
            return e.Message;
        }

        foreach (var v in _views.Where(v => string.Equals(v.SavedName, name, StringComparison.OrdinalIgnoreCase)))
            v.Link(newName.Trim());
        Dock.Project.SetTree(BuildTree(Session.Document));
        UpdateActiveViewPanel();
        return null;
    }

    /// <summary>Copia a vista guardada com o próximo nome livre ("Corte 1 (2)").</summary>
    private void CopySavedView(string name)
    {
        if (ViewEdits.Find(Session.Document, name) is not { } view)
            return;
        Session.History.Execute(ViewEdits.Save(view with { Name = ViewEdits.NextName(Session.Document, name) }));
        Dock.Project.SetTree(BuildTree(Session.Document));
    }

    /// <summary>Apaga a vista guardada; a aba aberta continua, sem nome guardado.</summary>
    private void DeleteSavedView(string name)
    {
        Session.History.Execute(ViewEdits.Delete(name));
        foreach (var v in _views.Where(v => string.Equals(v.SavedName, name, StringComparison.OrdinalIgnoreCase)))
            v.Link(null);
        Dock.Project.SetTree(BuildTree(Session.Document));
        UpdateActiveViewPanel();
    }

    /// <summary>Abre (ou traz para a frente) a aba da vista guardada com esse nome.</summary>
    private void OpenSavedView(string name)
    {
        if (ViewEdits.Find(Session.Document, name) is not { } saved)
            return;
        var view = _views.FirstOrDefault(v => string.Equals(v.SavedName, saved.Name, StringComparison.OrdinalIgnoreCase));
        if (view is null)
        {
            view = NewView(saved.Kind switch
            {
                Reacao.Core.Model.ModelViewKind.Plan => ViewKind.Plan,
                Reacao.Core.Model.ModelViewKind.Elevation => ViewKind.Elevation,
                Reacao.Core.Model.ModelViewKind.ThreeD => ViewKind.ThreeD,
                _ => ViewKind.Section,
            });
            view.Apply(saved);
            Dock.AddView(view, ActiveView);
        }

        Dock.ActivateView(view);
        ActiveView = view;
    }

    /// <summary>
    /// Projeto aberto ou novo: as abas do projeto anterior fecham e as vistas salvas no arquivo abrem
    /// sozinhas (formato 9, ADR 0039); o 3D fica na frente.
    /// </summary>
    private void OpenSavedViews(Reacao.Editor.Document.ModelDocument d)
    {
        // As abas do projeto anterior fecham (o 3D fica): a tela volta ao que o arquivo guardou.
        foreach (var v in _views.Where(v => !ReferenceEquals(v, Dock.View3D)).ToList())
        {
            Dock.RemoveDockable(v, collapse: false);
            _views.Remove(v);
        }
        foreach (var saved in d.Views)
            OpenSavedView(saved.Name);
        Dock.ActivateView(Dock.View3D);
        ActiveView = Dock.View3D;
        UpdateActiveViewPanel(); // o 3D pode já ser a ativa: a barra da vista não pode ficar com a da última aberta
    }

    /// <summary>Inverte o sentido do corte da vista ativa e, se ela está guardada, guarda de novo.</summary>
    public void FlipActiveCut()
    {
        if (ActiveView is not { } v || v.CutDepth is null)
            return;
        v.FlipCut();
        if (v.SavedName is { } name && ViewEdits.Find(Session.Document, name) is not null)
            SaveView(v, name);
    }

    /// <summary>Profundidade do corte por linha da vista ativa (m); ignora outras vistas.</summary>
    public void SetActiveCutDepth(double depth) => ActiveView?.SetCutDepth(depth);

    private void UpdateActiveViewPanel()
    {
        var saved = ActiveView?.SavedName is { } n && ViewEdits.Find(Session.Document, n) is not null;
        Dock.Properties.SetActiveView(ActiveView?.Title, saved, ActiveView?.CutDepth, ActiveView?.IsCutByLine == true);
    }

    /// <summary>Abre (ou traz para a frente) a planta, elevação ou corte no plano dado.</summary>
    private void ShowViewAt(ViewKind kind, double value)
    {
        var view = _views.FirstOrDefault(v => v.Kind == kind && v.CustomPlane is null && v.SelectedPlane?.Value is { } x && Math.Abs(x - value) < 1e-3);
        if (view is null)
        {
            view = NewView(kind);
            view.SelectedPlane = view.Planes.FirstOrDefault(p => p.Value is { } x && Math.Abs(x - value) < 1e-3) ?? view.SelectedPlane;
            Dock.AddView(view, ActiveView);
        }

        Dock.ActivateView(view);
        ActiveView = view;
    }

    public void SplitViews()
    {
        var beside = ActiveView ?? Dock.View3D;
        var view = NewView(beside.Kind == ViewKind.ThreeD ? ViewKind.Plan : ViewKind.ThreeD);
        Dock.SplitRight(view, beside);
        ActiveView = view;
    }

    public void ZoomFit() => ActiveView?.FitAll();

    /// <summary>
    /// Clique numa linha do painel Projeto (inspetor do modelo): seleciona os elementos, ativa o caso ou abre a tabela.
    /// </summary>
    public void ActivateProjectItem(string key)
    {
        var d = Session.Document;
        if (key.StartsWith("case:", StringComparison.Ordinal) && int.TryParse(key[5..], out var caseKey))
        {
            Dock.Project.SelectedCase = Dock.Project.Cases.FirstOrDefault(c => c.Value == caseKey) ?? Dock.Project.SelectedCase;
            return;
        }

        if (key.StartsWith("view:", StringComparison.Ordinal))
        {
            var parts = key.Split(':', 3);
            double At() => double.Parse(parts[2], CultureInfo.InvariantCulture);
            switch (parts[1])
            {
                case "3d":
                    Dock.ActivateView(Dock.View3D);
                    ActiveView = Dock.View3D;
                    break;
                case "plan":
                    ShowViewAt(ViewKind.Plan, At());
                    break;
                case "elev":
                    ShowViewAt(ViewKind.Elevation, At());
                    break;
                case "sect":
                    ShowViewAt(ViewKind.Section, At());
                    break;
                case "saved":
                    OpenSavedView(parts[2]);
                    break;
            }

            return;
        }

        switch (key)
        {
            case "tables:cases":
                OpenTables(TableTab.Cases);
                return;
            case "tables:combinations":
                OpenTables(TableTab.Combinations);
                return;
            case "layers":
                OpenLayers();
                return;
        }

        Interaction.Tool = ToolMode.Select;
        Interaction.Selection = key switch
        {
            "select:nodes" => SelectionSet.Of(nodes: d.Nodes.Keys),
            "select:members" => SelectionSet.Of(members: d.Members.Keys),
            "select:supports" => SelectionSet.Of(nodes: d.Supports.Keys),
            "select:panels" => SelectionSet.Of(panels: d.LoadPanels.Keys),
            "select:plates" => SelectionSet.Of(plates: d.Plates.Keys),
            _ when key.StartsWith("select:plate:", StringComparison.Ordinal) && int.TryParse(key[13..], out var lid) =>
                SelectionSet.Of(plates: [lid]),
            _ when key.StartsWith("select:panel:", StringComparison.Ordinal) && int.TryParse(key[13..], out var pid) =>
                SelectionSet.Of(panels: [pid]),
            _ when key.StartsWith("select:nodes:", StringComparison.Ordinal) && Enum.TryParse<NodeGroup>(key[13..], out var g) =>
                SelectionSet.Of(nodes: Classification.Nodes(d, g)),
            _ when key.StartsWith("select:kind:", StringComparison.Ordinal) =>
                SelectionSet.Of(members: d.Members.Values.Where(m => (MemberKinds.KindOf(m)?.ToString() ?? "Other") == key[12..]).Select(m => m.Id)),
            _ when key.StartsWith("select:behavior:", StringComparison.Ordinal) =>
                SelectionSet.Of(members: d.Members.Values.Where(m => m.Behavior.ToString() == key[16..]).Select(m => m.Id)),
            _ when key.StartsWith("select:supportType:", StringComparison.Ordinal) =>
                SelectionSet.Of(nodes: d.Supports.Values.Where(x => (Classification.SupportKind(x)?.ToString() ?? "Other") == key[19..]).Select(x => x.Node.Id)),
            _ when key.StartsWith("select:grid:", StringComparison.Ordinal) && int.TryParse(key[12..], out var gi) && gi < d.GridAxes.Count =>
                Classification.OnAxis(d, d.GridAxes[gi]),
            _ when key.StartsWith("select:level:", StringComparison.Ordinal) && int.TryParse(key[13..], out var li) && li < d.Levels.Count =>
                Classification.OnLevel(d, d.Levels[li]),
            _ when key.StartsWith("select:section:", StringComparison.Ordinal) =>
                SelectionSet.Of(members: d.Members.Values.Where(m => m.Section.Name == key[15..]).Select(m => m.Id)),
            _ when key.StartsWith("select:layer:", StringComparison.Ordinal) => LayerEdits.Objects(d, key[13..]),
            _ when key.StartsWith("select:material:", StringComparison.Ordinal) =>
                SelectionSet.Of(members: d.Members.Values.Where(m => m.Material.Name == key[16..]).Select(m => m.Id)),
            _ => Interaction.Selection,
        };
    }

    /// <summary>Grupos das setinhas do painel Projeto: eixos, níveis, nós por ligação, barras por comportamento e apoios por tipo.</summary>
    private ProjectTree BuildTree(Reacao.Editor.Document.ModelDocument d)
    {
        var c = System.Globalization.CultureInfo.CurrentCulture;
        var grid = d.GridAxes.Select((a, i) => (a.Name, Classification.OnAxis(d, a).Nodes.Count, "select:grid:" + i)).ToList();
        var levels = d.Levels.Select((v, i) => ($"{v.Name} ({(v.Elevation >= 0 ? "+" : "")}{v.Elevation.ToString("0.00", _l.Culture)})",
            Classification.OnLevel(d, v).Nodes.Count, "select:level:" + i)).ToList();
        var nodes = Enum.GetValues<NodeGroup>()
            .Select(g => (_l["project.nodes." + g.ToString().ToLowerInvariant()], Classification.Nodes(d, g).Count, "select:nodes:" + g))
            .Where(x => x.Item2 > 0).ToList();
        var members = d.Members.Values.GroupBy(m => MemberKinds.KindOf(m)?.ToString() ?? "Other").OrderBy(g => g.Key == "Other" ? 9 : (int)Enum.Parse<MemberKind>(g.Key))
            .Select(g => (_l["memberKind." + g.Key], g.Count(), "select:kind:" + g.Key)).ToList();
        var supports = d.Supports.Values.GroupBy(x => Classification.SupportKind(x)?.ToString() ?? "Other").OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => (_l["support." + g.Key.ToLowerInvariant()], g.Count(), "select:supportType:" + g.Key)).ToList();
        // Camadas: cor, nome (marcado quando escondida) e quantos objetos; o clique seleciona os objetos.
        var layers = d.Layers.Select(x =>
        {
            var (n, mm, _, _) = LayerEdits.Count(d, x.Name);
            return (x.Visible ? x.Name : x.Name + " " + _l["project.layer.hidden"], n + mm, "select:layer:" + x.Name);
        }).ToList();
        // Panos: rótulo com a distribuição e a área; a contagem é de casos com carga no pano.
        var panels = d.LoadPanels.Values.Select(p => (_l.Format(p.Distribution == Reacao.Core.Model.PanelDistribution.OneWay
                ? "project.panel.oneWay" : "project.panel.twoWay", p.Id, PanelEdits.Area(p).ToString("0.#", _l.Culture)),
                d.LoadCases.Count(c => c.Loads.OfType<Reacao.Core.Model.PanelLoad>().Any(l => l.Panel == p.Id)), "select:panel:" + p.Id))
            .ToList();
        var plates = d.Plates.Values.Select(p => (_l.Format("project.plate", p.Id, (p.Thickness * 100).ToString("0.#", _l.Culture), p.Material.Name),
                d.LoadCases.Count(c => c.Loads.OfType<Reacao.Core.Model.PlatePressure>().Any(l => l.Plate == p.Id)), "select:plate:" + p.Id))
            .ToList();
        // Vistas montadas do modelo, como no CYPE 3D: uma planta por nível e uma elevação ou corte por eixo (ADR 0038).
        var planViews = d.Levels.Select((v, i) => (levels[i].Item1, levels[i].Item2, "view:plan:" + v.Elevation.ToString("R", CultureInfo.InvariantCulture))).ToList();
        var axisViews = d.GridAxes.Select((a, i) => (a, i)).Where(x => Math.Abs(x.a.StartY - x.a.EndY) < 1e-6 || Math.Abs(x.a.StartX - x.a.EndX) < 1e-6)
            .Select(x => (_l.Format(Math.Abs(x.a.StartY - x.a.EndY) < 1e-6 ? "project.view.elevation" : "project.view.section", x.a.Name), grid[x.i].Item2,
                Math.Abs(x.a.StartY - x.a.EndY) < 1e-6 ? "view:elev:" + x.a.StartY.ToString("R", CultureInfo.InvariantCulture)
                    : "view:sect:" + x.a.StartX.ToString("R", CultureInfo.InvariantCulture)))
            .ToList();
        var customViews = d.Views.Select(v => (v.Name, -1, "view:saved:" + v.Name)).ToList();
        return new ProjectTree(grid, levels, nodes, members, supports)
        {
            PlanViews = planViews,
            AxisViews = axisViews,
            CustomViews = customViews,
            Panels = panels,
            Plates = plates,
            Layers = layers,
            LayerColors = d.Layers.Select(x => x.Color).ToList(),
        };
    }

    // Análise e resultados (roteiro v0.2, item 7)

    /// <summary>Resultados na tela (estado, deformada, reações, diagramas), comuns às vistas.</summary>
    public ResultsDisplay ResultsView { get; }

    /// <summary>Resultados do último cálculo.</summary>
    public Reacao.Editor.Results.ResultSet LastResults { get; private set; } = Reacao.Editor.Results.ResultSet.Empty;

    /// <summary>Cálculo em andamento.</summary>
    [ObservableProperty]
    private bool _isRunning;

    private CancellationTokenSource? _analysisCancel;

    public bool CanRunAnalysis => !IsRunning;

    public string EngineLabel => _l.Format("engines.current", _l["engines.mode." + Session.Document.Analysis.Engine.ToString().ToLowerInvariant()]);

    public void RunAnalysis() => Track(RunAnalysisAsync());

    public void RunPDelta() => Track(RunAnalysisAsync(secondOrder: true));

    public void RunModal() => Track(RunModeAnalysisAsync(Reacao.Editor.Results.ResultKind.Mode));

    public void RunBuckling() => Track(RunModeAnalysisAsync(Reacao.Editor.Results.ResultKind.Buckling));

    /// <summary>
    /// Modal ou flambagem pelo motor do Reação, com as configurações do projeto. Os modos entram junto dos resultados da
    /// estática do mesmo documento (calcular de novo troca os modos) e a tela vai para o primeiro deles.
    /// </summary>
    public async Task RunModeAnalysisAsync(Reacao.Editor.Results.ResultKind kind)
    {
        if (IsRunning)
            return;
        IsRunning = true;
        Ribbon.RefreshState();
        _analysisCancel = new CancellationTokenSource();
        var doc = Session.Document;
        var version = Session.History.Version;
        StatusBar.Analysis = _l["status.analysis.mode." + kind];
        try
        {
            var token = _analysisCancel.Token;
            var set = await Task.Run(() => kind == Reacao.Editor.Results.ResultKind.Mode
                ? Reacao.Editor.Results.AnalysisRunner.RunModal(doc, version, token)
                : Reacao.Editor.Results.AnalysisRunner.RunBuckling(doc, version, token), token);
            var merged = set.HasResults ? LastResults.Append(set) : set;
            ApplyResults(merged, doc);
            var first = merged.States.ToList().FindIndex(s => s.Kind == kind);
            if (first >= 0)
                ResultsView.SelectState(first);
        }
        catch (OperationCanceledException)
        {
            StatusBar.Analysis = _l["status.analysis.cancelled"];
        }
        finally
        {
            IsRunning = false;
            _analysisCancel.Dispose();
            _analysisCancel = null;
            Ribbon.RefreshState();
        }
    }

    /// <summary>
    /// Calcula em segundo plano pelo motor escolhido e mostra os resultados. No modo Reação: casos, combinações e
    /// envoltória pelo motor próprio. No modo OpenSees: o mesmo pedido pela ponte (ADR 0080). No modo Comparação: os
    /// resultados do Reação nas vistas e a comparação dos dois motores num documento. O documento é o do momento do
    /// clique; se ele mudar depois, os resultados ficam marcados como desatualizados.
    /// </summary>
    /// <param name="secondOrder">Botão P-Delta: combinações em 2ª ordem pelo motor do Reação (a configuração do projeto
    /// também liga, no Calcular com o motor do Reação).</param>
    public async Task RunAnalysisAsync(bool secondOrder = false)
    {
        if (IsRunning)
            return;
        IsRunning = true;
        Ribbon.RefreshState();
        _analysisCancel = new CancellationTokenSource();
        var doc = Session.Document;
        var version = Session.History.Version;
        // Sem contexto de interface (testes), o aviso de progresso chega numa thread qualquer e podia sobrescrever o resumo
        // final ("9 estados calculados…") depois do fim: o teste ResultsWorkflowTests falhava de vez em quando na suíte
        // inteira. Depois do fim, o progresso atrasado é ignorado.
        var gate = new object();
        var finished = false;
        var progress = new Progress<Reacao.Editor.Results.AnalysisProgress>(p =>
        {
            lock (gate)
            {
                if (!finished)
                    StatusBar.Analysis = p.Current.Length == 0 ? _l["status.analysis.done"] : _l.Format("status.analysis.running", p.Done + 1, p.Total, p.Current);
            }
        });
        try
        {
            var token = _analysisCancel.Token;
            var mode = secondOrder ? Reacao.Core.Model.AnalysisEngine.Reacao : doc.Analysis.Engine;
            if (mode == Reacao.Core.Model.AnalysisEngine.Reacao)
            {
                var pDelta = secondOrder || doc.Analysis.PDelta.Enabled;
                var set = await Task.Run(() => Reacao.Editor.Results.AnalysisRunner.Run(doc, version, token, progress, pDelta), token);
                lock (gate)
                    finished = true;
                ApplyResults(set, doc);
                return;
            }

            StatusBar.Analysis = _l["status.analysis.locating"];
            var installation = await Engines.EnsureAsync();
            if (installation is null)
            {
                Message = _l["analysis.opensees.missing"];
                StatusBar.Analysis = _l["status.analysis.noOpenSees"];
                OpenEngines();
                return;
            }

            OpenSeesRun run = (model, analyses, ct) => OpenSees.RunAsync(model, analyses, installation, ct);
            StatusBar.Analysis = _l.Format("status.analysis.engine", installation.Engine.ToString());
            if (mode == Reacao.Core.Model.AnalysisEngine.OpenSees)
            {
                var set = await Task.Run(() => EngineRunner.RunOpenSeesAsync(doc, version, run, _l.Language, token), token);
                ApplyResults(set, doc);
            }
            else
            {
                var comparison = await Task.Run(() => EngineRunner.CompareAsync(doc, version, run, _l.Language, cancellationToken: token), token);
                ApplyComparison(comparison, doc);
            }
        }
        catch (OperationCanceledException)
        {
            StatusBar.Analysis = _l["status.analysis.cancelled"];
        }
        finally
        {
            IsRunning = false;
            _analysisCancel.Dispose();
            _analysisCancel = null;
            Ribbon.RefreshState();
        }
    }

    /// <summary>Motor da análise e painel do OpenSees (criado na primeira vez que é pedido).</summary>
    public EnginesViewModel Engines => _engines ??= new EnginesViewModel(_l, () => OpenSees, Session.Document.Analysis.Engine,
        _settings.OpenSeesPython,
        mode => Session.History.Execute(CriteriaEdits.SetEngine(mode)),
        python => Update(_settings with { OpenSeesPython = string.IsNullOrWhiteSpace(python) ? null : python }));

    private EnginesViewModel? _engines;

    /// <summary>Ponte com o OpenSees (a de verdade; os testes trocam por um dublê antes de usar).</summary>
    public IOpenSeesService OpenSees { get; set; } = OpenSeesService.Instance;

    public void OpenEngines() => Dock.AddDocument(Engines);

    /// <summary>Gerador de eixos e níveis (criado na primeira vez que é pedido).</summary>
    public ReferencesViewModel? AxesPane { get; private set; }

    public ReferencesViewModel? LevelsPane { get; private set; }

    public void OpenAxes()
    {
        AxesPane ??= new ReferencesViewModel(_l, edit => Session.History.Execute(edit), levels: false);
        AxesPane.Refresh(Session.Document);
        Dock.AddDocument(AxesPane);
    }

    public void OpenLevels()
    {
        LevelsPane ??= new ReferencesViewModel(_l, edit => Session.History.Execute(edit), levels: true);
        LevelsPane.Refresh(Session.Document);
        Dock.AddDocument(LevelsPane);
    }

    /// <summary>Janela Tipo de barra (projeto da barra e disposição, formato 7), para as barras selecionadas.</summary>
    public MemberDesignViewModel? MemberDesign { get; private set; }

    public void OpenMemberDesign()
    {
        MemberDesign ??= new MemberDesignViewModel(_l, edit => Session.History.Execute(edit));
        MemberDesign.Refresh(Session.Document, Interaction.Selection);
        Dock.AddDocument(MemberDesign);
    }

    public void OpenMemberDesignAt(int tab)
    {
        OpenMemberDesign();
        MemberDesign!.SelectedTab = tab;
    }

    /// <summary>Janela Liberações das barras selecionadas.</summary>
    public ReleasesViewModel? Releases { get; private set; }

    /// <summary>Botão Seção: a janela do catálogo para as barras selecionadas, com a seção comum (ou a primeira) marcada.</summary>
    public async void AssignSection() => await AssignSectionAsync();

    public async Task AssignSectionAsync()
    {
        var ids = Interaction.Selection.Members.Where(Session.Document.Members.ContainsKey).ToList();
        if (ids.Count == 0)
            return;
        var current = Session.Document.Members[ids[0]].Section;
        if (await Dialogs.PickSectionAsync(current.Name, current.Profile) is { } chosen)
            Session.History.Execute(Reacao.Editor.Editing.PropertyEdits.SetMembers(ids,
                new Reacao.Editor.Editing.MemberChanges { Section = chosen }));
    }

    public void OpenReleases()
    {
        Releases ??= new ReleasesViewModel(_l, edit => Session.History.Execute(edit));
        Releases.Refresh(Session.Document, Interaction.Selection);
        Dock.AddDocument(Releases);
    }

    /// <summary>Gerenciador de camadas (criado na primeira vez que é pedido).</summary>
    public LayersViewModel? Layers { get; private set; }

    /// <summary>Máscaras DWG (criado na primeira vez; continua vivo se a aba fechar, para a máscara não sumir).</summary>
    public UnderlaysViewModel? Underlays { get; private set; }

    /// <summary>Desenhos das máscaras do documento (lidos uma vez).</summary>
    private UnderlayLibrary? _underlayLibrary;

    private UnderlayLibrary UnderlayLibrary => _underlayLibrary ??= new UnderlayLibrary
    {
        ProjectFolder = () => Session?.FilePath is { } f ? System.IO.Path.GetDirectoryName(f) : null,
    };

    public GeneratorsViewModel? Generators { get; private set; }

    /// <summary>Geradores paramétricos: o pórtico plano gera como um passo do desfazer (issue #121).</summary>
    public void OpenGenerators()
    {
        Generators ??= new GeneratorsViewModel(_l, Tools.Options.Sections, Tools.Options.Materials, edit => Session.History.Execute(edit),
            Dock.Properties.PickSection);
        Generators.Refresh();
        Dock.AddDocument(Generators);
    }

    public BehaviorHelpViewModel? BehaviorHelp { get; private set; }

    /// <summary>Explicação de como a barra trabalha, com o botão que aplica às barras selecionadas.</summary>
    public void OpenBehaviorHelp()
    {
        BehaviorHelp ??= new BehaviorHelpViewModel(_l, () => Interaction.Selection.Members, edit => Session.History.Execute(edit));
        BehaviorHelp.Refresh();
        Dock.AddDocument(BehaviorHelp);
    }

    public void OpenUnderlays()
    {
        Underlays ??= new UnderlaysViewModel(_l, () => Files.PickDrawingAsync(), StartTool, edit => Session.History.Execute(edit),
            () => ActiveView is { Kind: ViewKind.Plan, SelectedPlane.Value: { } z } ? z : Session.Document.Levels.Select(l => l.Elevation).DefaultIfEmpty(0).Min(),
            UnderlayLibrary);
        Underlays.Refresh(Session.Document);
        Dock.AddDocument(Underlays);
    }

    public void OpenLayers()
    {
        Layers ??= new LayersViewModel(_l, edit => Session.History.Execute(edit), () => Interaction.Selection, s => Interaction.Selection = s);
        Layers.Refresh(Session.Document);
        Dock.AddDocument(Layers);
    }

    /// <summary>Gerenciador de casos de carga (criado na primeira vez que é pedido).</summary>
    public LoadCasesViewModel? LoadCases { get; private set; }

    public void OpenLoadCases()
    {
        LoadCases ??= new LoadCasesViewModel(_l, edit => Session.History.Execute(edit))
        {
            Activate = key =>
            {
                Dock.Project.SelectedCase = Dock.Project.Cases.FirstOrDefault(c => c.Value == key) ?? Dock.Project.SelectedCase;
                LoadCases?.Refresh(Session.Document, key);
            },
        };
        LoadCases.Refresh(Session.Document, ActiveCaseKey);
        Dock.AddDocument(LoadCases);
    }

    /// <summary>Última comparação dos motores (documento criado na primeira comparação).</summary>
    public ComparisonViewModel? Comparison { get; private set; }

    private EngineComparison? _lastComparison;

    public bool HasComparison => _lastComparison is not null;

    public void OpenComparison()
    {
        if (_lastComparison is null)
            return;
        Comparison ??= new ComparisonViewModel(_l)
        {
            SelectEntities = SelectEntities,
            Recompared = c => Dock.Messages!.Show(c.Messages),
        };
        if (Comparison.Comparison != _lastComparison)
            Comparison.Show(_lastComparison);
        Dock.AddDocument(Comparison);
    }

    private void ApplyComparison(EngineComparison comparison, Reacao.Editor.Document.ModelDocument doc)
    {
        ApplyResults(comparison.Reacao, doc);
        Dock.Messages!.Show(comparison.Messages);
        if (comparison.Report is null)
            return;
        _lastComparison = comparison;
        Comparison?.Show(comparison);
        OpenComparison();
        Message = comparison.Blocked ? _l["comparison.message.blocked"]
            : comparison.Report.Agrees ? _l.Format("comparison.message.agrees", comparison.Report.Other.ToString())
            : _l.Format("comparison.message.differs", comparison.Report.Summaries.Sum(s => s.OutOfTolerance));
        Ribbon.RefreshState();
    }

    /// <summary>Cálculo no mesmo fio (para os testes e para modelos pequenos).</summary>
    public void RunAnalysisNow()
    {
        var doc = Session.Document;
        ApplyResults(Reacao.Editor.Results.AnalysisRunner.Run(doc, Session.History.Version), doc);
    }

    public void CancelAnalysis() => _analysisCancel?.Cancel();

    private void ApplyResults(Reacao.Editor.Results.ResultSet set, Reacao.Editor.Document.ModelDocument doc)
    {
        LastResults = set;
        Dock.Messages!.Show(set.Messages);
        ResultsView.SetResults(set, doc);
        if (set.HasResults && ResultsView.Quantity?.Value == Reacao.Editor.Results.DiagramQuantity.None && !ResultsView.ShowDeformed)
            ResultsView.ShowDeformed = true;
        UpdateResultsState();
        var errors = set.Messages.Count(m => m.Severity == Reacao.Editor.Results.MessageSeverity.Error);
        StatusBar.Analysis = set.HasResults
            ? _l.Format("status.analysis.states", set.States.Count, set.Engine.Name + " " + set.Engine.Version.Split('+')[0])
            : _l.Format("status.analysis.failed", errors);
        Message = set.HasResults ? _l.Format("analysis.done", set.States.Count) : _l.Format("analysis.failed", errors);
        if (set.HasResults)
            Ribbon.Select(RibbonTab.Results);
        Ribbon.RefreshState();
    }

    /// <summary>Só a verificação do modelo; as mensagens vão para o painel.</summary>
    public void VerifyModel()
    {
        var messages = ModelScan.Run(Session.Document, _l);
        Dock.Messages!.Show(messages);
        var (ok, errors, warnings) = ModelScan.Summary(messages);
        Message = errors + warnings == 0 ? _l.Format("verify.scan.ok", ok) : _l.Format("verify.scan.issues", ok, errors, warnings);
    }

    /// <summary>Resultados valem se foram calculados para a versão atual do documento.</summary>
    private void UpdateResultsState()
    {
        if (!LastResults.HasResults)
        {
            Results = ResultsState.None;
            ResultsView.Hide();
            return;
        }

        var current = LastResults.Version == Session.History.Version;
        Results = current ? ResultsState.Available : ResultsState.Outdated;
        if (current && !ResultsView.IsActive)
            ResultsView.IsActive = true;
        else if (!current)
            ResultsView.Hide();
    }

    public void ToggleDeformed() => ResultsView.ShowDeformed = !ResultsView.ShowDeformed;

    public void ToggleReactions() => ResultsView.ShowReactions = !ResultsView.ShowReactions;

    public void ToggleDiagrams() => ResultsView.SetQuantity(ResultsView.Quantity?.Value is null or Reacao.Editor.Results.DiagramQuantity.None
        ? Reacao.Editor.Results.DiagramQuantity.My
        : Reacao.Editor.Results.DiagramQuantity.None);

    public void ToggleProbe()
    {
        ResultsView.Probe = !ResultsView.Probe;
        Message = _l[ResultsView.Probe ? "results.probe.on" : "results.probe.off"];
    }

    public void ShowExtremes()
    {
        if (ResultsView.Extremes() is not { } e)
            return;
        Message = e.Text;
        Interaction.Tool = ToolMode.Select;
        Interaction.Selection = SelectionSet.Of(members: new[] { e.MaxMember, e.MinMember }.Distinct());
    }

    public bool HasResults => ResultsView.IsActive;

    /// <summary>Seleciona os elementos citados por uma mensagem.</summary>
    public void SelectEntities(IReadOnlyList<Reacao.Core.Diagnostics.EntityRef> entities)
    {
        var d = Session.Document;
        var nodes = entities.Where(e => e.Kind is Reacao.Core.Diagnostics.EntityKind.Node or Reacao.Core.Diagnostics.EntityKind.Support)
            .Select(e => e.Number).Where(d.Nodes.ContainsKey);
        var members = entities.Where(e => e.Kind == Reacao.Core.Diagnostics.EntityKind.Member).Select(e => e.Number).Where(d.Members.ContainsKey);
        Interaction.Tool = ToolMode.Select;
        Interaction.Selection = SelectionSet.Of(nodes, members);
    }

    /// <summary>Critérios do projeto (criados na primeira vez que são pedidos).</summary>
    public CriteriaViewModel? Criteria { get; private set; }

    public void OpenCriteria(CriteriaSection section)
    {
        Criteria ??= NewCriteria();
        Criteria.UserProfiles ??= new UserProfilesViewModel(_l, UserProfileRegistry, ProfileStore.Save) { FilePath = ProfileStore.Path };
        Criteria.Library ??= new SectionPickerViewModel(_l.Culture, library: UserProfileRegistry.Library) { IsBrowser = true, Planned = _l["picker.section.planned"] };
        Criteria.UserProfiles.Refresh();
        Criteria.Refresh(Session.Document);
        Criteria.Show(section);
        if (section == CriteriaSection.Library)
            Criteria.LibraryPage = 0;
        Dock.AddDocument(Criteria);
    }

    private CriteriaViewModel NewCriteria() => new(_l, edit => Session.History.Execute(edit))
    {
        GetUnits = () => Units,
        SetUnits = u => Units = u,
        OpenEngines = OpenEngines,
    };

    /// <summary>
    /// Unidades de exibição (preferência do usuário, item 9): convertem resultados, sondas, extremos, rótulos de carga e
    /// a barra de status. O núcleo e o arquivo continuam em kN e m.
    /// </summary>
    public Reacao.Editor.Scene.DisplayUnits Units
    {
        get => _settings.Units;
        set
        {
            if (value == _settings.Units)
                return;
            Update(_settings with { Units = value });
            ApplyUnits();
            Criteria?.Refresh(Session.Document);
            OnPropertyChanged();
        }
    }

    private void ApplyUnits()
    {
        Display.Units = Units;
        ResultsView.Units = Units;
        StatusBar.Units = Units.Summary;
        Interaction.DynamicInput?.Refresh();
        Tools.Options.Units = Units;
        Dock.Properties.Units = () => Units;
        Dock.Properties.Show(Interaction.Selection, Session.Document);
        foreach (var v in _views)
            v.Invalidate();
    }

    /// <summary>Confere os critérios; erros, desvios e observações da norma vão para o painel Mensagens.</summary>
    public void CheckCriteria()
    {
        var vm = Criteria ?? NewCriteria();
        vm.Refresh(Session.Document);
        var issues = vm.Check();
        Dock.Messages!.Show(issues.Select(i => new Reacao.Editor.Results.ResultMessage(
            i.Kind switch
            {
                Reacao.Codes.CriteriaIssueKind.Error => Reacao.Editor.Results.MessageSeverity.Error,
                Reacao.Codes.CriteriaIssueKind.Deviation => Reacao.Editor.Results.MessageSeverity.Warning,
                _ => Reacao.Editor.Results.MessageSeverity.Note,
            },
            i.Id, i.Reference is { } r ? $"{i.Message} ({r})" : i.Message, [])).ToList());
        var errors = issues.Count(i => i.Kind == Reacao.Codes.CriteriaIssueKind.Error);
        Message = errors == 0 ? _l.Format("criteria.check.ok", issues.Count) : _l.Format("criteria.check.errors", errors);
    }

    /// <summary>Tabelas do modelo (criadas na primeira vez que são pedidas).</summary>
    public TablesViewModel? Tables { get; private set; }

    /// <summary>Abre as tabelas na aba pedida.</summary>
    public void OpenTables(TableTab tab)
    {
        if (Tables is null)
        {
            Tables = new TablesViewModel(_l, edit => Session.History.Execute(edit))
            {
                SelectRows = (nodes, members) => Interaction.Selection = SelectionSet.Of(nodes, members),
            };
            Tables.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(TablesViewModel.Message) && Tables.Message.Length > 0)
                    Message = Tables.Message;
            };
        }

        Tables.Refresh(Session.Document, ActiveCaseKey);
        Tables.Show(tab);
        Dock.AddDocument(Tables);
    }

    private ViewDocumentViewModel NewView(ViewKind kind)
    {
        var number = _views.Where(v => v.Kind == kind).Select(v => v.Number).DefaultIfEmpty(0).Max() + 1;
        var view = new ViewDocumentViewModel(_l, kind, Display, number, Interaction, ResultsView) { OpenSection = OpenSavedView, ViewBar = Dock.Properties };
        Register(view);
        return view;
    }

    private void Register(ViewDocumentViewModel view)
    {
        _views.Add(view);
        view.SetDocument(Session?.Document ?? Reacao.Editor.Document.ModelDocument.Empty(), refit: true);
        view.PropertyChanged += (s, e) =>
        {
            if (s == ActiveView && e.PropertyName is nameof(ViewDocumentViewModel.CursorText) or nameof(ViewDocumentViewModel.HoverText))
                UpdateCursor();
            if (s == ActiveView && e.PropertyName == nameof(ViewDocumentViewModel.SelectedPlane))
                UpdateActiveViewPanel(); // "todos os planos" não tem profundidade; um plano só tem
        };
    }

    private void OnDockableActivated(Dock.Model.Core.IDockable? dockable)
    {
        if (dockable is ViewDocumentViewModel v && _views.Contains(v))
            ActiveView = v;
    }

    private void OnDockableClosed(Dock.Model.Core.IDockable? dockable)
    {
        if (dockable is TablesViewModel)
            Tables = null;
        if (dockable is CriteriaViewModel)
            Criteria = null;
        if (dockable is ComparisonViewModel)
            Comparison = null;
        if (dockable is LoadCasesViewModel)
            LoadCases = null;
        if (dockable == AxesPane)
            AxesPane = null;
        if (dockable == LevelsPane)
            LevelsPane = null;
        if (dockable is LayersViewModel)
            Layers = null;
        if (dockable is MemberDesignViewModel)
            MemberDesign = null;
        if (dockable is ReleasesViewModel)
            Releases = null;
        if (dockable is AssistantProposalsViewModel)
            Proposals = null;
        if (dockable is not ViewDocumentViewModel v)
            return;
        _views.Remove(v);
        if (ActiveView == v)
            ActiveView = _views.LastOrDefault();
    }

    partial void OnActiveViewChanged(ViewDocumentViewModel? value)
    {
        foreach (var v in _views)
            v.IsActiveView = v == value;
        UpdateCursor();
        UpdateActiveViewPanel();
    }

    private void UpdateCursor()
    {
        var v = ActiveView;
        StatusBar.Cursor = v is null ? "" : string.IsNullOrEmpty(v.HoverText) ? v.CursorText : v.HoverText;
    }

    // Seleção e ferramentas

    public bool HasSelection => !Interaction.Selection.IsEmpty;

    public bool HasMemberSelection => !Interaction.Selection.Members.IsEmpty;

    public void SelectTool() => Interaction.Tool = ToolMode.Select;

    public void SelectAll() => Interaction.Selection = SelectionSet.All(Session.Document, Interaction.Filter);

    public void InvertSelection() => Interaction.Selection = Interaction.Selection.Invert(Session.Document, Interaction.Filter);

    public void SelectSameSection() => Interaction.Selection = Interaction.Selection.SameSection(Session.Document);

    public void Escape()
    {
        if (Interaction.Tool != ToolMode.Select)
        {
            Tools.Escape();
            return;
        }

        // Fora de ferramenta, Esc sai de tudo: limpa a seleção e tira deformada, diagrama e reações da vista.
        Interaction.Selection = SelectionSet.Empty;
        ResultsView.ShowDeformed = false;
        ResultsView.ShowReactions = false;
        ResultsView.SetQuantity(Reacao.Editor.Results.DiagramQuantity.None);
    }

    public void DeleteSelection()
    {
        if (Interaction.Selection.IsEmpty)
            return;
        Session.History.Execute(ModelEdits.DeleteSelection(Interaction.Selection));
        Interaction.Selection = SelectionSet.Empty;
    }

    /// <summary>Executor das ferramentas de desenho e edição (pontos e cliques das vistas).</summary>
    public ToolRunner Tools { get; }

    public void NodeTool() => StartTool(ToolMode.Node);

    /// <summary>Liga uma ferramenta; as de carga também ligam a exibição das cargas.</summary>
    public void StartTool(ToolMode tool)
    {
        // O corte se desenha na planta: fora dela, vai para uma planta aberta ou abre uma.
        if (tool == ToolMode.ViewSection && ActiveView?.Kind != ViewKind.Plan)
        {
            if (_views.FirstOrDefault(v => v.Kind == ViewKind.Plan && v.CustomPlane is null) is { } plan)
            {
                Dock.ActivateView(plan);
                ActiveView = plan;
            }
            else
                OpenView(ViewKind.Plan);
        }

        if (!Tools.Start(tool))
            return;
        if (tool is ToolMode.NodalLoad or ToolMode.MemberLoad)
        {
            var t = StatusBar.Toggles.First(t => t.Key == "status.loads");
            if (!t.IsOn)
                t.IsOn = true;
        }
    }

    /// <summary>Caso de carga ativo (chave no documento), ou nulo sem casos.</summary>
    public int? ActiveCaseKey => Dock.Project.SelectedCase?.Value;

    /// <summary>Cor do caso ativo (setas e janela de carga) e o texto do caso nas opções da ferramenta.</summary>
    private void SyncCaseColor()
    {
        var d = Session.Document;
        var i = ActiveCaseKey is { } k ? d.LoadCases.FindIndex(c => c.Key == k) : -1;
        Display.ActiveCaseColor = i >= 0 ? CasePalette.Of(i) : null;
        Dock.Properties.SetActiveCase(i >= 0 ? d.LoadCases[i].Name : null, i >= 0 ? CasePalette.Of(i) : null);
    }

    /// <summary>Enter na caixa de coordenadas: entrega o ponto à ferramenta; sem ferramenta, só confere o ponto.</summary>
    public void SubmitCoordinates()
    {
        var view = ActiveView ?? _views.FirstOrDefault();
        if (view is null)
            return;
        var parse = Reacao.Editor.Scene.CoordinateInput.Parse(CoordinateText, view.WorkPlane, Interaction.LastPoint,
            Interaction.IsPointTool ? Interaction.CursorPoint : null, Units.MetersPerUnit);
        if (!parse.Ok)
        {
            Message = _l[parse.ErrorKey!];
            return;
        }

        CoordinateText = "";
        if (Interaction.IsPointTool)
        {
            Tools.Point(parse.Point!.Value, view.WorkPlane);
        }
        else
        {
            Interaction.LastPoint = parse.Point;
            Message = view.FormatPoint(parse.Point!.Value);
        }
    }

    private void OnInteractionChanged(string? property)
    {
        if (property is nameof(InteractionState.Selection))
        {
            Dock.Properties.Show(Interaction.Selection, Session.Document);
            Layers?.SelectionChanged();
            MemberDesign?.Refresh(Session.Document, Interaction.Selection);
            Releases?.Refresh(Session.Document, Interaction.Selection);
            Ribbon.RefreshState();
        }

        if (property is nameof(InteractionState.Tool))
        {
            OnPropertyChanged(nameof(ShowCoordinateBox));
            if (Interaction.Tool == ToolMode.Select)
                Message = "";
        }
    }

    private void SyncDisplay()
    {
        bool On(string key) => StatusBar.Toggles.First(t => t.Key == key).IsOn;
        if (Interaction is not null)
        {
            Interaction.Snap = On("status.snap");
            Interaction.Ortho = On("status.ortho");
            Interaction.Grid = On("status.grid");
        }

        if (Tools is not null)
            Tools.Options.NodeAtCrossings = On("status.crossNodes");

        OnPropertyChanged(nameof(ShowCoordinateBox));
        Display.ShowGrid = On("status.grid");
        Display.ShowProfiles = On("status.profiles");
        Display.ShowSupports = On("status.supports");
        Display.ShowNodeNumbers = On("status.nodeNumbers");
        Display.ShowJoints = On("status.joints");
        Display.ShowLoads = On("status.loads");
        Display.ShowLayerColors = On("status.layerColors");
        Display.ShowPlateMesh = On("status.plateMesh");
        Display.ShowUnderlay = On("status.underlay");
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
        Dock.Project.SetSummary(new ModelSummary(d.Nodes.Count, d.Members.Count, d.Supports.Count, d.Shells.Count, d.Solids.Count,
            d.SectionsInUse.Count, d.MaterialsInUse.Count, d.LoadCases.Count, d.Combinations.Count, d.GridAxes.Count, d.Levels.Count));
        Dock.Project.SetCases(d.LoadCases.Select(c => (c.Key, c.Name)));
        Dock.Project.SetDetails(
            d.Members.Values.GroupBy(m => m.Section.Name).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => (g.Key, g.Count())).ToList(),
            d.Members.Values.GroupBy(m => m.Material.Name).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => (g.Key, g.Count())).ToList(),
            d.LoadCases.Select(c => (c.Key, c.Name, c.Loads.Count)).ToList());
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
        AxesPane?.Refresh(d);
        LevelsPane?.Refresh(d);
        Layers?.Refresh(d);
        Underlays?.Refresh(d);
        // A máscara vem do arquivo (formato 10): aparece mesmo sem o painel aberto.
        Display.Underlay = d.Underlays.Count == 0 ? Reacao.Editor.Scene.UnderlayGeometry.Empty : UnderlayLibrary.Geometry(d);
        MemberDesign?.Refresh(d, Interaction?.Selection ?? SelectionSet.Empty);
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
