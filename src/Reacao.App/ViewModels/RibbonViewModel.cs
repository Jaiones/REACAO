using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reacao.App.Commands;
using Reacao.App.Localization;

namespace Reacao.App.ViewModels;

/// <summary>Item do menu ▾ de um botão da faixa.</summary>
public sealed record RibbonMenuItem(string Label, IRelayCommand Run, string? Icon);

/// <summary>Botão da faixa ou da barra de acesso rápido, montado a partir de um <see cref="AppCommand"/>.</summary>
public sealed partial class RibbonButtonViewModel : ObservableObject
{
    private readonly CommandRegistry _registry;

    private readonly Localizer _l;

    public RibbonButtonViewModel(AppCommand command, CommandRegistry registry, Localizer l)
    {
        _registry = registry;
        _l = l;
        Command = command;
        Label = l[command.LabelKey];
        RunCommand = new RelayCommand(() => _registry.Run(Command.Id), () => _registry.CanRun(Command));
        MenuItems = BuildMenu();
    }

    private IReadOnlyList<RibbonMenuItem> BuildMenu() => Command.DynamicMenu is { } dynamic
        ? dynamic().Select(m => new RibbonMenuItem(m.Label, new RelayCommand(m.Run), null)).ToList()
        : Command.Menu.Select(m => new RibbonMenuItem(_l[m.LabelKey], new RelayCommand(m.Run, () => _registry.CanRun(Command)), m.Icon)).ToList();

    /// <summary>Itens do menu ▾ (vazio para os botões comuns).</summary>
    public IReadOnlyList<RibbonMenuItem> MenuItems { get; private set; }

    public bool HasMenu => MenuItems.Count > 0;

    /// <summary>Botão grande que só abre o menu (sem seta ao lado).</summary>
    public bool IsMenuOnly => Command.MenuOnly && HasMenu;

    public bool HasArrow => HasMenu && !Command.MenuOnly;

    public AppCommand Command { get; }

    public string Id => Command.Id;

    public string Label { get; }

    public string Icon => Command.Icon;

    public string Tooltip => BuildTooltip(Command, _l);

    public bool IsLarge => Command.Size == CommandSize.Large;

    public bool IsEnabled => _registry.CanRun(Command);

    /// <summary>Reavalia a condição de uso e a dica (depois de uma edição, abrir ou salvar).</summary>
    public void Refresh()
    {
        if (Command.DynamicMenu is not null)
        {
            MenuItems = BuildMenu();
            OnPropertyChanged(nameof(MenuItems));
            OnPropertyChanged(nameof(HasMenu));
            OnPropertyChanged(nameof(HasArrow));
        }

        RunCommand.NotifyCanExecuteChanged();
        foreach (var m in MenuItems)
            m.Run.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(IsEnabled));
        OnPropertyChanged(nameof(Tooltip));
    }

    public bool IsPlanned => Command.Status == CommandStatus.Planned;

    /// <summary>Etiqueta da versão, só nos comandos futuros (por exemplo "v0.4").</summary>
    public string? VersionTag => IsPlanned ? "v" + Command.AvailableIn : null;

    public IRelayCommand RunCommand { get; }

    internal static string BuildTooltip(AppCommand c, Localizer l)
    {
        var head = l[c.LabelKey];
        var body = c.Status switch
        {
            CommandStatus.Ready when c.TooltipKey is not null && l.Has(c.TooltipKey) => l[c.TooltipKey],
            CommandStatus.Ready => "",
            CommandStatus.InDevelopment => l.Format("status.inDevelopment", c.AvailableIn),
            _ => l.Format("status.planned", c.AvailableIn),
        };
        var gesture = c.Gesture is null ? "" : $" ({c.Gesture})";
        if (c.Status == CommandStatus.Ready && c.Detail?.Invoke() is { Length: > 0 } detail)
            body = detail;
        return body.Length == 0 ? head + gesture : $"{head}{gesture}\n{body}";
    }
}

/// <summary>Grupo de comandos dentro de uma aba.</summary>
public sealed class RibbonGroupViewModel(string key, string header, IReadOnlyList<RibbonButtonViewModel> items)
{
    public string Key { get; } = key;

    public string Header { get; } = header;

    public IReadOnlyList<RibbonButtonViewModel> LargeItems { get; } = items.Where(i => i.IsLarge).ToList();

    public IReadOnlyList<RibbonButtonViewModel> SmallItems { get; } = items.Where(i => !i.IsLarge).ToList();

    public IReadOnlyList<RibbonButtonViewModel> Items { get; } = items;

    /// <summary>O grupo inteiro é de uma versão futura.</summary>
    public bool IsPlanned => Items.All(i => i.IsPlanned);
}

/// <summary>Aba da faixa.</summary>
public sealed partial class RibbonTabViewModel(RibbonTab tab, string header, IReadOnlyList<RibbonGroupViewModel> groups) : ObservableObject
{
    public RibbonTab Tab { get; } = tab;

    public string Header { get; } = header;

    public IReadOnlyList<RibbonGroupViewModel> Groups { get; } = groups;

    [ObservableProperty]
    private bool _isSelected;

    /// <summary>Falso nas abas além de Arquivo enquanto não há projeto aberto.</summary>
    [ObservableProperty]
    private bool _isEnabled = true;
}

