using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;
using Reacao.App.Services;
using Reacao.Editor.Results;
using Reacao.OpenSees;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Opção do seletor de motor, com a explicação curta.</summary>
public sealed record EngineChoice(AnalysisEngine Mode, string Label, string Description);

/// <summary>
/// Motores de cálculo (issue #46): o seletor Reação, OpenSees ou Comparação e o painel do OpenSees — situação da
/// instalação, caminho do Python, versão nova e instalar ou atualizar, só depois de mostrar os termos de uso e o usuário
/// aceitar (ADR 0080, decisão 13). Nada do OpenSees vem com o Reação.
/// </summary>
public sealed partial class EnginesViewModel : Document
{
    private readonly Func<IOpenSeesService> _service;
    private readonly Action<AnalysisEngine, string?> _persist;
    private OpenSeesTerms? _shownTerms;

    /// <param name="persist">Grava o motor e o caminho do Python nas preferências.</param>
    public EnginesViewModel(Localizer l, Func<IOpenSeesService> service, AnalysisEngine mode, string? python, Action<AnalysisEngine, string?> persist)
    {
        L = l;
        _service = service;
        _persist = persist;
        _python = python ?? "";
        Id = "Engines";
        CanClose = true;
        CanFloat = true;
        BuildChoices();
        _selected = Choices.First(c => c.Mode == mode);
        Title = l["engines.title"];
        L.LanguageChanged += (_, _) =>
        {
            var keep = Selected.Mode;
            BuildChoices();
            Selected = Choices.First(c => c.Mode == keep);
            Title = L["engines.title"];
            Describe();
        };
        Describe();
    }

    public Localizer L { get; }

    public ObservableCollection<EngineChoice> Choices { get; } = [];

    [ObservableProperty]
    private EngineChoice _selected;

    public AnalysisEngine Mode => Selected.Mode;

    /// <summary>Caminho do Python; vazio procura sozinho.</summary>
    [ObservableProperty]
    private string _python;

    /// <summary>Instalação localizada (com ou sem o OpenSeesPy); nula antes de procurar ou sem Python.</summary>
    [ObservableProperty]
    private OpenSeesInstallation? _installation;

    [ObservableProperty]
    private bool _located;

    [ObservableProperty]
    private string _status = "";

    [ObservableProperty]
    private string _pythonVersion = "—";

    [ObservableProperty]
    private string _packageVersion = "—";

    [ObservableProperty]
    private string _openSeesVersion = "—";

    [ObservableProperty]
    private string _update = "";

    /// <summary>Mensagens da última busca, verificação ou instalação.</summary>
    public ObservableCollection<string> Notes { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    private bool _isBusy;

    public bool IsIdle => !IsBusy;

    // Termos de uso, mostrados antes de instalar.
    [ObservableProperty]
    private bool _termsVisible;

    [ObservableProperty]
    private string _termsSummary = "";

    [ObservableProperty]
    private string _termsText = "";

    public string TermsUrl => OpenSeesLicense.Url;

    /// <summary>O OpenSees pode rodar modelos.</summary>
    public bool IsUsable => Installation?.IsUsable == true;

    partial void OnSelectedChanged(EngineChoice value) => _persist(value.Mode, Python);

    partial void OnPythonChanged(string value) => _persist(Selected.Mode, value);

    partial void OnInstallationChanged(OpenSeesInstallation? value)
    {
        OnPropertyChanged(nameof(IsUsable));
        Describe();
    }

    /// <summary>Procura o Python e o OpenSeesPy (no caminho dado ou nos usuais).</summary>
    [RelayCommand]
    public async Task LocateAsync()
    {
        if (IsBusy)
            return;
        IsBusy = true;
        try
        {
            var r = await _service().LocateAsync(Python);
            Located = true;
            Installation = r.Installation;
            Describe();
            Show(r.Diagnostics);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Procura só se ainda não procurou; devolve a instalação utilizável ou nula.</summary>
    public async Task<OpenSeesInstallation?> EnsureAsync()
    {
        if (!Located)
            await LocateAsync();
        return IsUsable ? Installation : null;
    }

    [RelayCommand]
    public async Task CheckUpdateAsync()
    {
        if (IsBusy)
            return;
        IsBusy = true;
        try
        {
            var r = await _service().CheckForUpdateAsync(Installation);
            Update = r.Latest is null ? L["engines.update.unknown"]
                : r.NewerAvailable ? L.Format("engines.update.newer", r.Latest, r.Installed ?? "—")
                : L.Format("engines.update.current", r.Latest);
            Show(r.Diagnostics);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Primeiro passo de instalar ou atualizar: busca e mostra os termos de uso.</summary>
    [RelayCommand]
    public async Task ShowTermsAsync()
    {
        if (IsBusy)
            return;
        if (Installation is null || Installation.IsExecutable)
        {
            Notes.Clear();
            Notes.Add(L["engines.install.needPython"]);
            return;
        }

        IsBusy = true;
        try
        {
            _shownTerms = await _service().FetchTermsAsync();
            TermsSummary = L.Language.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? _shownTerms.SummaryEnUs : _shownTerms.SummaryPtBr;
            TermsText = _shownTerms.FullText ?? L["engines.terms.offline"];
            TermsVisible = true;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public void DeclineTerms()
    {
        TermsVisible = false;
        _shownTerms = null;
        Notes.Clear();
        Notes.Add(L["engines.terms.declined"]);
    }

    /// <summary>O usuário leu e aceitou os termos mostrados: instala ou atualiza pelo pip.</summary>
    [RelayCommand]
    public async Task AcceptAndInstallAsync()
    {
        if (IsBusy || _shownTerms is null || Installation is null)
            return;
        var acceptance = OpenSeesLicense.Accept(_shownTerms, DateTimeOffset.Now);
        TermsVisible = false;
        IsBusy = true;
        Status = L["engines.installing"];
        try
        {
            var r = await _service().InstallOrUpdateAsync(Installation, acceptance);
            if (r.Located?.Installation is { } inst)
                Installation = inst;
            Show(r.Diagnostics);
            Notes.Insert(0, r.Succeeded ? L["engines.install.done"] : L["engines.install.failed"]);
        }
        finally
        {
            IsBusy = false;
            Describe();
        }
    }

    private void Show(IEnumerable<Reacao.Core.Diagnostics.Diagnostic> diagnostics)
    {
        Notes.Clear();
        foreach (var d in diagnostics)
            Notes.Add(BridgeDiagnostics.Text(d, L.Language));
    }

    private void Describe()
    {
        var i = Installation;
        PythonVersion = i?.PythonVersion ?? "—";
        PackageVersion = i?.PackageVersion ?? "—";
        OpenSeesVersion = i?.OpenSeesVersion ?? "—";
        Status = !Located ? L["engines.status.unknown"]
            : i is null ? L["engines.status.noPython"]
            : i.IsUsable ? L.Format("engines.status.ready", i.OpenSeesVersion!)
            : i.PackageVersion is null ? L["engines.status.notInstalled"]
            : L["engines.status.broken"];
    }

    private void BuildChoices()
    {
        Choices.Clear();
        foreach (var m in Enum.GetValues<AnalysisEngine>())
        {
            var key = "engines.mode." + m.ToString().ToLowerInvariant();
            Choices.Add(new EngineChoice(m, L[key], L[key + ".hint"]));
        }
    }
}
