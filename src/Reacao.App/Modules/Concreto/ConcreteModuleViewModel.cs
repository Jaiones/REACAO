using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reacao.App.Localization;
using Reacao.Catalogs.Materials;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;

namespace Reacao.App.Modules.Concreto;

/// <summary>Barra de concreto da lista do módulo: número, seção e tipo (viga ou pilar).</summary>
public sealed record ConcreteMemberItem(int Id, string Section, bool IsColumn, string Label)
{
    public override string ToString() => Label;
}

/// <summary>Linha das verificações do detalhamento: o exigido e o adotado, com o item da norma.</summary>
public sealed record DetailingRow(string Title, string Item, string Required, string Provided, bool Ok);

/// <summary>Posição da lista de ferros: marca, face, quantidade, bitola, trecho, ganchos e comprimento.</summary>
public sealed record BarRow(string Mark, string Face, int Quantity, string Diameter, string From, string To, string Hooks, string Length, string Role);

/// <summary>Resumo por bitola: comprimento total e massa.</summary>
public sealed record SummaryRow(string Diameter, string Length, string Mass)
{
    public static SummaryRow Of(BarSummaryLine s, CultureInfo culture) =>
        new($"φ {(s.Diameter * 1000).ToString("0.#", culture)} {ReinforcingSteels.Of(s.Diameter).Name}", s.Length.ToString("0.0", culture), s.Mass.ToString("0.0", culture));
}

/// <summary>Linha do quantitativo: barra, tipo, volume (m³), fôrma (m²) e aço (kg).</summary>
public sealed record QuantityRow(int Id, string Kind, string Volume, string Formwork, string Steel);

/// <summary>Taxa de aço de um tipo de peça (kg/m³) com a faixa usual; fora dela pede conferência.</summary>
public sealed record RateRow(string Text, bool Unusual);

/// <summary>Bitola da biblioteca: diâmetro, área e massa linear, marcada nos tipos de peça que podem usá-la.</summary>
public sealed partial class LibraryRow(double diameter, bool beam, bool column, bool slab, bool footing) : ObservableObject
{
    public double Diameter { get; } = diameter;

    public string Name => $"φ {Diameter * 1000:0.#}";

    /// <summary>CA-60 no φ5, CA-50 nas demais.</summary>
    public string Steel => ReinforcingSteels.Of(Diameter).Name;

    public string Area => (Math.PI * Diameter * Diameter / 4 * 1e4).ToString("0.000", CultureInfo.CurrentCulture);

    public string Mass => BarSchedule.LinearMass(Diameter).ToString("0.000", CultureInfo.CurrentCulture);

    /// <summary>A viga usa de φ8 para cima; o pilar, de φ10 (18.4.2.1); a laje, até φ20.</summary>
    public bool BeamAllowed => Diameter >= 0.008;

    public bool ColumnAllowed => Diameter >= 0.010;

    public bool SlabAllowed => Diameter <= 0.020;

    /// <summary>Fundações, de φ8 a φ25.</summary>
    public bool FootingAllowed => Diameter is >= 0.008 and <= 0.025;

    [ObservableProperty] private bool _footing = footing;

    [ObservableProperty] private bool _beam = beam;
    [ObservableProperty] private bool _column = column;
    [ObservableProperty] private bool _slab = slab;
}

/// <summary>Linha de um pavimento: f_ck em MPa e cobrimento em mm. Em branco não muda; a dica mostra o que vale.</summary>
public sealed partial class LevelRow : ObservableObject
{
    private readonly (string, string, string, string, string, string) _loaded;

    public LevelRow(ConcreteLevel level, ModelDocument d, Localizer l)
    {
        Level = level;
        string Text(double? v, double factor = 1) => v is { } x ? (x * factor).ToString("0.##", l.Culture) : "";
        string Hint(bool mixed) => l[mixed ? "concreteModule.levels.mixed" : "concreteModule.levels.criterion"];
        var (beams, columns) = (level.Beams.Select(id => d.Members[id].Material), level.Columns.Select(id => d.Members[id].Material));
        (BeamFck, ColumnFck, SlabFck) = (Text(ConcreteLevelEdits.Fck(beams)), Text(ConcreteLevelEdits.Fck(columns)), Text(ConcreteLevelEdits.Fck(level.Slabs.Select(id => d.Plates[id].Material))));
        (BeamCover, ColumnCover) = (Text(ConcreteLevelEdits.OwnCover(d, level.Beams), 1000), Text(ConcreteLevelEdits.OwnCover(d, level.Columns), 1000));
        SlabCover = Text(ConcreteLevelEdits.SlabCover(d, level, out var mixedSlabs), 1000);
        MixedHint = Hint(true);
        SlabCoverHint = Hint(mixedSlabs);
        (BeamCoverHint, ColumnCoverHint) = (Hint(ConcreteLevelEdits.MixedCover(d, level.Beams)), Hint(ConcreteLevelEdits.MixedCover(d, level.Columns)));
        _loaded = Values;
    }

    public ConcreteLevel Level { get; }

    public string Name => Level.Name;

    public bool HasBeams => Level.Beams.Count > 0;

    public bool HasColumns => Level.Columns.Count > 0;

    public bool HasSlabs => Level.Slabs.Count > 0;

    public string MixedHint { get; }

    public string BeamCoverHint { get; }

    public string ColumnCoverHint { get; }

    public string SlabCoverHint { get; }

    [ObservableProperty] private string _beamFck = "";
    [ObservableProperty] private string _columnFck = "";
    [ObservableProperty] private string _slabFck = "";
    [ObservableProperty] private string _beamCover = "";
    [ObservableProperty] private string _columnCover = "";
    [ObservableProperty] private string _slabCover = "";

    private (string, string, string, string, string, string) Values => (BeamFck, ColumnFck, SlabFck, BeamCover, ColumnCover, SlabCover);

    /// <summary>O que o usuário mudou na linha; nulo sem mudança. Valor fora da faixa gera <see cref="FormatException"/>.</summary>
    public ConcreteLevelChange? Change(string error)
    {
        if (Values == _loaded)
            return null;
        double? Number(string text, string before, double min, double max, double? empty)
        {
            if (text == before)
                return null;
            if (string.IsNullOrWhiteSpace(text))
                return empty;
            return double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v >= min && v <= max
                ? v : throw new FormatException(string.Format(CultureInfo.CurrentCulture, error, Name));
        }

        double? Fck(string text, string before) => Number(text, before, 20, 90, null);
        double? Cover(string text, string before) => Number(text, before, 5, 200, 0) / 1000;
        return new ConcreteLevelChange(Level)
        {
            BeamFck = Fck(BeamFck, _loaded.Item1), ColumnFck = Fck(ColumnFck, _loaded.Item2), SlabFck = Fck(SlabFck, _loaded.Item3),
            BeamCover = Cover(BeamCover, _loaded.Item4), ColumnCover = Cover(ColumnCover, _loaded.Item5), SlabCover = Cover(SlabCover, _loaded.Item6),
        };
    }
}

/// <summary>
/// Módulo Concreto em janela própria (molde da ADR 0100), no jeito do Eberick: as abas Pilares e Vigas mostram a seção da viga ou
/// do pilar com os esforços, deixa editar as armaduras adotadas e traz os cortes, as dobras, os estribos e a lista de
/// ferros (<see cref="ConcreteMemberDesigner.DetailBeam"/>); a janela de configurações (<see cref="ConcreteSettingsWindow"/>) guarda as opções do concreto separadas
/// das do aço (análise, dimensionamento, detalhamento e biblioteca de bitolas) em todos os critérios de concreto.
/// As armaduras editadas ficam na sessão (o arquivo ainda não as guarda).
/// </summary>
public sealed partial class ConcreteModuleViewModel : ObservableObject
{
    private static readonly double[] Library = [0.005, 0.0063, 0.008, 0.010, 0.0125, 0.016, 0.020, 0.025, 0.032, 0.040];

    private readonly Localizer _l;
    private readonly Func<ResultSet> _results;
    private readonly Action<EditCommand>? _run;
    private ModelDocument _document = ModelDocument.Empty();
    private bool _loading;

    public ConcreteModuleViewModel(Localizer l, Func<ResultSet>? results = null, Action<EditCommand>? run = null)
    {
        _l = l;
        _results = results ?? (() => ResultSet.Empty);
        _run = run;
        Exposures = [.. Enumerable.Range(1, 4).Select(i => l["concreteModule.exposure." + i])];
        Directions = [l["concreteModule.direction.x"], l["concreteModule.direction.y"], l["concreteModule.direction.all"]];
    }

    // ---------- Configurações ----------

    public IReadOnlyList<string> Exposures { get; }

    public IReadOnlyList<string> Directions { get; }

