using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;
using Reacao.Codes.Seismic;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Keys = Reacao.Codes.Seismic.Nbr15421Spectrum.Keys;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Caso sísmico gravado, para a lista da tela.</summary>
public sealed record SeismicCaseRow(string Name, string Description);

/// <summary>
/// Tela de sismo (7.2d): monta um caso sísmico por espectro de resposta. Pela NBR 15421:2006 o espectro elástico sai do
/// <see cref="Nbr15421Spectrum"/> (a_g, classe do terreno, I e o sistema da Tabela 6 com R e C_d) e é gravado por pontos
/// com escala I/R (10.2) e os parâmetros em <see cref="TabulatedSpectrum.Source"/>; o Motor aplica C_d/I aos
/// deslocamentos. Sem norma, o espectro é o dos pontos informados, com escala 1. Quem calcula é a análise modal.
/// </summary>
public sealed partial class SeismicViewModel : Document
{
    public const string Nbr15421 = "NBR15421:2006";
    public const string UserPoints = "user";

    private readonly Localizer _l;
    private readonly Action<EditCommand> _run;
    private ModelDocument _document = new();

    public SeismicViewModel(Localizer l, Action<EditCommand> run)
    {
        _l = l;
        _run = run;
        Id = "Seismic";
        CanClose = true;
        CanFloat = true;
        Title = l["seismic.title"];
        l.OnLanguageChange(this, () => Title = _l["seismic.title"]);
        Codes = [new("ABNT NBR 15421:2006", Nbr15421), new(l["seismic.code.user"], UserPoints)];
        Sites = Enum.GetValues<SiteClass>().Where(s => s != SiteClass.F).Select(s => new Choice<SiteClass>(l["seismic.site." + s], s)).ToList();
        Categories = new[] { 1, 2, 3 }.Select(c => new Choice<int>(l.Format("seismic.category." + c, Nbr15421Spectrum.ImportanceFactor(c)), c)).ToList();
        Systems = SeismicSystem.All.Select(s => new Choice<SeismicSystem>(
            $"{s.Name} (R = {s.R.ToString("0.##", l.Culture)}; Cd = {s.Cd.ToString("0.##", l.Culture)})", s)).ToList();
        DirectionRules = [new(l["seismic.directions.srss"], DirectionCombination.Srss), new(l["seismic.directions.percent30"], DirectionCombination.Percent30)];
        Clear();
    }

    public IReadOnlyList<Choice<string>> Codes { get; }

    public IReadOnlyList<Choice<SiteClass>> Sites { get; }

    public IReadOnlyList<Choice<int>> Categories { get; }

    public IReadOnlyList<Choice<SeismicSystem>> Systems { get; }

    public IReadOnlyList<Choice<DirectionCombination>> DirectionRules { get; }

    public ObservableCollection<SeismicCaseRow> Cases { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNbr))]
    private Choice<string>? _code;

    public bool IsNbr => Code?.Value != UserPoints;