/// <summary>
/// Faixa de abas pelo fluxo de trabalho, montada do registro de comandos.
/// Remonta ao trocar o idioma ou a opção "Mostrar recursos futuros".
/// </summary>
public sealed partial class RibbonViewModel : ObservableObject
{
    private readonly CommandRegistry _registry;
    private readonly Localizer _l;
    private bool _showFuture;

    public RibbonViewModel(CommandRegistry registry, Localizer l, bool showFuture)
    {
        _registry = registry;
        _l = l;
        _showFuture = showFuture;
        Rebuild(RibbonTab.Model);
        _registry.Ran += _ => IsPeeking = false;
        _l.LanguageChanged += (_, _) => Rebuild(SelectedTab?.Tab ?? RibbonTab.Model);
    }

    public ObservableCollection<RibbonTabViewModel> Tabs { get; } = [];

    public ObservableCollection<RibbonButtonViewModel> QuickAccess { get; } = [];

    [ObservableProperty]
    private RibbonTabViewModel? _selectedTab;

    public bool ShowFuture
    {
        get => _showFuture;
        set
        {
            if (SetProperty(ref _showFuture, value))
                Rebuild(SelectedTab?.Tab ?? RibbonTab.Model);
        }
    }

    /// <summary>
    /// Faixa de comandos recolhida (só as abas): em tela baixa (1366 × 768 a 125 % ou 150 %) os 82 pontos da faixa tiram
    /// espaço do 3D. Com ela recolhida, clicar numa aba abre a faixa até rodar um comando ou clicar na aba de novo.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBandVisible))]
    private bool _isCollapsed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBandVisible))]
    private bool _isPeeking;

    public bool IsBandVisible => !IsCollapsed || IsPeeking;

    /// <summary>Seta do botão de recolher: para cima recolhe, para baixo mostra.</summary>
    public string CollapseGlyph => IsCollapsed ? "▾" : "▴";

    partial void OnIsCollapsedChanged(bool value) => OnPropertyChanged(nameof(CollapseGlyph));

    // Escolha do usuário pelo botão: depois dela, a altura da janela não recolhe nem abre mais sozinha.
    private bool _userChose;

    [RelayCommand]
    private void ToggleCollapsed()
    {
        _userChose = true;
        IsPeeking = false;
        IsCollapsed = !IsCollapsed;
    }

    /// <summary>Altura útil da janela, em pontos: abaixo de <see cref="LowHeight"/> a faixa recolhe sozinha (e volta acima).</summary>
    public void FitHeight(double height)
    {
        if (!_userChose)
            IsCollapsed = height < LowHeight;
    }

    /// <summary>Altura abaixo da qual a faixa recolhe: 1366 × 768 a 125 % dá cerca de 580 pontos úteis.</summary>
    public const double LowHeight = 640;

    [RelayCommand]
    private void SelectTab(RibbonTabViewModel tab)
    {
        if (IsCollapsed)
            IsPeeking = !(IsPeeking && SelectedTab == tab);
        SelectedTab = tab;
    }

    /// <summary>Seleciona a aba pelo tipo.</summary>
    public void Select(RibbonTab tab) => SelectedTab = Tabs.First(t => t.Tab == tab);

    partial void OnSelectedTabChanged(RibbonTabViewModel? oldValue, RibbonTabViewModel? newValue)
    {
        if (oldValue is not null)
            oldValue.IsSelected = false;
        if (newValue is not null)
            newValue.IsSelected = true;
    }

    /// <summary>
    /// Início do programa: só a aba Arquivo, até começar um projeto novo, abrir um arquivo ou o exemplo. Ao destravar,
    /// vai para a aba Modelo.
    /// </summary>
    public bool IsLocked
    {
        get => _registry.Locked;
        set
        {
            if (_registry.Locked == value)
                return;
            _registry.Locked = value;
            ApplyLock();
            Select(value ? RibbonTab.File : RibbonTab.Model);
            RefreshState();
            OnPropertyChanged();
        }
    }

    private void ApplyLock()
    {
        foreach (var t in Tabs)
            t.IsEnabled = !_registry.Locked || t.Tab == RibbonTab.File;
    }

    /// <summary>Reavalia todos os botões (condição de uso e dicas).</summary>
    public void RefreshState()
    {
        foreach (var b in Tabs.SelectMany(t => t.Groups).SelectMany(g => g.Items).Concat(QuickAccess))
            b.Refresh();
    }

    private void Rebuild(RibbonTab selected)
    {
        Tabs.Clear();
        foreach (var tab in Enum.GetValues<RibbonTab>())
        {
            var groups = _registry.All
                .Where(c => c.Tab == tab && c.InRibbon && (_showFuture || c.Status != CommandStatus.Planned))
                .GroupBy(c => c.Group)
                .Select(g => new RibbonGroupViewModel(g.Key, _l[g.Key],
                    g.Select(c => new RibbonButtonViewModel(c, _registry, _l)).ToList()))
                .ToList();
            Tabs.Add(new RibbonTabViewModel(tab, _l["tab." + tab.ToString().ToLowerInvariant()], groups));
        }

        QuickAccess.Clear();
        foreach (var c in _registry.All.Where(c => c.InQuickAccess))
            QuickAccess.Add(new RibbonButtonViewModel(c, _registry, _l));

        ApplyLock();
        SelectedTab = null;
        Select(_registry.Locked ? RibbonTab.File : selected);
    }
}