    [ObservableProperty] private int _tabIndex;
    [ObservableProperty] private int _exposure = 1;
    [ObservableProperty] private string _cover = "";
    [ObservableProperty] private string _columnCover = "";
    [ObservableProperty] private string _slabCover = "";
    [ObservableProperty] private bool _hasBeamCriteria;
    [ObservableProperty] private bool _hasColumnCriteria;
    [ObservableProperty] private string _deflection = "";
    [ObservableProperty] private string _wallDeflection = "";
    [ObservableProperty] private string _slabDeflection = "";
    [ObservableProperty] private string _longTermAge = "";
    [ObservableProperty] private string _fixedCreep = "";
    [ObservableProperty] private string _strutAngle = "";
    [ObservableProperty] private string _redistribution = "";
    [ObservableProperty] private bool _camber;
    [ObservableProperty] private bool _slabCamber;
    [ObservableProperty] private string _slabTwist = "";
    [ObservableProperty] private bool? _slabHinged = false;
    [ObservableProperty] private string _slabWallDeflection = "";
    [ObservableProperty] private string _slabCrackingMoment = "";
    [ObservableProperty] private bool _slabCriticalSection;
    [ObservableProperty] private string _fireMinutes = "";
    [ObservableProperty] private string _floorFrequency = "";
    [ObservableProperty] private bool _rigorous;
    [ObservableProperty] private string _humidity = "70";
    [ObservableProperty] private string _loadingAge = "30";
    [ObservableProperty] private string _aggregate = "19";
    [ObservableProperty] private string _stirrup = "5";
    [ObservableProperty] private string _columnStirrup = "5";
    // Preferências de escolha das barras: espaçamentos em cm, taxa em %; em branco vale o padrão.
    [ObservableProperty] private string _stirrupStep = "";
    [ObservableProperty] private string _columnStirrupStep = "";
    [ObservableProperty] private string _slabStep = "";
    [ObservableProperty] private string _stirrupMin = "";
    [ObservableProperty] private string _slabMin = "";
    [ObservableProperty] private string _stirrupMax = "";
    [ObservableProperty] private string _columnStirrupMax = "";
    [ObservableProperty] private string _slabMax = "";
    [ObservableProperty] private string _maxLayers = "";
    [ObservableProperty] private string _stockLength = "";
    [ObservableProperty] private string _barLengthStep = "";
    [ObservableProperty] private string _twoLegWidth = "";
    [ObservableProperty] private string _equalBars = "";

    [ObservableProperty] private string _splitNegatives = "";
    [ObservableProperty] private string _groupAreaRatio = "";
    [ObservableProperty] private string _sameDiameter = "";
    [ObservableProperty] private string _compressionDiameter = "";
    [ObservableProperty] private string _stirrupMinBand = "";
    [ObservableProperty] private string _stirrupHeightRatio = "";
    [ObservableProperty] private bool _fullBottomBars;
    [ObservableProperty] private bool _beamFewestBars;
    [ObservableProperty] private bool _stirrupSingleBand;
    [ObservableProperty] private string _skinHeight = "";
    [ObservableProperty] private string _skinDiameter = "";
    [ObservableProperty] private string _hangerDiameter = "";
    [ObservableProperty] private bool _columnLeastSteel;
    [ObservableProperty] private string _columnMinBars = "";
    [ObservableProperty] private string _vibratorGap = "";
    [ObservableProperty] private string _crackLimit = "";
    [ObservableProperty] private bool _columnLongFaces;
    [ObservableProperty] private bool _columnReducedLap;
    [ObservableProperty] private string _footingMinSide = "";
    [ObservableProperty] private string _footingMinHeight = "";
    [ObservableProperty] private string _footingSideStep = "";
    [ObservableProperty] private string _footingEqualSizes = "";
    [ObservableProperty] private string _slabNegativeReach = "";
    [ObservableProperty] private string _slabEdgeReach = "";
    [ObservableProperty] private bool _slabBottomHooks;
    [ObservableProperty] private bool _slabTopLegs = true;
    [ObservableProperty] private string _beamSteelRatio = "";
    [ObservableProperty] private string _columnSteelRatio = "";
    [ObservableProperty] private bool _pDelta;
    [ObservableProperty] private bool _physicalNonlinearity;
    [ObservableProperty] private string _beamStiffness = "";
    [ObservableProperty] private string _columnStiffness = "";
    [ObservableProperty] private string _slabStiffness = "";
    [ObservableProperty] private bool _reducedTorsion;
    [ObservableProperty] private bool _rigidJoints;
    [ObservableProperty] private bool _flexibleWideColumns;
    [ObservableProperty] private bool _constructionSequence;
    [ObservableProperty] private string _windSoil = "";
    [ObservableProperty] private bool _pileStrut;
    [ObservableProperty] private string _pileCapMinAngle = "";
    [ObservableProperty] private string _pileCapMaxAngle = "";
    [ObservableProperty] private string _pileCapMinSpacing = "";
    [ObservableProperty] private string _pileCapUplift = "";
    [ObservableProperty] private string _pileCapEdge = "";
    [ObservableProperty] private string _pileCapSideDiameter = "";
    [ObservableProperty] private string _pileCapSideSpacing = "";
    [ObservableProperty] private string _pileCapTopDiameter = "";
    [ObservableProperty] private string _pileCapTopRatio = "";
    [ObservableProperty] private string _punchingFirst = "";
    [ObservableProperty] private string _punchingSpacing = "";
    [ObservableProperty] private string _punchingDiameter = "";
    [ObservableProperty] private bool _punchingGlobal;
    [ObservableProperty] private bool _imperfection;
    [ObservableProperty] private int _imperfectionDirection;
    [ObservableProperty] private string _settingsMessage = "";
    [ObservableProperty] private string _criteriaText = "";
    [ObservableProperty] private bool _canLink;

    /// <summary>Abre a janela das configurações do concreto.</summary>
    public Action? OpenSettings { get; set; }

    [RelayCommand]
    private void ShowSettings() => OpenSettings?.Invoke();

    public ObservableCollection<LibraryRow> LibraryRows { get; } = [];

    /// <summary>Pavimentos com concreto, de baixo para cima.</summary>
    public ObservableCollection<LevelRow> LevelRows { get; } = [];

    /// <summary>θ1 = 1/(100·√H) entre 1/300 e 1/200 (11.3.3.4.1), com H a altura do modelo; o inverso vai para o cálculo.</summary>
    public string ImperfectionText => _l.Format("concreteModule.imperfection.ratio", ImperfectionRatio().ToString("0", _l.Culture));

    private double ImperfectionRatio()
    {
        var z = _document.Nodes.Values.Select(n => n.Z).DefaultIfEmpty(0).ToList();
        var h = z.Max() - z.Min();
        return h > 0 ? 1 / Math.Clamp(1 / (100 * Math.Sqrt(h)), 1.0 / 300, 1.0 / 200) : 300;
    }

