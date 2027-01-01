using Avalonia.Controls;
using Avalonia.Controls.Recycling;
using Avalonia.Input;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using Reacao.App.Localization;
using Reacao.App.Services;
using Reacao.App.ViewModels;

namespace Reacao.App.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        WindowFit.ToScreen(this, maximize: true);
        FocusSearchCommand = new RelayCommand(() => SearchBox.Focus());
        KeyBindings.Add(new KeyBinding { Gesture = KeyGesture.Parse("Ctrl+K"), Command = FocusSearchCommand });
        TitleBar.PointerPressed += OnTitleBarPressed;
        SearchBox.KeyDown += OnSearchKeyDown;
        CoordinateBox.KeyDown += OnCoordinateKeyDown;
        AddHandler(TextInputEvent, OnTypedOverView, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        DataContextChanged += (_, _) => Attach();
        // Memória em uso na barra de status, a cada 2 s.
        _memoryTimer = new Avalonia.Threading.DispatcherTimer(TimeSpan.FromSeconds(2), Avalonia.Threading.DispatcherPriority.Background,
            (_, _) => Vm?.StatusBar.UpdateMemory(Environment.WorkingSet));
        Closed += (_, _) => { _memoryTimer.Stop(); _autoSaveTimer?.Stop(); };
        Closing += OnClosing;
    }

    private bool _closeConfirmed;

    private readonly Avalonia.Threading.DispatcherTimer _memoryTimer;

    private Avalonia.Threading.DispatcherTimer? _autoSaveTimer;

    // Tela baixa: a faixa de comandos recolhe sozinha pela altura útil, também quando o Windows maximiza.
    protected override void OnPropertyChanged(Avalonia.AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ClientSizeProperty)
            Vm?.Ribbon.FitHeight(ClientSize.Height);
    }

    /// <summary>Liga os diálogos de verdade e os atalhos do registro de comandos.</summary>
    private void Attach()
    {
        if (Vm is not { } vm)
            return;
        vm.StatusBar.UpdateMemory(Environment.WorkingSet);
        if (ClientSize.Height > 0)
            vm.Ribbon.FitHeight(ClientSize.Height);
        // Cópia automática (5.4h): zero minutos desliga.
        _autoSaveTimer?.Stop();
        _autoSaveTimer = vm.AutoSaveMinutes > 0
            ? new Avalonia.Threading.DispatcherTimer(TimeSpan.FromMinutes(vm.AutoSaveMinutes), Avalonia.Threading.DispatcherPriority.Background, (_, _) => vm.AutoSave())
            : null;
        vm.AnnounceRecoverableCopies();
        var dialogs = new WindowDialogs(this, Localizer.Instance);
        vm.Dialogs = dialogs;
        vm.Files = dialogs;
        vm.ConnectionsRequested -= ShowConnections;
        vm.ConnectionsRequested += ShowConnections;
        vm.FoundationsRequested -= ShowFoundations;
        vm.FoundationsRequested += ShowFoundations;
        vm.RunInBackground = Reacao.App.Modules.Concreto.ConcreteModuleWindow.Background;
        vm.ConcreteModuleRequested -= ShowConcreteModule;
        vm.ConcreteModuleRequested += ShowConcreteModule;
        vm.ConcreteSettingsRequested -= ShowConcreteSettings;
        vm.ConcreteSettingsRequested += ShowConcreteSettings;
        vm.Dock.DockableClosed -= ForgetClosedPane;
        vm.Dock.DockableClosed += ForgetClosedPane;
        // F3 liga e desliga o snap, F8 o ortogonal, F7 a grade (como no AutoCAD).
        foreach (var (key, toggle) in new[] { ("F3", "status.snap"), ("F8", "status.ortho"), ("F7", "status.grid") })
            KeyBindings.Add(new KeyBinding { Gesture = KeyGesture.Parse(key), Command = new RelayCommand(() => vm.StatusBar.Toggle(toggle)) });
        foreach (var c in vm.Registry.All.Where(c => c.Gesture is not null && c.IsAvailable))
        {
            var id = c.Id;
            var gesture = KeyGesture.Parse(c.Gesture!);
            // Atalho sem Ctrl nem Alt (letra das ferramentas) não vale enquanto se digita num campo; o Esc vale sempre e
            // tira o foco do campo, para sair do comando e voltar à vista (pedido do João, 20/12).
            var plain = (gesture.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) == 0 && gesture.Key != Key.Escape;
            var escape = gesture.Key == Key.Escape;
            KeyBindings.Add(new KeyBinding
            {
                Gesture = gesture,
                Command = new RelayCommand(() =>
                {
                    vm.Registry.Run(id);
                    if (escape)
                        Focus();
                }, () => !plain || FocusManager?.GetFocusedElement() is not TextBox),
            });
        }
    }

    /// <summary>
    /// A biblioteca Dock guarda a tela de todo painel já fechado: sem isto, cada projeto aberto deixava megabytes na
    /// memória. Vai para o fim da fila porque, no aviso, a tela ainda está à vista.
    /// </summary>
    private void ForgetClosedPane(object? sender, Dock.Model.Core.Events.DockableClosedEventArgs e) =>
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (e.Dockable is { } pane)
                (ControlRecyclingDataTemplate.GetControlRecycling(DockHost) as ControlRecycling)?.Remove(pane);
        }, Avalonia.Threading.DispatcherPriority.Background);

    /// <summary>
    /// Cota dinâmica, como no CYPE 3D: com uma ferramenta de ponto ativa, digitar um número fora de uma caixa de texto vai
    /// para a caixa de coordenadas; o Enter coloca o ponto na direção do cursor.
    /// </summary>
    private void OnTypedOverView(object? sender, TextInputEventArgs e)
    {
        if (Vm is not { } vm || !vm.Interaction.IsPointTool || e.Text is not { Length: > 0 } t
            || FocusManager?.GetFocusedElement() is TextBox)
            return;
        // Com o painel da entrada dinâmica à vista, o número vai para o primeiro campo dele (como no CYPE 3D).
        var panelField = this.GetVisualDescendants().OfType<Panes.ViewDocumentView>()
            .FirstOrDefault(v => ReferenceEquals(v.DataContext, vm.ActiveView))?.FirstDynamicField();
        if (panelField is not null)
        {
            if (!ViewModels.MainWindowViewModel.IsCoordinateText(t, panelField.Text is not { Length: > 0 }))
                return;
            panelField.Focus();
            panelField.Text += t;
            panelField.CaretIndex = panelField.Text!.Length;
            e.Handled = true;
            return;
        }

        if (!ViewModels.MainWindowViewModel.IsCoordinateText(t, vm.CoordinateText.Length == 0))
            return;
        vm.CoordinateText += t;
        CoordinateBox.Focus();
        CoordinateBox.CaretIndex = vm.CoordinateText.Length;
        e.Handled = true;
    }

    /// <summary>Enter confirma a coordenada digitada; Esc sai da caixa e da ferramenta.</summary>
    private void OnCoordinateKeyDown(object? sender, KeyEventArgs e)
    {
        if (Vm is not { } vm)
            return;
        if (e.Key == Key.Enter)
        {
            vm.SubmitCoordinates();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            vm.CoordinateText = "";
            vm.Escape();
            Focus();
            e.Handled = true;
        }
    }

    /// <summary>Com alterações não salvas, pergunta antes de fechar.</summary>
    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closeConfirmed || Vm is not { IsDirty: true } vm)
        {
            Vm?.DropAutoSave(); // fechou sem perder nada: a cópia não precisa ser recuperada
            return;
        }

        e.Cancel = true;
        if (await vm.ConfirmDiscardAsync())
        {
            vm.DropAutoSave();
            _closeConfirmed = true;
            Close();
        }
    }

    /// <summary>Ctrl+K: vai para a busca de comandos.</summary>
    public IRelayCommand FocusSearchCommand { get; }

    private MainWindowViewModel? Vm => DataContext as MainWindowViewModel;

    // Módulo auxiliar de Ligações (ADR 0100): janela própria, dona desta.
    private void ShowConnections(Modules.Ligacoes.ConnectionsViewModel c) => Modules.Ligacoes.ConnectionsWindow.Show(this, c);

    private void ShowFoundations(Modules.Fundacoes.FoundationsViewModel f) => Modules.Fundacoes.FoundationsWindow.Show(this, f);

    private void ShowConcreteModule(Modules.Concreto.ConcreteModuleViewModel c) => Modules.Concreto.ConcreteModuleWindow.Show(this, c);

    private void ShowConcreteSettings(Modules.Concreto.ConcreteModuleViewModel c) => Modules.Concreto.ConcreteSettingsWindow.Show(this, c);

    private void OnTitleBarPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is not (Grid or StackPanel or TextBlock))
            return;
        if (e.ClickCount == 2)
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        else if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            BeginMoveDrag(e);
    }

    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        var search = Vm?.Search;
        if (search is null)
            return;
        switch (e.Key)
        {
            case Key.Enter:
                search.RunSelected();
                e.Handled = true;
                break;
            case Key.Escape:
                search.Clear();
                Focus();
                e.Handled = true;
                break;
            case Key.Down or Key.Up when search.Results.Count > 0:
                var i = search.Selected is null ? -1 : search.Results.IndexOf(search.Selected);
                i = Math.Clamp(i + (e.Key == Key.Down ? 1 : -1), 0, search.Results.Count - 1);
                search.Selected = search.Results[i];
                e.Handled = true;
                break;
        }
    }
}
