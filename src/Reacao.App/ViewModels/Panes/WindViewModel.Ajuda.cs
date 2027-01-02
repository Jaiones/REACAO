using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reacao.App.Views.Controls;

namespace Reacao.App.ViewModels.Panes;

/// <summary>
/// Ajudas da tela de vento: mapa do Brasil para escolher o local, S1 pela situação do terreno (plano, vale ou talude
/// com z, d e θ), Cpi por situação das aberturas, e a figura e o texto de cada opção escolhida.
/// </summary>
public sealed partial class WindViewModel
{
    private bool _syncing;

    public IReadOnlyList<IsoplethLine> Isopleths => BrazilMap.Isopleths;

    public IReadOnlyList<Choice<string>> S1Modes => _s1Modes ??=
        new[] { "flat", "valley", "slope", "custom" }.Select(m => new Choice<string>(_l["wind.s1.mode." + m], m)).ToList();

    private IReadOnlyList<Choice<string>>? _s1Modes;

    public IReadOnlyList<Choice<string>> CpiPresets => _cpiPresets ??=
        new[] { "two", "four", "custom" }.Select(m => new Choice<string>(_l["wind.cpi.preset." + m], m)).ToList();

    private IReadOnlyList<Choice<string>>? _cpiPresets;

    /// <summary>
    /// Capitais (latitude e longitude do centro, em graus, arredondadas a 0,01°): escolher uma marca o ponto no mapa e
    /// lê o V0 nas isopletas, como o clique. Sem local escolhido o V0 fica vazio (nunca adotado sozinho).
    /// </summary>
    public IReadOnlyList<Choice<(double Lon, double Lat)>> Capitals { get; } = new (string Name, double Lat, double Lon)[]
    {
        ("Aracaju (SE)", -10.91, -37.07), ("Belém (PA)", -1.46, -48.49), ("Belo Horizonte (MG)", -19.92, -43.94),
        ("Boa Vista (RR)", 2.82, -60.67), ("Brasília (DF)", -15.79, -47.88), ("Campo Grande (MS)", -20.47, -54.62),
        ("Cuiabá (MT)", -15.60, -56.10), ("Curitiba (PR)", -25.43, -49.27), ("Florianópolis (SC)", -27.60, -48.55),
        ("Fortaleza (CE)", -3.73, -38.53), ("Goiânia (GO)", -16.69, -49.26), ("João Pessoa (PB)", -7.12, -34.86),
        ("Macapá (AP)", 0.03, -51.07), ("Maceió (AL)", -9.67, -35.74), ("Manaus (AM)", -3.12, -60.02),
        ("Natal (RN)", -5.79, -35.21), ("Palmas (TO)", -10.18, -48.33), ("Porto Alegre (RS)", -30.03, -51.23),
        ("Porto Velho (RO)", -8.76, -63.90), ("Recife (PE)", -8.05, -34.88), ("Rio Branco (AC)", -9.97, -67.81),
        ("Rio de Janeiro (RJ)", -22.91, -43.17), ("Salvador (BA)", -12.97, -38.50), ("São Luís (MA)", -2.53, -44.30),
        ("São Paulo (SP)", -23.55, -46.63), ("Teresina (PI)", -5.09, -42.80), ("Vitória (ES)", -20.32, -40.34),
    }.Select(c => new Choice<(double Lon, double Lat)>(c.Name, (c.Lon, c.Lat))).ToList();

    [ObservableProperty]
    private Choice<(double Lon, double Lat)>? _capital;

    partial void OnCapitalChanged(Choice<(double Lon, double Lat)>? value)
    {
        if (value is not null)
            Mark(value.Value, value.Label);
    }

    [ObservableProperty]
    private (double Lon, double Lat)? _mapMarker;