    /// <summary>Lê as opções dos critérios de concreto do documento.</summary>
    private void LoadSettings()
    {
        _loading = true;
        var criteria = ConcreteSettingsEdits.Criteria(_document);
        CriteriaText = criteria.Count == 0 ? _l["concreteModule.criteria.none"]
            : _l.Format("concreteModule.criteria.list", string.Join("; ", criteria.Select(c => c.Name)));
        CanLink = ConcreteIds(withoutCriterion: true).Count > 0;
        var o = ConcreteCriteria.Default;
        string? V(string key) => ConcreteSettingsEdits.Value(_document, key);
        Exposure = int.TryParse(V(ConcreteCriteriaKeys.Exposure), out var e) && e is >= 1 and <= 4 ? e - 1 : (int)o.Exposure;
        HasBeamCriteria = ConcreteSettingsEdits.Criteria(_document, columns: false).Count > 0;
        HasColumnCriteria = ConcreteSettingsEdits.Criteria(_document, columns: true).Count > 0;
        string? ByRole(string key, bool columns) =>
            (columns ? HasColumnCriteria : HasBeamCriteria) ? ConcreteSettingsEdits.Value(_document, key, columns) : V(key);
        Cover = Mm(ByRole(ConcreteCriteriaKeys.Cover, columns: false));
        ColumnCover = Mm(ByRole(ConcreteCriteriaKeys.Cover, columns: true));
        // Sem a chave das lajes, elas seguem o cobrimento do primeiro critério (ConcreteCriteria.ForSlabs); 0 = Tabela 7.2.
        SlabCover = V(ConcreteCriteriaKeys.SlabCover) is { } own ? (own == "0" ? "" : Mm(own))
            : Mm(criteria.FirstOrDefault()?.Options?.GetValueOrDefault(ConcreteCriteriaKeys.Cover));
        Deflection = ConcreteSettingsEdits.BeamDeflection(_document)?.ToString("0.#", CultureInfo.CurrentCulture) ?? "";
        WallDeflection = ConcreteSettingsEdits.BeamDeflection(_document, afterWall: true)?.ToString("0.#", CultureInfo.CurrentCulture) ?? "";
        Rigorous = bool.TryParse(V(ConcreteCriteriaKeys.RigorousControl), out var r) && r;
        Humidity = V(ConcreteCriteriaKeys.Humidity) ?? "70";
        LoadingAge = V(ConcreteCriteriaKeys.LoadingAge) ?? "30";
        Aggregate = Mm(V(ConcreteCriteriaKeys.Aggregate)) is { Length: > 0 } a ? a : "19";
        string StirrupOf(bool columns) => Mm(ByRole(ConcreteCriteriaKeys.StirrupDiameter, columns)) is { Length: > 0 } s ? s : "5";
        (Stirrup, ColumnStirrup) = (StirrupOf(columns: false), StirrupOf(columns: true));
        string Cm(string key, bool? columns = null) => Mm(columns is { } c ? ByRole(key, c) : V(key)) is { Length: > 0 } mm
            ? (double.Parse(mm, CultureInfo.CurrentCulture) / 10).ToString("0.##", CultureInfo.CurrentCulture) : "";
        (StirrupStep, ColumnStirrupStep, SlabStep) = (Cm(ConcreteCriteriaKeys.StirrupSpacingStep, false), Cm(ConcreteCriteriaKeys.StirrupSpacingStep, true), Cm(ConcreteCriteriaKeys.SlabSpacingStep));
        (FootingMinSide, FootingMinHeight, FootingSideStep, FootingEqualSizes) = (Cm(ConcreteCriteriaKeys.FootingMinSide), Cm(ConcreteCriteriaKeys.FootingMinHeight), Cm(ConcreteCriteriaKeys.FootingSideStep), Cm(ConcreteCriteriaKeys.FootingEqualSizes));
        SkinHeight = Cm(ConcreteCriteriaKeys.SkinHeight, false);
        (SkinDiameter, HangerDiameter) = (Mm(ByRole(ConcreteCriteriaKeys.SkinDiameter, columns: false)), Mm(ByRole(ConcreteCriteriaKeys.HangerDiameter, columns: false)));
        StirrupSingleBand = ByRole(ConcreteCriteriaKeys.StirrupSingleBand, columns: false) == "true";
        TwoLegWidth = Cm(ConcreteCriteriaKeys.StirrupTwoLegWidth, false);
        (StirrupMin, SlabMin) = (Cm(ConcreteCriteriaKeys.StirrupMinSpacing, false), Cm(ConcreteCriteriaKeys.SlabMinSpacing));
        (StirrupMax, ColumnStirrupMax, SlabMax) = (Cm(ConcreteCriteriaKeys.StirrupMaxSpacing, false), Cm(ConcreteCriteriaKeys.StirrupMaxSpacing, true), Cm(ConcreteCriteriaKeys.SlabMaxSpacing));
        (SlabDeflection, SlabWallDeflection) = (V(ConcreteCriteriaKeys.SlabDeflection) ?? "", V(ConcreteCriteriaKeys.SlabWallDeflection) ?? "");
        LongTermAge = V(ConcreteCriteriaKeys.LongTermLoadingMonths) ?? "";
        SlabCriticalSection = V(ConcreteCriteriaKeys.SlabCriticalSection) == "true";
        FixedCreep = V(ConcreteCriteriaKeys.FixedCreep) ?? "";
        FireMinutes = V(ConcreteCriteriaKeys.FireMinutes) ?? "";
        (WindSoil, PileStrut) = (V(ConcreteCriteriaKeys.WindSoilIncrease) ?? "", V(ConcreteCriteriaKeys.PileStrutSpread) == "true");
        PileCapMinAngle = V(ConcreteCriteriaKeys.PileCapMinAngle) ?? "";
        PileCapMaxAngle = V(ConcreteCriteriaKeys.PileCapMaxAngle) ?? "";
        PileCapMinSpacing = V(ConcreteCriteriaKeys.PileCapMinSpacing) ?? "";
        PileCapUplift = V(ConcreteCriteriaKeys.PileCapUplift) ?? "";
        PileCapEdge = Cm(ConcreteCriteriaKeys.PileCapEdge);
        PileCapSideDiameter = Mm(V(ConcreteCriteriaKeys.PileCapSideDiameter));
        PileCapSideSpacing = Cm(ConcreteCriteriaKeys.PileCapSideSpacing);
        PileCapTopDiameter = Mm(V(ConcreteCriteriaKeys.PileCapTopDiameter));
        PileCapTopRatio = V(ConcreteCriteriaKeys.PileCapTopRatio) ?? "";
        PunchingFirst = V(ConcreteCriteriaKeys.PunchingFirst) ?? "";
        PunchingSpacing = V(ConcreteCriteriaKeys.PunchingSpacing) ?? "";
        PunchingDiameter = Mm(V(ConcreteCriteriaKeys.PunchingDiameter));
        PunchingGlobal = V(ConcreteCriteriaKeys.PunchingGlobal) == "true";
        FloorFrequency = V(ConcreteCriteriaKeys.FloorFrequency) ?? "";
        SlabCrackingMoment = V(ConcreteCriteriaKeys.SlabCrackingMoment) ?? "";
        Redistribution = ByRole(ConcreteCriteriaKeys.Redistribution, columns: false) ?? "";
        StrutAngle = ByRole(ConcreteCriteriaKeys.StrutAngle, columns: false) ?? "";
        (Camber, SlabCamber) = (ByRole(ConcreteCriteriaKeys.Camber, columns: false) == "true", V(ConcreteCriteriaKeys.SlabCamber) == "true");
        MaxLayers = ByRole(ConcreteCriteriaKeys.MaxLayers, columns: false) ?? "";
        StockLength = ByRole(ConcreteCriteriaKeys.StockLength, columns: false) ?? "";
        (BarLengthStep, SplitNegatives) = (Cm(ConcreteCriteriaKeys.BarLengthStep, false), Cm(ConcreteCriteriaKeys.SplitNegatives, false));
        EqualBars = Cm(ConcreteCriteriaKeys.EqualBars, false);
        GroupAreaRatio = ByRole(ConcreteCriteriaKeys.GroupAreaRatio, columns: false) ?? "";
        SameDiameter = Cm(ConcreteCriteriaKeys.SameDiameter, false); // fração em %: o mesmo × 100 do metro em cm
        CompressionDiameter = Mm(ByRole(ConcreteCriteriaKeys.CompressionDiameter, columns: false));
        (StirrupMinBand, StirrupHeightRatio) = (Cm(ConcreteCriteriaKeys.StirrupMinBand, false), ByRole(ConcreteCriteriaKeys.StirrupHeightRatio, columns: false) ?? "");
        ColumnLeastSteel = ByRole(ConcreteCriteriaKeys.ColumnLeastSteel, columns: true) == "true";
        VibratorGap = Cm(ConcreteCriteriaKeys.VibratorGap, false);
        CrackLimit = V(ConcreteCriteriaKeys.CrackLimit) ?? "";
        ColumnMinBars = ByRole(ConcreteCriteriaKeys.ColumnMinBars, columns: true) ?? "";
        ColumnLongFaces = ByRole(ConcreteCriteriaKeys.ColumnLongFaces, columns: true) == "true";
        ColumnReducedLap = ByRole(ConcreteCriteriaKeys.ColumnReducedLap, columns: true) == "true";
        BeamFewestBars = ByRole(ConcreteCriteriaKeys.BeamFewestBars, columns: false) == "true";
        FullBottomBars = ByRole(ConcreteCriteriaKeys.FullBottomBars, columns: false) == "true";
        (SlabNegativeReach, SlabEdgeReach) = (V(ConcreteCriteriaKeys.SlabNegativeReach) ?? "", V(ConcreteCriteriaKeys.SlabEdgeReach) ?? "");
        (SlabBottomHooks, SlabTopLegs) = (V(ConcreteCriteriaKeys.SlabBottomHooks) == "true", V(ConcreteCriteriaKeys.SlabTopLegs) != "false");
        (BeamSteelRatio, ColumnSteelRatio) = (ByRole(ConcreteCriteriaKeys.MaxSteelRatio, columns: false) ?? "", ByRole(ConcreteCriteriaKeys.MaxSteelRatio, columns: true) ?? "");
        static IReadOnlyList<double> Bars(string? list, IReadOnlyList<double> standard) => list is null ? standard
            : [.. list.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(x => double.TryParse(x, NumberStyles.Float, CultureInfo.InvariantCulture, out var mm) ? mm / 1000 : 0)];
        var (beamBars, columnBars, slabBars) = (Bars(ByRole(ConcreteCriteriaKeys.BarDiameters, columns: false), BarChoice.Standard),
            Bars(ByRole(ConcreteCriteriaKeys.BarDiameters, columns: true), BarChoice.Standard), Bars(V(ConcreteCriteriaKeys.SlabBarDiameters), SlabDetailing.Standard));
        var footingBars = Bars(V(ConcreteCriteriaKeys.FootingBarDiameters), BarChoice.Standard);
        LibraryRows.Clear();
        foreach (var d in Library)
        {
            bool In(IReadOnlyList<double> bars) => bars.Any(b => Math.Abs(b - d) < 1e-6);
            LibraryRows.Add(new LibraryRow(d, In(beamBars) && d >= 0.008, In(columnBars) && d >= 0.010, In(slabBars) && d <= 0.020, In(footingBars) && d is >= 0.008 and <= 0.025));
        }

        LevelRows.Clear();
        foreach (var level in ConcreteLevelEdits.Levels(_document))
            LevelRows.Add(new LevelRow(level, _document, _l));

        PDelta = _document.Analysis.PDelta.Enabled;
        (RigidJoints, FlexibleWideColumns, ConstructionSequence) = (_document.Analysis.RigidJoints, _document.Analysis.FlexibleWideColumns, _document.Analysis.ConstructionSequence);
        var stiffness = ConcreteSettingsEdits.Stiffness(_document);
        PhysicalNonlinearity = stiffness is not null;
        var standard = new ConcreteStiffness();
        string Factor(double? value, double usual) => value is { } v && v != usual ? v.ToString("0.###", CultureInfo.CurrentCulture) : "";
        (BeamStiffness, ColumnStiffness, SlabStiffness) = (Factor(stiffness?.Beam, standard.Beam), Factor(stiffness?.Column, standard.Column), Factor(stiffness?.Slab, standard.Slab));
        _loadedStiffness = (PhysicalNonlinearity, BeamStiffness, ColumnStiffness, SlabStiffness);
        ReducedTorsion = ConcreteSettingsEdits.HasReducedBeamTorsion(_document);
        SlabTwist = _loadedTwist = ConcreteSettingsEdits.SlabTwist(_document) is { } twist && twist < 1 ? twist.ToString("0.##", CultureInfo.CurrentCulture) : "";
        SlabHinged = _loadedHinged = ConcreteSettingsEdits.HingedSlabs(_document);
        var envelope = CriteriaEdits.HasSwayEnvelope(_document);
        Imperfection = envelope || _document.Analysis.Imperfection is not null;
        ImperfectionDirection = envelope ? 2 : _document.Analysis.Imperfection is { } imp && Math.Abs(imp.Y) > Math.Abs(imp.X) ? 1 : 0;
        OnPropertyChanged(nameof(ImperfectionText));
        (_loadedValues, _loadedDeflection, _loadedImperfection) = (SettingsValues(), (Deflection, WallDeflection), (Imperfection, ImperfectionDirection));
        _loading = false;
    }