    [ObservableProperty]
    private string _name = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ZoneHint))]
    private string _groundAcceleration = "";

    /// <summary>Zona da Tabela 1 (6.1) para o a_g informado.</summary>
    public string ZoneHint => TryNumber(GroundAcceleration, out var ag) && ag is > 0 and <= 0.15
        ? _l.Format("seismic.zone", new Nbr15421Spectrum(ag, SiteClass.B).Zone)
        : _l["seismic.ag.hint"];

    [ObservableProperty]
    private Choice<SiteClass>? _site;

    [ObservableProperty]
    private Choice<int>? _category;

    [ObservableProperty]
    private Choice<SeismicSystem>? _system;

    /// <summary>Espectro do usuário: uma linha por ponto, "período; aceleração" (s; m/s²).</summary>
    [ObservableProperty]
    private string _points = "";

    [ObservableProperty]
    private string _factorX = "";

    [ObservableProperty]
    private string _factorY = "";

    [ObservableProperty]
    private string _factorZ = "";

    [ObservableProperty]
    private Choice<DirectionCombination>? _directionRule;

    /// <summary>Amortecimento em % do crítico.</summary>
    [ObservableProperty]
    private string _damping = "";

    [ObservableProperty]
    private string _error = "";

    /// <summary>Curva do espectro de projeto (com a escala) no quadro do gráfico, de 0 a 4 s.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChart))]
    private IList<Avalonia.Point> _chart = [];

    public bool HasChart => Chart.Count > 0;

    /// <summary>Pico e escala do espectro do gráfico; vazio quando os dados não formam um espectro.</summary>
    [ObservableProperty]
    private string _chartCaption = "";

    public const double ChartWidth = 480, ChartHeight = 160;

    private static readonly HashSet<string> ChartInputs =
        [nameof(Code), nameof(GroundAcceleration), nameof(Site), nameof(Category), nameof(System), nameof(Points)];

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is { } name && ChartInputs.Contains(name))
            UpdateChart();
    }

    /// <summary>Redesenha a curva com os dados da tela, sem mexer na mensagem de erro.</summary>
    private void UpdateChart()
    {
        var error = Error;
        TabulatedSpectrum? s;
        try
        {
            s = IsNbr ? NbrSpectrum() : UserSpectrum();
        }
        catch (ArgumentException)
        {
            s = null;
        }

        Error = error;
        if (s is null)
        {
            Chart = [];
            ChartCaption = "";
            return;
        }

        var periods = Enumerable.Range(0, 201).Select(i => i * 0.02).ToList();
        var values = periods.Select(s.Acceleration).ToList();
        var max = values.Max();
        var top = max > 0 ? max : 1;
        Chart = periods.Select((t, i) => new Avalonia.Point(t / 4 * ChartWidth, ChartHeight * (1 - values[i] / top))).ToList();
        ChartCaption = _l.Format("seismic.chart.caption", max.ToString("0.###", _l.Culture), s.Scale.ToString("0.###", _l.Culture));
    }

    /// <summary>Lista os casos sísmicos do modelo.</summary>
    public void Refresh(ModelDocument d)
    {
        _document = d;
        Cases.Clear();
        foreach (var c in d.SeismicCases)
            Cases.Add(new SeismicCaseRow(c.Name, Describe(c)));
    }

    /// <summary>Volta a tela para um caso novo com os valores usuais.</summary>
    [RelayCommand]
    private void Clear()
    {
        var c = _l.Culture;
        Code = Codes[0];
        Name = NextName();
        GroundAcceleration = 0.05.ToString("0.###", c);
        Site = Sites.Single(s => s.Value == SiteClass.C);
        Category = Categories[0];
        System = Systems[0];
        Points = "";
        FactorX = "1";
        FactorY = "1";
        FactorZ = "0";
        DirectionRule = DirectionRules[0];
        ElfSystem = PeriodSystems[^1];
        Damping = "5";
        Error = "";
    }

    private string NextName()
    {
        var name = _l["seismic.default"];
        for (var i = 2; _document.SeismicCases.Any(s => s.Name == name); i++)
            name = $"{_l["seismic.default"]} {i}";
        return name;
    }

    /// <summary>Põe na tela o caso gravado, para mudar e gravar de novo.</summary>
    [RelayCommand]
    private void Edit(SeismicCaseRow? row)
    {
        if (row is null || _document.SeismicCases.FirstOrDefault(s => s.Name == row.Name) is not { } sc)
            return;
        var c = _l.Culture;
        Error = "";
        Name = sc.Name;
        FactorX = sc.FactorX.ToString("0.###", c);
        FactorY = sc.FactorY.ToString("0.###", c);
        FactorZ = sc.FactorZ.ToString("0.###", c);
        DirectionRule = DirectionRules.Single(r => r.Value == sc.Directions);
        Damping = (100 * sc.Damping).ToString("0.###", c);
        var p = (sc.Spectrum as ISpectrumParameters)?.Parameters;
        if (p is not null && p.TryGetValue(Keys.GroundAcceleration, out var ag) && Invariant(ag) is { } agValue)
        {
            Code = Codes[0];
            GroundAcceleration = agValue.ToString("0.###", c);
            if (p.TryGetValue(Keys.SiteClass, out var site))
                Site = Sites.FirstOrDefault(s => s.Value.ToString() == site) ?? Site;
            if (p.TryGetValue(Keys.Importance, out var imp) && Invariant(imp) is { } i)
                Category = Categories.FirstOrDefault(x => Math.Abs(Nbr15421Spectrum.ImportanceFactor(x.Value) - i) < 1e-9) ?? Category;
            if (p.TryGetValue(Keys.ResponseModification, out var r) && Invariant(r) is { } rv &&
                p.TryGetValue(Keys.DisplacementAmplification, out var cd) && Invariant(cd) is { } cdv)
                System = Systems.FirstOrDefault(x => x.Value.R == rv && x.Value.Cd == cdv) ?? System;
        }
        else if (sc.Spectrum is TabulatedSpectrum t)
        {
            Code = Codes[1];
            Points = string.Join(Environment.NewLine, t.Periods.Select((x, k) =>
                $"{x.ToString("0.###", c)}; {(t.Scale * t.Accelerations[k]).ToString("0.####", c)}"));
        }
    }

    [RelayCommand]
    private void Remove(SeismicCaseRow? row)
    {
        if (row is not null)
            _run(SeismicEdits.Remove(row.Name));
    }

    /// <summary>Grava o caso (troca o de mesmo nome), num passo do desfazer.</summary>
    [RelayCommand]
    private void Save()
    {
        Error = "";
        if (Read() is { } c)
            _run(SeismicEdits.Put(c));
    }

    private SeismicCase? Read()
    {
        var name = Name.Trim();
        if (name.Length == 0)
            return Fail<SeismicCase>("seismic.error.name");
        if (!TryNumber(FactorX, out var fx) || !TryNumber(FactorY, out var fy) || !TryNumber(FactorZ, out var fz) ||
            fx < 0 || fy < 0 || fz < 0 || fx + fy + fz == 0)
            return Fail<SeismicCase>("seismic.error.factors");
        if (!TryNumber(Damping, out var damping) || damping is <= 0 or >= 100)
            return Fail<SeismicCase>("seismic.error.damping");
        TabulatedSpectrum? spectrum;
        try
        {
            spectrum = IsNbr ? NbrSpectrum() : UserSpectrum();
        }
        catch (ArgumentException e)
        {
            Error = e.Message;
            return null;
        }

        if (spectrum is null)
            return null; // Error já preenchido

        return new SeismicCase(name, spectrum)
        {
            FactorX = fx, FactorY = fy, FactorZ = fz, Damping = damping / 100,
            Directions = DirectionRule?.Value ?? DirectionCombination.Srss,
        };
    }

    private TabulatedSpectrum? NbrSpectrum()
    {
        if (!TryNumber(GroundAcceleration, out var ag) || ag is <= 0 or > 0.15)
            return Fail<TabulatedSpectrum>("seismic.error.ag");
        var system = System?.Value ?? SeismicSystem.All[0];
        var importance = Nbr15421Spectrum.ImportanceFactor(Category?.Value ?? 1);
        var t = TabulatedSpectrum.From(new Nbr15421Spectrum(ag, Site?.Value ?? SiteClass.C) { Importance = importance, System = system });
        return new TabulatedSpectrum(t.Periods, t.Accelerations, importance / system.R) { Source = t.Source };
    }

    private TabulatedSpectrum? UserSpectrum()
    {
        var periods = new List<double>();
        var accelerations = new List<double>();
        foreach (var line in Points.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = line.Split(';', StringSplitOptions.TrimEntries);
            if (parts.Length != 2 || !TryNumber(parts[0], out var t) || !TryNumber(parts[1], out var a))
                return Fail<TabulatedSpectrum>("seismic.error.points");
            periods.Add(t);
            accelerations.Add(a);
        }

        return periods.Count == 0 ? Fail<TabulatedSpectrum>("seismic.error.points") : new TabulatedSpectrum(periods, accelerations);
    }

    private string Describe(SeismicCase sc)
    {
        var c = _l.Culture;
        var p = (sc.Spectrum as ISpectrumParameters)?.Parameters;
        string Get(string key) => p is not null && p.TryGetValue(key, out var v) ? (Invariant(v)?.ToString("0.###", c) ?? v) : "?";
        var spectrum = p is not null && p.ContainsKey(Keys.GroundAcceleration)
            ? _l.Format("seismic.row.nbr", Get(Keys.Zone), Get(Keys.GroundAcceleration), Get(Keys.SiteClass), Get(Keys.Importance),
                Get(Keys.ResponseModification), Get(Keys.DisplacementAmplification))
            : _l.Format("seismic.row.user", (sc.Spectrum as TabulatedSpectrum)?.Periods.Count ?? 0);
        return _l.Format("seismic.row", spectrum, sc.FactorX.ToString("0.##", c), sc.FactorY.ToString("0.##", c),
            sc.FactorZ.ToString("0.##", c), _l["seismic.directions." + (sc.Directions == DirectionCombination.Srss ? "srss" : "percent30")],
            (100 * sc.Damping).ToString("0.##", c));
    }

    private T? Fail<T>(string key) where T : class
    {
        Error = _l[key];
        return null;
    }

    private static double? Invariant(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;

    private static bool TryNumber(string text, out double value) =>
        double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
}
