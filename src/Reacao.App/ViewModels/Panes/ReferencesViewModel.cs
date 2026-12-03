using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Linha da lista de eixos ou níveis gerados (nome e posição em texto).</summary>
public sealed record ReferenceRow(string Name, string Position);

/// <summary>Um grupo do gerador (eixos em X, eixos em Y ou níveis): nomenclatura, primeiro nome, origem e espaçamentos.</summary>
public sealed partial class GeneratorGroup(ReferencesViewModel owner, NamingStyle style, string first, string spacings) : ObservableObject
{
    [ObservableProperty]
    private Choice<NamingStyle>? _style;

    [ObservableProperty]
    private string _first = first;

    [ObservableProperty]
    private string _prefix = "";

    [ObservableProperty]
    private double _origin;

    [ObservableProperty]
    private string _spacings = spacings;

    [ObservableProperty]
    private bool _enabled = true;

    public NamingStyle InitialStyle { get; } = style;

    public bool IsPrefixed => Style?.Value == NamingStyle.Prefixed;

    partial void OnStyleChanged(Choice<NamingStyle>? value)
    {
        OnPropertyChanged(nameof(IsPrefixed));
        owner.UpdatePreview();
    }

    partial void OnFirstChanged(string value) => owner.UpdatePreview();

    partial void OnPrefixChanged(string value) => owner.UpdatePreview();

    partial void OnOriginChanged(double value) => owner.UpdatePreview();

    partial void OnSpacingsChanged(string value) => owner.UpdatePreview();

    partial void OnEnabledChanged(bool value) => owner.UpdatePreview();
}

/// <summary>
/// Eixos e níveis (itens 11 e 12 da avaliação): gerador com a nomenclatura e os espaçamentos ("3x6 5"), para os eixos
/// nas duas direções e para os níveis, prévia do que vai ser criado e uma só edição (com desfazer) que troca os eixos e
/// os níveis do modelo. Os dois botões da faixa (Eixos e Níveis) abrem esta tela.
/// </summary>
public sealed partial class ReferencesViewModel : Document
{
    private readonly Func<EditCommand, bool> _execute;
    private ModelDocument _document = ModelDocument.Empty();

    public ReferencesViewModel(Localizer l, Func<EditCommand, bool> execute)
    {
        L = l;
        _execute = execute;
        Id = "References";
        CanClose = true;
        CanFloat = true;
        Title = l["refs.title"];
        AxesX = new GeneratorGroup(this, NamingStyle.Numbers, "1", "3x6");
        AxesY = new GeneratorGroup(this, NamingStyle.Letters, "A", "3x6");
        LevelsGroup = new GeneratorGroup(this, NamingStyle.Prefixed, "1", "3") { Prefix = L["refs.levelPrefix"] };
        BuildStyles();
        L.LanguageChanged += (_, _) =>
        {
            Title = L["refs.title"];
            BuildStyles();
        };
    }

    public Localizer L { get; }

    public ObservableCollection<Choice<NamingStyle>> Styles { get; } = [];

    /// <summary>Eixos paralelos a Y, nas posições em X (1, 2, 3…).</summary>
    public GeneratorGroup AxesX { get; }

    /// <summary>Eixos paralelos a X, nas posições em Y (A, B, C…).</summary>
    public GeneratorGroup AxesY { get; }

    public GeneratorGroup LevelsGroup { get; }

    /// <summary>Nome do primeiro nível (ex.: "Térreo"); vazio usa a nomenclatura.</summary>
    [ObservableProperty]
    private string _groundName = "";

    partial void OnGroundNameChanged(string value) => UpdatePreview();

    public ObservableCollection<ReferenceRow> PreviewAxes { get; } = [];

    public ObservableCollection<ReferenceRow> PreviewLevels { get; } = [];

    public ObservableCollection<ReferenceRow> CurrentAxes { get; } = [];

    public ObservableCollection<ReferenceRow> CurrentLevels { get; } = [];

    [ObservableProperty]
    private string _error = "";

    [ObservableProperty]
    private string _message = "";

    public bool CanApply => Error.Length == 0;

    partial void OnErrorChanged(string value) => OnPropertyChanged(nameof(CanApply));

    public void Refresh(ModelDocument d)
    {
        _document = d;
        var c = L.Culture;
        CurrentAxes.Clear();
        foreach (var a in d.GridAxes)
            CurrentAxes.Add(new ReferenceRow(a.Name, Describe(a, c)));
        CurrentLevels.Clear();
        foreach (var v in d.Levels)
            CurrentLevels.Add(new ReferenceRow(v.Name, Signed(v.Elevation, c)));
        UpdatePreview();
    }