    // O que a tela mostrava ao abrir: gravar sem mudar nada não reescreve o critério nem o desaprumo do arquivo.
    private SettingsSet _loadedValues = new([], [], []);
    private string _loadedTwist = "";
    private bool? _loadedHinged = false;
    private (bool On, string Beam, string Column, string Slab) _loadedStiffness;
    private (string Total, string Wall) _loadedDeflection = ("", "");
    private (bool On, int Direction) _loadedImperfection;

    // Opções de todos os critérios de concreto, as só dos pilares e as só das vigas e demais barras.
    private sealed record SettingsSet(Dictionary<string, string?> Common, Dictionary<string, string?> Columns, Dictionary<string, string?> Others);

    private SettingsSet SettingsValues()
    {
        double? Read(string text, double scale = 1) =>
            string.IsNullOrWhiteSpace(text) ? null
            : double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v * scale : double.NaN;
        string? Text(double? v) => v?.ToString("G6", CultureInfo.InvariantCulture);
        Dictionary<string, string?> Role(string cover, string stirrup, IEnumerable<LibraryRow> bars, string step, string max, string ratio) => new()
        {
            [ConcreteCriteriaKeys.Cover] = Text(Read(cover, 0.001)),
            [ConcreteCriteriaKeys.StirrupDiameter] = Text(Read(stirrup, 0.001)),
            [ConcreteCriteriaKeys.BarDiameters] = List(bars),
            [ConcreteCriteriaKeys.StirrupSpacingStep] = Text(Read(step, 0.01)),
            [ConcreteCriteriaKeys.StirrupMaxSpacing] = Text(Read(max, 0.01)),
            [ConcreteCriteriaKeys.MaxSteelRatio] = Text(Read(ratio)),
        };
        var beams = Role(Cover, Stirrup, LibraryRows.Where(r => r.Beam), StirrupStep, StirrupMax, BeamSteelRatio);
        beams[ConcreteCriteriaKeys.SkinHeight] = Text(Read(SkinHeight, 0.01));
        beams[ConcreteCriteriaKeys.SkinDiameter] = Text(Read(SkinDiameter, 0.001));
        beams[ConcreteCriteriaKeys.HangerDiameter] = Text(Read(HangerDiameter, 0.001));
        beams[ConcreteCriteriaKeys.StirrupSingleBand] = StirrupSingleBand ? "true" : null;
        beams[ConcreteCriteriaKeys.VibratorGap] = Text(Read(VibratorGap, 0.01));
        beams[ConcreteCriteriaKeys.StirrupTwoLegWidth] = Text(Read(TwoLegWidth, 0.01));
        beams[ConcreteCriteriaKeys.StirrupMinSpacing] = Text(Read(StirrupMin, 0.01));
        beams[ConcreteCriteriaKeys.MaxLayers] = Text(Read(MaxLayers));
        beams[ConcreteCriteriaKeys.StockLength] = Text(Read(StockLength));
        beams[ConcreteCriteriaKeys.BarLengthStep] = Text(Read(BarLengthStep, 0.01));
        beams[ConcreteCriteriaKeys.EqualBars] = Text(Read(EqualBars, 0.01));
        beams[ConcreteCriteriaKeys.SplitNegatives] = Text(Read(SplitNegatives, 0.01));
        beams[ConcreteCriteriaKeys.GroupAreaRatio] = Text(Read(GroupAreaRatio));
        beams[ConcreteCriteriaKeys.SameDiameter] = Text(Read(SameDiameter, 0.01));
        beams[ConcreteCriteriaKeys.CompressionDiameter] = Text(Read(CompressionDiameter, 0.001));
        beams[ConcreteCriteriaKeys.StirrupMinBand] = Text(Read(StirrupMinBand, 0.01));
        beams[ConcreteCriteriaKeys.StirrupHeightRatio] = Text(Read(StirrupHeightRatio));
        beams[ConcreteCriteriaKeys.BeamFewestBars] = BeamFewestBars ? "true" : null;
        beams[ConcreteCriteriaKeys.FullBottomBars] = FullBottomBars ? "true" : null;
        beams[ConcreteCriteriaKeys.StrutAngle] = Text(Read(StrutAngle));
        beams[ConcreteCriteriaKeys.Redistribution] = Text(Read(Redistribution));
        beams[ConcreteCriteriaKeys.Camber] = Camber ? "true" : null;
        var columns = Role(ColumnCover, ColumnStirrup, LibraryRows.Where(r => r.Column), ColumnStirrupStep, ColumnStirrupMax, ColumnSteelRatio);
        columns[ConcreteCriteriaKeys.ColumnLeastSteel] = ColumnLeastSteel ? "true" : null;
        columns[ConcreteCriteriaKeys.ColumnMinBars] = Text(Read(ColumnMinBars));
        columns[ConcreteCriteriaKeys.ColumnLongFaces] = ColumnLongFaces ? "true" : null;
        columns[ConcreteCriteriaKeys.ColumnReducedLap] = ColumnReducedLap ? "true" : null;
        static string List(IEnumerable<LibraryRow> rows) => string.Join(";", rows.Select(r => (r.Diameter * 1000).ToString("0.#", CultureInfo.InvariantCulture)));
        return new(new Dictionary<string, string?>
        {
            [ConcreteCriteriaKeys.Exposure] = (Exposure + 1).ToString(CultureInfo.InvariantCulture),
            [ConcreteCriteriaKeys.RigorousControl] = Rigorous ? "true" : null,
            [ConcreteCriteriaKeys.Humidity] = Text(Read(Humidity)),
            [ConcreteCriteriaKeys.LoadingAge] = Text(Read(LoadingAge)),
            [ConcreteCriteriaKeys.Aggregate] = Text(Read(Aggregate, 0.001)),
            [ConcreteCriteriaKeys.SlabCover] = Text(Read(SlabCover, 0.001)) ?? "0",
            [ConcreteCriteriaKeys.SlabBarDiameters] = List(LibraryRows.Where(r => r.Slab)),
            [ConcreteCriteriaKeys.FootingBarDiameters] = LibraryRows.All(r => r.Footing == r.FootingAllowed) ? null : List(LibraryRows.Where(r => r.Footing)),
            [ConcreteCriteriaKeys.LongTermLoadingMonths] = Text(Read(LongTermAge)),
            [ConcreteCriteriaKeys.SlabDeflection] = Text(Read(SlabDeflection)),
            [ConcreteCriteriaKeys.SlabWallDeflection] = Text(Read(SlabWallDeflection)),
            [ConcreteCriteriaKeys.CrackLimit] = Text(Read(CrackLimit)),
            [ConcreteCriteriaKeys.SlabCriticalSection] = SlabCriticalSection ? "true" : null,
            [ConcreteCriteriaKeys.FixedCreep] = Text(Read(FixedCreep)),
            [ConcreteCriteriaKeys.FireMinutes] = Text(Read(FireMinutes)),
            [ConcreteCriteriaKeys.WindSoilIncrease] = Text(Read(WindSoil)),
            [ConcreteCriteriaKeys.PileStrutSpread] = PileStrut ? "true" : null,
            [ConcreteCriteriaKeys.PileCapMinAngle] = Text(Read(PileCapMinAngle)),
            [ConcreteCriteriaKeys.PileCapMaxAngle] = Text(Read(PileCapMaxAngle)),
            [ConcreteCriteriaKeys.PileCapMinSpacing] = Text(Read(PileCapMinSpacing)),
            [ConcreteCriteriaKeys.PileCapUplift] = Text(Read(PileCapUplift)),
            [ConcreteCriteriaKeys.PileCapEdge] = Text(Read(PileCapEdge, 0.01)),
            [ConcreteCriteriaKeys.PileCapSideDiameter] = Text(Read(PileCapSideDiameter, 0.001)),
            [ConcreteCriteriaKeys.PileCapSideSpacing] = Text(Read(PileCapSideSpacing, 0.01)),
            [ConcreteCriteriaKeys.PileCapTopDiameter] = Text(Read(PileCapTopDiameter, 0.001)),
            [ConcreteCriteriaKeys.PileCapTopRatio] = Text(Read(PileCapTopRatio)),
            [ConcreteCriteriaKeys.PunchingFirst] = Text(Read(PunchingFirst)),
            [ConcreteCriteriaKeys.PunchingSpacing] = Text(Read(PunchingSpacing)),
            [ConcreteCriteriaKeys.PunchingDiameter] = Text(Read(PunchingDiameter, 0.001)),
            [ConcreteCriteriaKeys.PunchingGlobal] = PunchingGlobal ? "true" : null,
            [ConcreteCriteriaKeys.FootingMinSide] = Text(Read(FootingMinSide, 0.01)),
            [ConcreteCriteriaKeys.FootingMinHeight] = Text(Read(FootingMinHeight, 0.01)),
            [ConcreteCriteriaKeys.FootingSideStep] = Text(Read(FootingSideStep, 0.01)),
            [ConcreteCriteriaKeys.FootingEqualSizes] = Text(Read(FootingEqualSizes, 0.01)),
            [ConcreteCriteriaKeys.FloorFrequency] = Text(Read(FloorFrequency)),
            [ConcreteCriteriaKeys.SlabCrackingMoment] = Text(Read(SlabCrackingMoment)),
            [ConcreteCriteriaKeys.SlabCamber] = SlabCamber ? "true" : null,
            [ConcreteCriteriaKeys.SlabSpacingStep] = Text(Read(SlabStep, 0.01)),
            [ConcreteCriteriaKeys.SlabMinSpacing] = Text(Read(SlabMin, 0.01)),
            [ConcreteCriteriaKeys.SlabMaxSpacing] = Text(Read(SlabMax, 0.01)),
            [ConcreteCriteriaKeys.SlabNegativeReach] = Text(Read(SlabNegativeReach)),
            [ConcreteCriteriaKeys.SlabEdgeReach] = Text(Read(SlabEdgeReach)),
            [ConcreteCriteriaKeys.SlabBottomHooks] = SlabBottomHooks ? "true" : null,
            [ConcreteCriteriaKeys.SlabTopLegs] = SlabTopLegs ? null : "false",
        }, columns, beams);
    }

