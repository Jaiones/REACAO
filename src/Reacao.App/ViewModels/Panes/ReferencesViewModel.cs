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
/// Eixos ou níveis (itens 11 e 12 da avaliação; separados na avaliação de 06/12, item 3): gerador com a nomenclatura e
/// os espaçamentos ("3x6 5"), prévia do que vai ser criado e uma só edição (com desfazer). A tela de eixos troca só os
/// eixos e a de níveis só os níveis; cada botão da faixa abre a sua.
/// </summary>
public sealed partial class ReferencesViewModel : Document
{
    private readonly Func<EditCommand, bool> _execute;
    private ModelDocument _document = ModelDocument.Empty();

    public ReferencesViewModel(Localizer l, Func<EditCommand, bool> execute, bool levels)
    {
        L = l;
        _execute = execute;
        IsLevels = levels;
        Id = levels ? "References.Levels" : "References.Axes";
        CanClose = true;
        CanFloat = true;
        Title = l[TitleKey];
        AxesX = new GeneratorGroup(this, NamingStyle.Numbers, "1", "3x6");
        AxesY = new GeneratorGroup(this, NamingStyle.Letters, "A", "3x6");
        LevelsGroup = new GeneratorGroup(this, NamingStyle.Prefixed, "1", "3") { Prefix = L["refs.levelPrefix"] };
        BuildStyles();
        L.OnLanguageChange(this, () =>
        {
            Title = L[TitleKey];
            BuildStyles();
        });
    }

    public Localizer L { get; }

    /// <summary>Tela de níveis (falso: de eixos).</summary>
    public bool IsLevels { get; }

    public bool IsAxes => !IsLevels;

    public string TitleKey => IsLevels ? "refs.title.levels" : "refs.title.axes";

    public string Intro => L[IsLevels ? "refs.intro.levels" : "refs.intro.axes"];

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

    /// <summary>Ângulo dos eixos (graus, anti-horário visto de +Z), em torno do cruzamento das duas origens (5.4d).</summary>
    [ObservableProperty]
    private double _angle;

    partial void OnAngleChanged(double value) => UpdatePreview();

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
        // A outra metade fica como está no modelo.
        if (IsLevels)
        {
            var z = Positions(LevelsGroup, out error);
            if (error is not null)
                return null;
            return (_document.GridAxes, ReferenceGenerator.Levels(z, LevelsGroup.Style!.Value, LevelsGroup.First, LevelsGroup.Prefix, GroundName).ToList());
        }

        var x = AxesX.Enabled ? Positions(AxesX, out error) : [];
        if (error is not null)
            return null;
        var y = AxesY.Enabled ? Positions(AxesY, out error) : [];
        if (error is not null)
            return null;

        // Extensão: o retângulo dos eixos e do modelo (nos eixos girados), mais 1 m.
        var (cx, cy) = (AxesX.Origin, AxesY.Origin);
        var local = ReferenceGenerator.Rotate(_document.Nodes.Values.Select(n => new GridAxis("", n.X, n.Y, n.X, n.Y)).ToList(), -Angle, cx, cy);
        var xs = x.Concat(local.Select(n => n.StartX)).DefaultIfEmpty(0).ToList();
        var ys = y.Concat(local.Select(n => n.StartY)).DefaultIfEmpty(0).ToList();
        double x0 = xs.Min() - 1, x1 = xs.Max() + 1, y0 = ys.Min() - 1, y1 = ys.Max() + 1;
        if (AxesX.Enabled)
            axes.AddRange(ReferenceGenerator.Axes(true, x, y0, y1, AxesX.Style!.Value, AxesX.First, AxesX.Prefix));
        if (AxesY.Enabled)
            axes.AddRange(ReferenceGenerator.Axes(false, y, x0, x1, AxesY.Style!.Value, AxesY.First, AxesY.Prefix));
        axes = ReferenceGenerator.Rotate(axes, Angle, cx, cy).ToList();
        levels.AddRange(_document.Levels);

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
        Message = ok ? L.Format(IsLevels ? "refs.applied.levels" : "refs.applied.axes", IsLevels ? g.Levels.Count : g.Axes.Count) : "";
        return ok;
    }

    /// <summary>Apaga todos os eixos (ou todos os níveis, na tela de níveis).</summary>
    [RelayCommand]
    public void Clear()
    {
        if (_execute(IsLevels ? ReferenceGenerator.SetReferences(_document.GridAxes, []) : ReferenceGenerator.SetReferences([], _document.Levels)))
            Message = L[IsLevels ? "refs.cleared.levels" : "refs.cleared.axes"];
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