    /// <summary>O que o gerador vai criar, com as extensões pelo modelo (1 m além das pontas).</summary>
    public (IReadOnlyList<GridAxis> Axes, IReadOnlyList<Level> Levels)? Generate(out string? error)
    {
        error = null;
        if (AxesX?.Style is null || AxesY?.Style is null || LevelsGroup?.Style is null)
            return ([], []); // ainda montando a tela
        var axes = new List<GridAxis>();
        var levels = new List<Level>();
        var x = AxesX.Enabled ? Positions(AxesX, out error) : [];
        if (error is not null)
            return null;
        var y = AxesY.Enabled ? Positions(AxesY, out error) : [];
        if (error is not null)
            return null;
        var z = LevelsGroup.Enabled ? Positions(LevelsGroup, out error) : [];
        if (error is not null)
            return null;

        // Extensão: o retângulo dos eixos e do modelo, mais 1 m.
        var xs = x.Concat(_document.Nodes.Values.Select(n => n.X)).DefaultIfEmpty(0).ToList();
        var ys = y.Concat(_document.Nodes.Values.Select(n => n.Y)).DefaultIfEmpty(0).ToList();
        double x0 = xs.Min() - 1, x1 = xs.Max() + 1, y0 = ys.Min() - 1, y1 = ys.Max() + 1;
        if (AxesX.Enabled)
            axes.AddRange(ReferenceGenerator.Axes(true, x, y0, y1, AxesX.Style!.Value, AxesX.First, AxesX.Prefix));
        if (AxesY.Enabled)
            axes.AddRange(ReferenceGenerator.Axes(false, y, x0, x1, AxesY.Style!.Value, AxesY.First, AxesY.Prefix));
        if (LevelsGroup.Enabled)
            levels.AddRange(ReferenceGenerator.Levels(z, LevelsGroup.Style!.Value, LevelsGroup.First, LevelsGroup.Prefix, GroundName));

        if (ReferenceGenerator.Duplicate(axes.Select(a => a.Name)) is { } dup)
        {
            error = L.Format("refs.duplicate", dup);
            return null;
        }

        return (axes, levels);
    }

    public void UpdatePreview()
    {
        PreviewAxes.Clear();
        PreviewLevels.Clear();
        if (Generate(out var error) is not { } g)
        {
            Error = error ?? "";
            return;
        }

        Error = "";
        var c = L.Culture;
        foreach (var a in g.Axes)
            PreviewAxes.Add(new ReferenceRow(a.Name, Describe(a, c)));
        foreach (var v in g.Levels)
            PreviewLevels.Add(new ReferenceRow(v.Name, Signed(v.Elevation, c)));
    }

    [RelayCommand]
    private void Generate() => Apply();

    /// <summary>Troca os eixos e os níveis do modelo pelos gerados (uma edição, com desfazer).</summary>
    public bool Apply()
    {
        if (Generate(out var error) is not { } g)
        {
            Error = error ?? "";
            return false;
        }

        var ok = _execute(ReferenceGenerator.SetReferences(g.Axes, g.Levels));
        Message = ok ? L.Format("refs.applied", g.Axes.Count, g.Levels.Count) : "";
        return ok;
    }

    /// <summary>Apaga todos os eixos e níveis.</summary>
    [RelayCommand]
    public void Clear()
    {
        if (_execute(ReferenceGenerator.SetReferences([], [])))
            Message = L["refs.cleared"];
    }

    private static List<double> Positions(GeneratorGroup g, out string? error)
    {
        var (spacings, e) = ReferenceGenerator.ParseSpacings(g.Spacings);
        error = e;
        return spacings is null ? [] : ReferenceGenerator.Positions(g.Origin, spacings).ToList();
    }

    private static string Describe(GridAxis a, CultureInfo c) => Math.Abs(a.StartX - a.EndX) < 1e-9
        ? $"X = {a.StartX.ToString("0.00", c)}"
        : Math.Abs(a.StartY - a.EndY) < 1e-9 ? $"Y = {a.StartY.ToString("0.00", c)}"
        : $"({a.StartX.ToString("0.##", c)}; {a.StartY.ToString("0.##", c)}) → ({a.EndX.ToString("0.##", c)}; {a.EndY.ToString("0.##", c)})";

    private static string Signed(double z, CultureInfo c) => (z >= 0 ? "+" : "") + z.ToString("0.00", c);

    private void BuildStyles()
    {
        Styles.Clear();
        foreach (var s in Enum.GetValues<NamingStyle>())
            Styles.Add(new Choice<NamingStyle>(L["refs.style." + s], s));
        foreach (var g in new[] { AxesX, AxesY, LevelsGroup })
            g.Style = Styles.First(x => x.Value == (g.Style?.Value ?? g.InitialStyle));
    }
}