    // Opção em m guardada no critério, mostrada em mm.
    private static string Mm(string? meters) =>
        double.TryParse(meters, NumberStyles.Float, CultureInfo.InvariantCulture, out var m) ? (m * 1000).ToString("0.#", CultureInfo.CurrentCulture) : "";

    private List<int> ConcreteIds(bool withoutCriterion) =>
        _document.Members.Values.Where(m => m.Material.Kind is MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete
                                            && (!withoutCriterion || m.Criterion is null)).Select(m => m.Id).ToList();

    /// <summary>Liga as barras de concreto sem critério ao critério do tipo delas, criando "Concreto, viga" e os outros.</summary>
    [RelayCommand]
    private void LinkCriteria()
    {
        if (_run is null)
            return;
        _run(CriterionEdits.LinkByRole(ConcreteIds(withoutCriterion: true), [MaterialKind.CastInPlaceConcrete, MaterialKind.PrecastConcrete]));
    }

    /// <summary>Grava as configurações em todos os critérios de concreto (um passo do desfazer) e as da análise.</summary>
    [RelayCommand]
    private void ApplySettings()
    {
        SettingsMessage = "";
        if (_run is null || _loading)
            return;
        var values = SettingsValues();
        double? deflection = null, wall = null, twist = null;
        List<ConcreteLevelChange> levels;
        ConcreteStiffness stiffness = new();
        double? Ratio(string text) => string.IsNullOrWhiteSpace(text) ? null
            : double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && n > 0 && double.IsFinite(n)
                ? n : throw new FormatException(_l["concreteModule.error.number"]);

        // Confere com a mesma leitura do cálculo antes de gravar: valor inválido não entra no arquivo.
        try
        {
            foreach (var role in new[] { values.Columns, values.Others })
            {
                var all = values.Common.Concat(role).ToDictionary();
                if (all.Values.Any(v => v == "NaN"))
                    throw new FormatException(_l["concreteModule.error.number"]);
                if (all[ConcreteCriteriaKeys.BarDiameters] is "" || all[ConcreteCriteriaKeys.SlabBarDiameters] is "" || all[ConcreteCriteriaKeys.FootingBarDiameters] is "")
                    throw new FormatException(_l["concreteModule.error.bars"]);
                ConcreteCriteria.FromOptions(all.Where(kv => kv.Value is not null).ToDictionary(kv => kv.Key, kv => kv.Value!));
            }

            (deflection, wall) = (Ratio(Deflection), Ratio(WallDeflection));
            if (SlabTwist != _loadedTwist && (twist = Ratio(SlabTwist) ?? 1) > 1)
                throw new FormatException(_l["concreteModule.slabTwist.error"]);
            double Factor(string text, double usual) => (Ratio(text) ?? usual) is <= 1 and var f ? f : throw new FormatException(_l["concreteModule.stiffness.error"]);
            stiffness = new(Factor(BeamStiffness, stiffness.Beam), Factor(ColumnStiffness, stiffness.Column), Factor(SlabStiffness, stiffness.Slab));
            levels = [.. LevelRows.Select(r => r.Change(_l["concreteModule.levels.error"])).OfType<ConcreteLevelChange>()];
        }
        catch (FormatException e)
        {
            SettingsMessage = e.Message;
            return;
        }

        if (ConcreteSettingsEdits.Criteria(_document).Count == 0)
        {
            SettingsMessage = _l["concreteModule.criteria.none"];
            return;
        }

        // Cada edição recarrega a tela pelo documento: lê tudo o que foi digitado antes da primeira.
        var (pDelta, nonlinearity, torsion, newDeflection, newWall, imperfection, direction, ratio) =
            (PDelta, PhysicalNonlinearity, ReducedTorsion, Deflection != _loadedDeflection.Total, WallDeflection != _loadedDeflection.Wall, Imperfection, ImperfectionDirection, Math.Round(ImperfectionRatio()));
        var (loaded, loadedImperfection) = (_loadedValues, _loadedImperfection);
        var (rigid, flexible, sequence) = (RigidJoints, FlexibleWideColumns, ConstructionSequence);
        var hinge = SlabHinged == _loadedHinged ? null : SlabHinged;
        var newStiffness = (PhysicalNonlinearity, BeamStiffness, ColumnStiffness, SlabStiffness) != _loadedStiffness && (nonlinearity || _loadedStiffness.On);
        static Dictionary<string, string?> Changed(Dictionary<string, string?> now, Dictionary<string, string?> before) =>
            now.Where(kv => !before.TryGetValue(kv.Key, out var was) || was != kv.Value).ToDictionary();
        var (common, columns, others) = (Changed(values.Common, loaded.Common), Changed(values.Columns, loaded.Columns), Changed(values.Others, loaded.Others));
        // Arquivo antigo: a laje seguia o cobrimento das barras; ao mudar um deles, grava o que a tela mostra para a laje.
        if (columns.ContainsKey(ConcreteCriteriaKeys.Cover) || others.ContainsKey(ConcreteCriteriaKeys.Cover))
            common[ConcreteCriteriaKeys.SlabCover] = values.Common[ConcreteCriteriaKeys.SlabCover];
        if (common.Count + columns.Count + others.Count > 0)
            _run(ConcreteSettingsEdits.SetOptions(common, columns, others));
        if (levels.Count > 0)
            _run(ConcreteLevelEdits.Set(levels));
        if (twist is { } factor)
            _run(ConcreteSettingsEdits.SetSlabTwist(factor));
        if (hinge is { } hinged)
            _run(ConcreteSettingsEdits.SetHingedSlabs(hinged));
        if (newDeflection)
            _run(ConcreteSettingsEdits.SetBeamDeflection(deflection));
        if (newWall)
            _run(ConcreteSettingsEdits.SetBeamDeflection(wall, afterWall: true));
        if (pDelta != _document.Analysis.PDelta.Enabled)
            _run(CriteriaEdits.SetPDelta(enabled: pDelta));
        if ((rigid, flexible) != (_document.Analysis.RigidJoints, _document.Analysis.FlexibleWideColumns))
            _run(CriteriaEdits.SetBeamColumnJoints(rigid, flexible));
        if (sequence != _document.Analysis.ConstructionSequence)
            _run(CriteriaEdits.SetConstructionSequence(sequence));
        if (newStiffness)
            _run(ConcreteSettingsEdits.SetPhysicalNonlinearity(nonlinearity, stiffness));
        if (torsion != ConcreteSettingsEdits.HasReducedBeamTorsion(_document))
            _run(ConcreteSettingsEdits.SetReducedBeamTorsion(torsion));
        if ((imperfection, direction) != loadedImperfection)
            _run(CriteriaEdits.SetSway(imperfection && direction != 2 ? new SwayImperfection(direction == 1 ? 0 : 1, direction == 1 ? 1 : 0, ratio) : null,
                imperfection && direction == 2 ? ratio : null));
        SettingsMessage = _l["concreteModule.settings.saved"];
    }