    [ObservableProperty]
    private string _mapPlace = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSlope), nameof(S1Figure), nameof(S1Help))]
    private Choice<string>? _s1Mode;

    [ObservableProperty]
    private string _slopeZ = "";

    [ObservableProperty]
    private string _slopeD = "";

    [ObservableProperty]
    private string _slopeTheta = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CpiFigure), nameof(CpiHelp))]
    private Choice<string>? _cpiPreset;

    public bool IsSlope => S1Mode?.Value == "slope";

    public string CategoryFigure => "category." + (Category?.Value ?? "II");

    public string CategoryHelp => _l["wind.help.category." + (Category?.Value ?? "II")];

    public string ClassFigure => "class." + (BuildingClass?.Value ?? "auto");

    public string ClassHelp => _l["wind.help.class." + (BuildingClass?.Value ?? "auto")];

    public string S1Figure => "s1." + (S1Mode?.Value ?? "flat");

    public string S1Help => _l["wind.help.s1." + (S1Mode?.Value ?? "flat")];

    public string CpiFigure => "cpi." + (CpiPreset?.Value ?? "custom");

    public string CpiHelp => _l["wind.help.cpi." + (CpiPreset?.Value ?? "custom")];

    partial void OnCategoryChanged(Choice<string>? value)
    {
        OnPropertyChanged(nameof(CategoryFigure));
        OnPropertyChanged(nameof(CategoryHelp));
    }

    partial void OnBuildingClassChanged(Choice<string?>? value)
    {
        OnPropertyChanged(nameof(ClassFigure));
        OnPropertyChanged(nameof(ClassHelp));
    }

    /// <summary>Clique no mapa: marca o ponto, diz o estado e as coordenadas e preenche o V0 lido nas isopletas.</summary>
    [RelayCommand]
    private void PickMap((double Lon, double Lat) point) => Mark(point, null);

    /// <summary>Marca o ponto e lê o V0; <paramref name="name"/> (a capital) troca o estado do contorno, grosseiro no litoral.</summary>
    private void Mark((double Lon, double Lat) point, string? name)
    {
        MapMarker = point;
        double? v0;
        try
        {
            v0 = Code(Edition?.Value).BasicSpeedAt(point.Lon, point.Lat);
        }
        catch (NotSupportedException)
        {
            v0 = null; // edição sem mapa digitalizado: o V0 continua digitado
        }

        var uf = BrazilMap.StateAt(point.Lon, point.Lat);
        if (uf is null && v0 is null && name is null)
        {
            MapPlace = _l["wind.map.outside"];
            return;
        }

        var c = _l.Culture;
        var place = _l.Format("wind.map.place", name ?? uf ?? "—", point.Lat.ToString("0.00", c), point.Lon.ToString("0.00", c));
        if (v0 is { } v)
        {
            V0 = v.ToString("0.#", c);
            place += " · " + _l.Format("wind.map.v0", V0);
        }

        MapPlace = place;
    }

    partial void OnS1ModeChanged(Choice<string>? value) => UpdateS1();

    partial void OnSlopeZChanged(string value) => UpdateS1();

    partial void OnSlopeDChanged(string value) => UpdateS1();

    partial void OnSlopeThetaChanged(string value) => UpdateS1();

    /// <summary>Calcula o S1 da situação escolhida (o modo "outro" deixa o valor digitado).</summary>
    private void UpdateS1()
    {
        if (_syncing)
            return;
        var code = Code(Edition?.Value);
        double? s1 = S1Mode?.Value switch
        {
            "flat" => code.S1Flat().Value,
            "valley" => code.S1ProtectedValley().Value,
            "slope" when TryNumber(SlopeZ, out var z) && TryNumber(SlopeD, out var d) && TryNumber(SlopeTheta, out var t)
                         && z >= 0 && d > 0 && t is >= 0 and <= 90 => code.S1Slope(z, d, t).Value,
            _ => null,
        };
        if (s1 is { } v)
            Sync(() => S1 = v.ToString("0.###", _l.Culture));
    }

    partial void OnCpiPresetChanged(Choice<string>? value)
    {
        if (_syncing)
            return;
        if (value is not null && PresetValues.TryGetValue(value.Value, out var values))
            Sync(() => Cpi = string.Join("; ", values.Select(x => x.ToString("0.0#", _l.Culture))));
    }

    partial void OnS1Changed(string value)
    {
        if (_syncing || S1Mode is null)
            return;
        // Valor digitado que não é o do modo escolhido passa a "outro".
        if (S1Mode.Value is "flat" or "valley" && (!TryNumber(value, out var x) || Math.Abs(x - Expected(S1Mode.Value)) > 1e-9))
            Sync(() => S1Mode = S1Modes[3]);
    }

    partial void OnCpiChanged(string value)
    {
        if (!_syncing)
            Sync(() => CpiPreset = CpiPresets.FirstOrDefault(p => p.Value != "custom" && Same(p.Value, value)) ?? CpiPresets[2]);
    }

    private static readonly Dictionary<string, double[]> PresetValues = new() { ["two"] = [0.2, -0.3], ["four"] = [-0.3, 0] };

    private static bool Same(string preset, string text)
    {
        var parts = text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var values = PresetValues[preset];
        return parts.Length == values.Length && parts.Zip(values).All(p => TryNumber(p.First, out var x) && Math.Abs(x - p.Second) < 1e-9);
    }

    private double Expected(string mode) =>
        mode == "valley" ? Code(Edition?.Value).S1ProtectedValley().Value : Code(Edition?.Value).S1Flat().Value;

    /// <summary>Escolhe a situação do S1 e das aberturas que batem com os valores lidos do documento.</summary>
    private void SyncChoices()
    {
        OnCpiChanged(Cpi);
        var mode = !TryNumber(S1, out var x) ? "custom"
            : Math.Abs(x - Expected("flat")) < 1e-9 ? "flat"
            : Math.Abs(x - Expected("valley")) < 1e-9 ? "valley"
            : "custom";
        Sync(() => S1Mode = S1Modes.First(m => m.Value == mode));
    }

    private void Sync(Action a)
    {
        _syncing = true;
        try
        {
            a();
        }
        finally
        {
            _syncing = false;
        }
    }
}