    // ---------- Elemento ----------

    public ObservableCollection<ConcreteMemberItem> Members { get; } = [];

    [ObservableProperty] private ConcreteMemberItem? _selectedMember;
    [ObservableProperty] private string _bottomCount = "";
    [ObservableProperty] private string _bottomDiameter = "";
    [ObservableProperty] private string _topCount = "";
    [ObservableProperty] private string _topDiameter = "";
    [ObservableProperty] private string _stirrupDiameter = "";
    [ObservableProperty] private string _stirrupSpacing = "";
    [ObservableProperty] private string _elementMessage = "";
    [ObservableProperty] private string _forcesText = "";
    [ObservableProperty] private string _stirrupText = "";
    [ObservableProperty] private string _totalText = "";
    [ObservableProperty] private bool _isBeam;
    [ObservableProperty] private ConcreteBeamDetail? _detail;

    /// <summary>A viga inteira de que a peça escolhida é um vão, com as barras que vão para o Revit.</summary>
    [ObservableProperty] private BeamRun? _beamRun;

    /// <summary>Barras cortadas no meio do vão e na face do apoio com mais aço em cima.</summary>
    [ObservableProperty] private IReadOnlyList<BeamCutBar>? _middleCut;
    [ObservableProperty] private IReadOnlyList<BeamCutBar>? _supportCut;

    /// <summary>Pilar: seção e barras para o desenho (as barras do detalhamento).</summary>
    [ObservableProperty] private (double B, double H, double Cover, int Count, double Diameter, bool Circle, IReadOnlyList<(double Y, double Z)> Positions)? _columnSection;

    public ObservableCollection<DetailingRow> Checks { get; } = [];

    public ObservableCollection<BarRow> Bars { get; } = [];

    public ObservableCollection<SummaryRow> Summary { get; } = [];

    // O detalhamento fica guardado com o modelo: um modelo novo a cada clique refazia o dos vizinhos todos (a viga levava 40 s).
    // Quem muda o modelo usa um próprio.
    private (ModelDocument Document, StructuralModel Model)? _model;

    private StructuralModel Model()
    {
        if (_model is not { } kept || !ReferenceEquals(kept.Document, _document))
            _model = kept = (_document, ModelBridge.ToModel(_document));
        return kept.Model;
    }

    private (WeakReference<StructuralModel> Model, WeakReference<ResultSet> Set, CancellationTokenSource Cancel)? _ahead;

    // Enquanto a pessoa olha a primeira peça, as outras vão sendo detalhadas em paralelo, para o clique seguinte achá-las prontas.
    private ResultDesignForces Forces(StructuralModel model, ResultSet set)
    {
        var forces = new ResultDesignForces(set);
        if (_ahead is { } a && a.Model.TryGetTarget(out var m) && ReferenceEquals(m, model) && a.Set.TryGetTarget(out var s) && ReferenceEquals(s, set))
            return forces;
        _ahead?.Cancel.Cancel();
        var cancel = new CancellationTokenSource();
        _ahead = (new(model), new(set), cancel);
        // As lajes à parte, para a aba delas não esperar pelos pilares.
        if (model.Plates.Any(p => p.Kind == PlateKind.Slab))
        {
            var slabs = SteelOf(model, set);
            _ = Task.Run(() => slabs.Value, cancel.Token);
        }

        // Falha aqui não some: a peça com problema é detalhada de novo no clique, que a mostra.
        _ = Task.Run(() =>
        {
            // Os pilares antes, com metade dos núcleos: com todos ocupados o clique esperava 5 s pela vez.
            Parallel.ForEach(ConcreteMemberDesigner.ConcreteStacks(model), new ParallelOptions { CancellationToken = cancel.Token, MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) },
                stack => ConcreteMemberDesigner.DetailStack(model, stack, forces));
            ConcreteMemberDesigner.SpacingIssues(model, forces, cancel.Token); // passa por todas as vigas
        }, cancel.Token);
        return forces;
    }

    /// <summary>Atualiza com o documento: lista das barras de concreto e configurações.</summary>
    public void Refresh(ModelDocument document)
    {
        if (!ReferenceEquals(_document, document))
            _ahead?.Cancel.Cancel();
        _document = document;
        LoadSettings();
        _allMembers = [.. document.Members.Values.Where(m => ConcreteMemberDesigner.IsConcrete(m.Material)).OrderBy(m => m.Id).Select(m =>
        {
            var column = CriterionEdits.Effective(document, m).Role == MemberRole.Column;
            return new ConcreteMemberItem(m.Id, m.Section.Name, column,
                _l.Format(column ? "concreteModule.member.column" : "concreteModule.member.beam", m.Id, m.Section.Name));
        })];
        FillMembers();
        RefreshStacks(Model());
        RefreshSlabs(document);
        RefreshStairs(document);
    }

    /// <summary>Grava no arquivo as armaduras digitadas (formato 26) e recalcula com elas.</summary>
    [RelayCommand]
    private void ApplyBars()
    {
        if (SelectedMember is not { } item || _run is null)
            return;
        double? Mm(string s) => double.TryParse(s.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0 ? v / 1000 : null;
        int? N(string s, int min) => int.TryParse(s.Trim(), out var v) && v >= min ? v : null;
        var error = _l[item.IsColumn ? "concreteModule.error.columnBars" : "concreteModule.error.bars.edit"];
        if (N(BottomCount, item.IsColumn ? 4 : 2) is not { } nb || (item.IsColumn && nb % 2 != 0 && ColumnSection is not { Circle: true } && !ConcreteMemberDesigner.IsComposite(Model().GetMember(item.Id))) || Mm(BottomDiameter) is not { } db
            || Mm(StirrupDiameter) is not { } dt || Mm(StirrupSpacing) is not { } st)
        {
            ElementMessage = error;
            return;
        }

        // Espaçamento digitado em cm: Mm leu como mm, ×10 passa a m.
        var typed = (StirrupDiameter, StirrupSpacing) != _shownStirrups;
        var stirrups = typed ? new StirrupSet(dt, st * 10, Detail?.Stirrups.Legs ?? 2) : ReinforcementEdits.Of(_document, item.Id)?.Stirrups;
        MemberReinforcement value;
        if (item.IsColumn)
            value = new MemberReinforcement(item.Id) { Longitudinal = new BarSet(nb, db), Stirrups = stirrups };
        else
        {
            BarSet? top = string.IsNullOrWhiteSpace(TopCount) ? null
                : N(TopCount, 2) is { } nt && Mm(TopDiameter) is { } dtop ? new BarSet(nt, dtop) : null;
            if (!string.IsNullOrWhiteSpace(TopCount) && top is null)
            {
                ElementMessage = error;
                return;
            }

            value = new MemberReinforcement(item.Id) { Bottom = new BarSet(nb, db), Top = top, Stirrups = stirrups };
        }

        if (value.Validate() is [var first, ..])
        {
            ElementMessage = first;
            return;
        }

        _run(ReinforcementEdits.Set(typed ? value : FollowBars(value, item.IsColumn)));
        Recalculate(useEdited: true);
        if (ElementMessage.Length == 0 || ElementMessage == _l["concreteModule.composite"])
            ElementMessage = _l["concreteModule.bars.saved"];
    }

    // Estribo como a tela mostrou por último: igual nas caixas, a pessoa não o editou.
    private (string Diameter, string Spacing) _shownStirrups;

    // O estribo gravado que a pessoa não editou não pode reprovar só porque a longitudinal mudou (12φ de 18.4.3, por exemplo):
    // nesse caso volta à escolha automática, que acompanha as barras.
    private MemberReinforcement FollowBars(MemberReinforcement value, bool column)
    {
        var set = _results();
        if (value.Stirrups is null || !set.HasResults)
            return value;
        var (model, forces) = (ModelBridge.ToModel(_document), new ResultDesignForces(set));
        var others = model.Reinforcements.Where(r => r.Member != value.Member).ToList();
        HashSet<string> Failing(MemberReinforcement r)
        {
            model.Reinforcements = [.. others, r];
            if (ConcreteMemberDesigner.IsComposite(model.GetMember(r.Member)))
                return [.. new ConcreteMemberDesigner().Check(model, forces, [r.Member]).SelectMany(x => x.Checks).Where(c => c.Utilization > 1).Select(c => c.Id)];
            var stirrups = r.Stirrups is { } s ? new AdoptedStirrups(s.Diameter, s.Spacing, s.Legs) : null;
            var checks = column ? ConcreteMemberDesigner.DetailColumn(model, r.Member, forces, Adopted(r.Longitudinal), stirrups)?.Checks
                : ConcreteMemberDesigner.DetailBeam(model, r.Member, forces, Adopted(r.Bottom), Adopted(r.Top), stirrups)?.Result.Checks;
            return [.. (checks ?? []).Where(c => !c.Ok).Select(c => c.Id)];
        }

        var automatic = value with { Stirrups = null };
        return Failing(value) is { Count: > 0 } kept && kept.Except(Failing(automatic)).Any() ? automatic : value;
    }

    /// <summary>Apaga do arquivo as armaduras da barra e volta à escolha do programa.</summary>
    [RelayCommand]
    private void AutoBars()
    {
        if (SelectedMember is { } item && ReinforcementEdits.Of(_document, item.Id) is not null)
            _run?.Invoke(ReinforcementEdits.Clear(item.Id));
        Recalculate(useEdited: true);
    }

    private void Recalculate(bool useEdited, bool onlyClear = false)
    {
        ElementMessage = "";
        Checks.Clear();
        Bars.Clear();
        Summary.Clear();
        Detail = null;
        (BeamRun, MiddleCut, SupportCut) = (null, null, null);
        ColumnSection = null;
        ForcesText = StirrupText = TotalText = "";
        IsBeam = SelectedMember is { IsColumn: false };
        ClearCharts();
        if (onlyClear)
            return;
        if (SelectedMember is not { } item)
        {
            if (Members.Count == 0)
                ElementMessage = _l[_listsColumns ? "concreteTabs.columns.none" : "concreteTabs.beams.none"];
            return;
        }

        var set = _results();
        if (!set.HasResults)
        {
            ElementMessage = _l["concreteModule.error.noResults"];
            return;
        }

        var model = Model();
        var forces = Forces(model, set);
        if (item.IsColumn)
        {
            ShowColumn(model, forces, item.Id, useEdited ? ReinforcementEdits.Of(_document, item.Id) : null);
            return;
        }

        var saved = useEdited ? ReinforcementEdits.Of(_document, item.Id) : null;
        var detail = ConcreteMemberDesigner.DetailBeam(model, item.Id, forces, Adopted(saved?.Bottom), Adopted(saved?.Top),
            saved?.Stirrups is { } st ? new AdoptedStirrups(st.Diameter, st.Spacing, st.Legs) : null);
        if (detail is null)
        {
            ElementMessage = _l["concreteModule.error.beam"];
            return;
        }

        var member = model.GetMember(item.Id);
        BeamRun = ConcreteMemberDesigner.RunOf(model, item.Id, forces);
        MiddleCut = ConcreteMemberDesigner.CutBars(model, item.Id, member.Length / 2, forces);
        ShowSteel(model, item.Id, detail, forces, saved);
        SupportCut = new[] { Steel?.Start.Inner ?? 0, member.Length - (Steel?.End.Inner ?? 0) }.Select(x => ConcreteMemberDesigner.CutBars(model, item.Id, x, forces))
            .MaxBy(cut => cut.Where(k => k.Z > detail.Height / 2).Sum(k => k.Diameter * k.Diameter));
        Detail = detail;
        string Num(double v, string f = "0.##") => v.ToString(f, _l.Culture);
        BottomCount = detail.Bottom.Count.ToString(CultureInfo.InvariantCulture);
        BottomDiameter = Num(detail.Bottom.Diameter * 1000, "0.#");
        TopCount = detail.Top?.Count.ToString(CultureInfo.InvariantCulture) ?? "";
        TopDiameter = detail.Top is { } t ? Num(t.Diameter * 1000, "0.#") : "";
        StirrupDiameter = Num(detail.Stirrups.Diameter * 1000, "0.#");
        StirrupSpacing = Num(detail.Stirrups.Spacing * 100, "0.#");
        _shownStirrups = (StirrupDiameter, StirrupSpacing);
        ForcesText = _l.Format("concreteModule.forces.beam", Num(detail.Envelope.Max(p => p.MPositive)), Num(detail.Envelope.Min(p => p.MNegative)),
            Num(detail.Envelope.Max(p => Math.Abs(p.V))), Num(detail.Result.Shift * 100, "0.#"));
        foreach (var c in detail.Result.Checks)
        {
            var scale = c.Unit == "m" ? 100 : 1;
            var unit = c.Unit == "m" ? "cm" : c.Unit;
            Checks.Add(new DetailingRow(c.Title, c.Item, $"{Num(c.Required * scale)} {unit}".Trim(),
                double.IsNaN(c.Provided) ? "—" : $"{Num(c.Provided * scale)} {unit}".Trim(), c.Ok));
        }

        // Espaçamento livre de 18.3.2.2 nas posições que vão para o Revit (com as barras dos vizinhos e dos pilares).
        var spacing = ConcreteMemberDesigner.SpacingIssues(model, forces, item.Id);
        if (spacing.Count > 0)
            Checks.Add(new DetailingRow(_l["concreteModule.spacing.title"], "18.3.2.2", $"{Num(spacing.Max(i => i.Required) * 1000, "0.#")} mm",
                $"{Num(spacing.Min(i => i.Clear) * 1000, "0.#")} mm", false));

        // As barras no lugar que vão para o Revit: na viga contínua elas seguem pelo apoio, e as do vão isolado parariam nele.
        foreach (var b in BeamRun?.BarsIn(item.Id) ?? detail.Result.Bars)
        {
            var hooks = (b.HookStart, b.HookEnd) switch
            {
                (true, true) => _l["concreteModule.hooks.both"],
                (true, false) => _l["concreteModule.hooks.start"],
                (false, true) => _l["concreteModule.hooks.end"],
                _ => _l["concreteModule.hooks.none"],
            };
            Bars.Add(new BarRow(b.Mark, _l[b.Bottom ? "concreteModule.face.bottom" : "concreteModule.face.top"], b.Quantity,
                $"φ {Num(b.Diameter * 1000, "0.#")}", Num(b.Start), Num(b.End), hooks, Num(b.Length), b.Role));
        }

        // Lista de ferros das mesmas barras que vão para o Revit.
        var rebars = ConcreteMemberDesigner.BeamRebars(model, item.Id, forces);
        IReadOnlyList<BarMark> marks = rebars is not null ? ConcreteMemberDesigner.ScheduleOf(rebars) : [];
        var laps = rebars?.Bars.Where(b => b.Lap).Sum(b => b.Count) ?? 0;
        StirrupText = _l.Format("concreteModule.stirrups", BeamRun?.Stirrups.FirstOrDefault(s => s.Member == item.Id)?.Sets[0].Mark ?? "", detail.Result.StirrupCount, detail.Stirrups.ToString(),
            Num(detail.Result.StirrupLength)) + (laps > 0 ? _l.Format("concreteModule.stirrups.lap", laps) : "");
        foreach (var s in BarSchedule.Summary(marks))
            Summary.Add(SummaryRow.Of(s, _l.Culture));
        TotalText = _l.Format("concreteModule.total", Num(marks.Sum(m => m.Mass), "0.0"));
        if (!detail.Result.Ok)
            ElementMessage = _l["concreteModule.fails"];
        else if (spacing.Count > 0)
            ElementMessage = _l.Format("concreteModule.spacing.message", spacing.Count, spacing[0].Message);
    }

    private static AdoptedBars? Adopted(BarSet? set) => set is null ? null : new AdoptedBars(set.Count, set.Diameter);

    private void ShowColumn(StructuralModel model, ResultDesignForces forces, int id, MemberReinforcement? saved)
    {
        var detail = ConcreteMemberDesigner.DetailColumn(model, id, forces, Adopted(saved?.Longitudinal),
            saved?.Stirrups is { } st ? new AdoptedStirrups(st.Diameter, st.Spacing, st.Legs) : null);
        if (detail is null)
        {
            var result = new ConcreteMemberDesigner().Check(model, forces, [id]).FirstOrDefault();
            if (!ConcreteMemberDesigner.IsComposite(model.GetMember(id)) || result is null || ConcreteMemberDesigner.CompositeBars(model, id, forces) is not { } core)
            {
                ElementMessage = WhyNotChecked(result);
                return;
            }

            // Pilar em L, T ou U: as barras que a conta usa, editáveis, e o aproveitamento de cada verificação.
            string P(double v, string f = "0.##") => double.IsFinite(v) ? v.ToString(f, _l.Culture) : "—";
            (BottomCount, BottomDiameter) = (core.Bars.Count.ToString(CultureInfo.InvariantCulture), P(core.Bars.Diameter * 1000, "0.#"));
            TopCount = TopDiameter = "";
            (StirrupDiameter, StirrupSpacing) = (P(core.Stirrups.Diameter * 1000, "0.#"), P(core.Stirrups.Spacing * 100, "0.#"));
            _shownStirrups = (StirrupDiameter, StirrupSpacing);
            foreach (var c in result.Checks)
                Checks.Add(new DetailingRow(c.Title, c.Reference.Item ?? "", "100 %", $"{P(c.Utilization * 100, "0")} %", c.Utilization <= 1));
            var coreMarks = ConcreteMemberDesigner.ColumnRebars(model, id, forces) is { } drawn ? ConcreteMemberDesigner.ScheduleOf(drawn) : [];
            foreach (var s in BarSchedule.Summary(coreMarks))
                Summary.Add(SummaryRow.Of(s, _l.Culture));
            TotalText = _l.Format("concreteModule.total", coreMarks.Sum(m => m.Mass).ToString("0.0", _l.Culture));
            ElementMessage = result.Checks.Any(c => c.Utilization > 1) ? _l["concreteModule.fails"]
                : result.Notes.FirstOrDefault(n => n.Id.StartsWith("BARRAS_GRAVADAS", StringComparison.Ordinal))?.Message ?? _l["concreteModule.composite"];
            return;
        }

        var check = detail.Check;
        double S(string name) => check.Trail.Symbols.FirstOrDefault(s => s.Name == name)?.Value ?? double.NaN;
        string Num(double v, string f = "0.##") => double.IsFinite(v) ? v.ToString(f, _l.Culture) : "—";
        ForcesText = _l.Format("concreteModule.forces.column", Num(S("Nd")), Num(S("Md,tot,y")), Num(S("Md,tot,z")), check.Combination,
            Num(check.Utilization * 100));
        var (bars, stirrups) = (detail.Bars, detail.Stirrups);
        BottomCount = bars.Count.ToString(CultureInfo.InvariantCulture);
        BottomDiameter = Num(bars.Diameter * 1000, "0.#");
        TopCount = TopDiameter = "";
        StirrupDiameter = Num(stirrups.Diameter * 1000, "0.#");
        StirrupSpacing = Num(stirrups.Spacing * 100, "0.#");
        _shownStirrups = (StirrupDiameter, StirrupSpacing);
        StirrupText = _l.Format("concreteModule.column.bars", bars.ToString(), Num(detail.RequiredArea * 1e4), stirrups.ToString());
        ShowInteraction(model, id, detail, saved?.Longitudinal is not null);
        ColumnSection = (detail.Width, detail.Height, detail.Cover, bars.Count, bars.Diameter, detail.Circle, detail.Positions);
        foreach (var c in detail.Checks)
        {
            var scale = c.Unit == "m" ? 100 : 1;
            var unit = c.Unit == "m" ? "cm" : c.Unit;
            Checks.Add(new DetailingRow(c.Title, c.Item, $"{Num(c.Required * scale)} {unit}".Trim(), $"{Num(c.Provided * scale)} {unit}".Trim(), c.Ok));
        }

        IReadOnlyList<BarMark> marks = ConcreteMemberDesigner.ColumnRebars(model, id, forces) is { } rebars ? ConcreteMemberDesigner.ScheduleOf(rebars) : [];
        foreach (var s in BarSchedule.Summary(marks))
            Summary.Add(SummaryRow.Of(s, _l.Culture));
        TotalText = _l.Format("concreteModule.total", Num(marks.Sum(m => m.Mass), "0.0"));
        if (!detail.Ok)
            ElementMessage = _l["concreteModule.fails"];
    }

    // ---------- Quantitativo ----------

    public ObservableCollection<QuantityRow> QuantityRows { get; } = [];

    [ObservableProperty] private string _quantityText = "";

    /// <summary>Quantitativo do modelo: volume, fôrma e aço das vigas e pilares de concreto, e o aço por bitola.</summary>
    [RelayCommand]
    private void ComputeQuantities()
    {
        QuantityRows.Clear();
        Quantities.Clear();
        Rates.Clear();
        var set = _results();
        if (!set.HasResults)
        {
            QuantityText = _l["concreteModule.error.noResults"];
            return;
        }

        var model = Model();
        var q = ConcreteMemberDesigner.Quantities(model, new ResultDesignForces(set),
            slabSteel: Reacao.Editor.Results.SlabChecks.Flexure(model, set).ToDictionary(s => s.Plate, s => (s.AsBottomX, s.AsBottomY, s.AsTopX, s.AsTopY)),
            slabMoments: Reacao.Editor.Results.SlabChecks.Moments(model, set), ribbedSteel: Reacao.Editor.Results.SlabChecks.RibbedSteel(model, set),
            slabStuds: Reacao.Editor.Results.SlabChecks.Studs(Reacao.Editor.Results.SlabChecks.PunchingChecks(model, set)),
            wallLayers: Reacao.Editor.Results.SlabChecks.WallLayers(Reacao.Editor.Results.SlabChecks.Walls(model, set))) with { Stairs = Reacao.Editor.Results.StairDetail.Quantities(model) };
        string Num(double v, string f = "0.##") => v.ToString(f, _l.Culture);
        foreach (var m in q.Members)
            QuantityRows.Add(new QuantityRow(m.MemberId, _l[m.Role == MemberRole.Column ? "concreteModule.quantity.column" : "concreteModule.quantity.beam"],
                Num(m.Volume, "0.000"), Num(m.Formwork), m.Marks.Count == 0 ? "—" : Num(m.SteelMass, "0.0")));
        foreach (var (rows, kind) in new[] { (q.Slabs, "concreteModule.quantity.slab"), (q.Walls, "concreteModule.quantity.wall"), (q.Foundations, "concreteModule.quantity.foundation"), (q.StripFootings, "concreteModule.quantity.strip"), (q.Stairs, "concreteModule.quantity.stair") })
            foreach (var e in rows)
                QuantityRows.Add(new QuantityRow(e.Id, _l[kind], Num(e.Volume, "0.000"), Num(e.Formwork), e.Steel.Count == 0 ? "—" : Num(e.SteelMass, "0.0")));
        foreach (var s in q.Summary)
            Quantities.Add(SummaryRow.Of(s, _l.Culture));
        foreach (var r in q.Rates)
            Rates.Add(new RateRow(_l.Format(r.Unusual ? "concreteModule.rate.unusual" : "concreteModule.rate.row", _l["concreteModule.rate." + r.Kind],
                Num(r.Rate, "0"), Num(r.Low, "0"), Num(r.High, "0")), r.Unusual));
        QuantityText = _l.Format("concreteModule.quantity.total", Num(q.Volume, "0.00"), Num(q.Formwork, "0.0"), Num(q.SteelMass, "0.0"),
            Num(q.Rate, "0"));
        _lastQuantities = q;
        ExportQuantitiesCommand.NotifyCanExecuteChanged();
    }

    private ConcreteQuantities? _lastQuantities;

    /// <summary>Pergunta onde gravar a planilha do quantitativo (nulo: cancelou).</summary>
    public Func<Task<string?>>? PickQuantitiesPath { get; set; }

    /// <summary>Planilha do último quantitativo calculado; nula antes de calcular.</summary>
    public string? QuantitiesCsv() => _lastQuantities is { } q ? Reacao.Editor.Reports.ConcreteQuantitiesCsv.Write(q) : null;

    /// <summary>Grava a planilha (CSV) do quantitativo por elemento: volume, fôrma, aço, aço por bitola e taxas.</summary>
    [RelayCommand(CanExecute = nameof(HasQuantities))]
    private async Task ExportQuantities()
    {
        if (QuantitiesCsv() is not { } csv || PickQuantitiesPath is null || await PickQuantitiesPath() is not { } path)
            return;
        try
        {
            await File.WriteAllTextAsync(path, csv, new System.Text.UTF8Encoding(true));
            QuantityText = _l.Format("results.export.done", path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            QuantityText = e.Message;
        }
    }

    private bool HasQuantities() => _lastQuantities is not null;

    public ObservableCollection<SummaryRow> Quantities { get; } = [];

    /// <summary>Taxa de aço por tipo de peça (vigas, pilares, lajes, fundações), com aviso fora da faixa usual.</summary>
    public ObservableCollection<RateRow> Rates { get; } = [];
}
