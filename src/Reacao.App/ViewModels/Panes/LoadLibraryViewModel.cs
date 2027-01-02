using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;
using Reacao.App.Settings;
using Reacao.Core.Model;
using Reacao.Editor.Catalog;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Item da biblioteca na lista.</summary>
public sealed record LoadItemRow(LoadItem Item, string Name, string Group, string Value, string Nature);

/// <summary>Linha da conferência: cor, cargas, valores, quantidade, resultante e situação.</summary>
public sealed record LoadAuditLine(LoadAuditRow Row, string Swatch, string Title, string Value, string Case, string Count, string Amount, string Total,
    string Status, bool NeedsLook);

/// <summary>Cores e textos da conferência no modelo.</summary>
public sealed record LoadPainting(IReadOnlyDictionary<int, uint> Members, IReadOnlyDictionary<int, uint> Plates, IReadOnlyDictionary<int, uint> Panels,
    IReadOnlyDictionary<int, string> MemberNotes, IReadOnlyDictionary<(bool Panel, int Id), string> Labels);

/// <summary>
/// Biblioteca de cargas (tabelas da NBR 6120:2019 e as cargas do usuário), com o lançamento na seleção, e a conferência das
/// cargas lançadas: uma linha por carga, com a cor dela no modelo e os elementos onde está (ADR 0297).
/// </summary>
public sealed partial class LoadLibraryViewModel : Document
{
    private readonly Func<ModelDocument> _document;
    private readonly Func<SelectionSet> _selection;
    private readonly Action<SelectionSet> _select;
    private readonly Func<EditCommand, bool> _run;
    private readonly UserLoadStore _store;
    private List<UserLoad> _custom;
    private bool _filling;

    public LoadLibraryViewModel(Localizer l, Func<ModelDocument> document, Func<SelectionSet> selection, Action<SelectionSet> select,
        Func<EditCommand, bool> run, UserLoadStore store)
    {
        L = l;
        (_document, _selection, _select, _run, _store) = (document, selection, select, run, store);
        var (loads, error) = store.Load();
        _custom = [.. loads];
        _fileError = error;
        _message = error ?? "";
        Id = "LoadLibrary";
        CanClose = true;
        CanFloat = true;
        BuildTexts();
        L.OnLanguageChange(this, BuildTexts);
    }

    public Localizer L { get; }

    /// <summary>Aba aberta: a conferência ou a biblioteca.</summary>
    [ObservableProperty]
    private bool _showsAudit;

    public bool ShowsLibrary
    {
        get => !ShowsAudit;
        set => ShowsAudit = !value;
    }

    partial void OnShowsAuditChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowsLibrary));
        RefreshAudit();
    }

    [ObservableProperty]
    private string _message;

    // ---- Biblioteca ----

    public ObservableCollection<Choice<LoadFamily?>> Families { get; } = [];

    public ObservableCollection<Choice<string?>> Groups { get; } = [];

    [ObservableProperty]
    private IReadOnlyList<LoadItemRow> _items = [];

    [ObservableProperty]
    private Choice<LoadFamily?>? _family;

    [ObservableProperty]
    private Choice<string?>? _group;

    [ObservableProperty]
    private string _search = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasItem), nameof(IsCustom), nameof(Note))]
    private LoadItemRow? _selected;

    public bool HasItem => Selected is not null;

    public bool IsCustom => Selected?.Item.Family == LoadFamily.Custom;

    public string Note => Selected?.Item is { } i ? string.Join(" ", new[] { i.Reference.Length > 0 ? i.Reference + "." : "", i.Note }.Where(s => !string.IsNullOrEmpty(s))) : "";

    /// <summary>Em linha, nas vigas; falso = por área, nas lajes e nos panos.</summary>
    [ObservableProperty]
    private bool _onLine;

    public bool OnArea
    {
        get => !OnLine;
        set => OnLine = !value;
    }

    [ObservableProperty]
    private string _factor = "";

    [ObservableProperty]
    private bool _replace;

    public ObservableCollection<Choice<int?>> Cases { get; } = [];

    [ObservableProperty]
    private Choice<int?>? _case;

    public bool NeedsFactor => Selected?.Item.NeedsFactor(OnLine) == true;

    public string FactorLabel => L[OnLine ? "loadlib.factor.line" : "loadlib.factor.area"];

    /// <summary>O que o botão vai lançar, ou o que falta.</summary>
    [ObservableProperty]
    private string _preview = "";

    [ObservableProperty]
    private bool _canApply;

    partial void OnFamilyChanged(Choice<LoadFamily?>? value)
    {
        if (_filling)
            return;
        Fill(Groups, [new(L["loadlib.allGroups"], null), .. All().Where(InFamily).Select(i => i.Group).Where(g => g.Length > 0).Distinct().Select(g => new Choice<string?>(g, g))]);
        Group = Groups[0];
        Filter();
    }

    partial void OnGroupChanged(Choice<string?>? value) => Filter();

    partial void OnSearchChanged(string value) => Filter();

    partial void OnSelectedChanged(LoadItemRow? value)
    {
        if (value is null)
        {
            SelectionChanged();
            return;
        }

        OnLine = value.Item.LineByDefault;
        BuildCases(keep: true);
        SelectionChanged();
    }

    partial void OnOnLineChanged(bool value)
    {
        OnPropertyChanged(nameof(OnArea));
        SelectionChanged();
    }

    partial void OnFactorChanged(string value) => SelectionChanged();

    private IEnumerable<LoadItem> All() => _custom.Select(LoadLibrary.ToItem).Concat(LoadLibrary.Nbr);

    private bool InFamily(LoadItem i) => Family?.Value is not { } f || i.Family == f;

    private void Filter()
    {
        if (_filling)
            return;
        var words = Search.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool Has(string text, string word) => CultureInfo.InvariantCulture.CompareInfo.IndexOf(text, word, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
        var keep = Selected?.Item.Id;
        Items = All().Where(InFamily).Where(i => Group?.Value is not { } g || i.Group == g)
            .Where(i => words.All(w => Has(i.Name, w) || Has(i.Group, w)))
            .Select(i => new LoadItemRow(i, i.Name, i.Group, $"{N(i.Value)} {i.Unit}", L[i.Variable ? "nature.Variable" : "nature.Permanent"])).ToList();
        Selected = Items.FirstOrDefault(i => i.Item.Id == keep);
    }

    private void BuildCases(bool keep)
    {
        if (Selected?.Item is not { } item)
            return;
        var was = keep ? Case?.Value : null;
        var nature = item.Variable ? LoadNature.Variable : LoadNature.Permanent;
        // O caso do peso próprio fica por último: a carga lançada nele se confunde com o que o programa gera.
        Fill(Cases, [.. LoadAudit.CasesOf(_document(), nature).OrderBy(c => c.IncludeSelfWeight).Select(c => new Choice<int?>(c.Name, c.Key)), new(L.Format("loadlib.newCase", NewCaseName(item)), null)]);
        Case = Cases.FirstOrDefault(c => was is not null && c.Value == was) ?? Cases[0];
    }

    private string NewCaseName(LoadItem item)
    {
        var name = L[item.Variable ? "loadlib.case.Variable" : "loadlib.case.Permanent"];
        var taken = _document().LoadCases.Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Enumerable.Range(1, int.MaxValue).Select(n => n == 1 ? name : $"{name} {n}").First(n => !taken.Contains(n));
    }

    private double? FactorValue() => !NeedsFactor ? 1 : Number(Factor) is { } v and > 0 ? v : null;

    /// <summary>A seleção, o item ou a medida mudou: refaz o que o botão vai lançar.</summary>
    public void SelectionChanged()
    {
        OnPropertyChanged(nameof(NeedsFactor));
        OnPropertyChanged(nameof(FactorLabel));
        CanApply = false;
        if (Selected?.Item is not { } item)
        {
            Preview = L["loadlib.pickItem"];
            return;
        }

        if (!item.Fits(OnLine))
        {
            Preview = L[OnLine ? "loadlib.onlyArea" : "loadlib.onlyLine"];
            return;
        }

        if (FactorValue() is not { } factor)
        {
            Preview = L.Format("loadlib.needFactor", FactorLabel);
            return;
        }

        var on = LoadLibraryEdits.Targets(_document(), _selection(), OnLine, item.Variable);
        var value = $"{N(item.Source(factor).Expected)} {(OnLine ? "kN/m" : "kN/m²")}";
        CanApply = !on.IsEmpty;
        Preview = on.IsEmpty ? L.Format(OnLine ? "loadlib.pickBeams" : "loadlib.pickSlabs", value)
            : L.Format(OnLine ? "loadlib.ready.line" : "loadlib.ready.area", value, on.Count);
    }

    [RelayCommand]
    public void Apply()
    {
        SelectionChanged();
        if (!CanApply || Selected?.Item is not { } item || Case is not { } target || FactorValue() is not { } factor)
            return;
        var (name, count) = (target.Value is null ? NewCaseName(item) : target.Label, LoadLibraryEdits.Targets(_document(), _selection(), OnLine, item.Variable).Count);
        var key = target.Value ?? _document().NextLoadCaseKey;
        if (!_run(LoadLibraryEdits.Apply(item, OnLine, factor, target.Value, name, _selection(), Replace)))
            return;
        Message = L.Format("loadlib.applied", item.Name, count, name);
        BuildCases(keep: false);
        Case = Cases.FirstOrDefault(c => c.Value == key) ?? Case;
    }

    // ---- Cargas do usuário ----

    [ObservableProperty]
    private string _newName = "";

    [ObservableProperty]
    private string _newValue = "";

    [ObservableProperty]
    private string _newUnit = LoadLibrary.Units[0];

    [ObservableProperty]
    private bool _newVariable;

    public IReadOnlyList<string> Units => LoadLibrary.Units;

    // Arquivo ilegível: gravar por cima apagaria as cargas que o usuário tinha.
    private readonly string? _fileError;

    [RelayCommand]
    public void AddCustom()
    {
        var load = new UserLoad("usuario:" + Guid.NewGuid().ToString("N"), "", NewName.Trim(), Number(NewValue) ?? 0, NewUnit, NewVariable);
        if (LoadLibrary.Problem(load) is { } problem)
        {
            Message = L[problem];
            return;
        }

        if (!SaveCustom([.. _custom, load]))
            return;
        Message = L.Format("loadlib.custom.added", load.Name);
        (NewName, NewValue, Search) = ("", "", "");
        Family = Families.First(f => f.Value == LoadFamily.Custom);
        Filter();
        Selected = Items.FirstOrDefault(i => i.Item.Id == load.Id);
    }

    /// <summary>Tira a carga da biblioteca; as já lançadas continuam no projeto, com o nome.</summary>
    [RelayCommand]
    public void DeleteCustom()
    {
        if (Selected?.Item is not { Family: LoadFamily.Custom } item || !SaveCustom([.. _custom.Where(u => u.Id != item.Id)]))
            return;
        Message = L.Format("loadlib.custom.deleted", item.Name);
        Filter();
    }

    private bool SaveCustom(List<UserLoad> loads)
    {
        if ((_fileError ?? _store.Save(loads)) is { } error)
        {
            Message = error;
            return false;
        }

        _custom = loads;
        return true;
    }

    // ---- Conferência ----

    public ObservableCollection<Choice<string>> AuditFilters { get; } = [];

    [ObservableProperty]
    private Choice<string>? _auditFilter;

    [ObservableProperty]
    private IReadOnlyList<LoadAuditLine> _lines = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanIdentify), nameof(IdentifyLabel))]
    private LoadAuditLine? _line;

    /// <summary>Pinta o modelo com a cor de cada linha.</summary>
    [ObservableProperty]
    private bool _paint = true;

    [ObservableProperty]
    private string _auditSummary = "";

    /// <summary>Cores no modelo; nulas com a biblioteca à mostra ou sem pintar.</summary>
    [ObservableProperty]
    private LoadPainting? _painting;

    public bool CanIdentify => Line?.Row.Kind is LoadAuditKind.Area or LoadAuditKind.Line && Selected is not null;

    public string IdentifyLabel => Selected is { } s ? L.Format("loadaudit.identify", s.Name) : L["loadaudit.identify.pick"];

    partial void OnPaintChanged(bool value) => RefreshAudit();

    partial void OnAuditFilterChanged(Choice<string>? value)
    {
        if (!_filling)
            RefreshAudit();
    }

    partial void OnLineChanged(LoadAuditLine? value)
    {
        if (value is { Row.Elements.IsEmpty: false } && !_filling)
            _select(value.Row.Elements);
    }

    /// <summary>O documento mudou.</summary>
    public void Refresh()
    {
        BuildCases(keep: true);
        SelectionChanged();
        BuildAuditFilters();
        RefreshAudit();
    }

    private void BuildAuditFilters()
    {
        var was = AuditFilter?.Value;
        var d = _document();
        Fill(AuditFilters,
        [
            new(L["loadaudit.filter.Variable"], "Variable"), new(L["loadaudit.filter.Permanent"], "Permanent"),
            .. new[] { LoadNature.Variable, LoadNature.Permanent }.SelectMany(n => LoadAudit.CasesOf(d, n)).Select(c => new Choice<string>(c.Name, "case:" + c.Key)),
            .. LoadAudit.SingleCases(d).Select(c => new Choice<string>(L.Format(LoadAudit.IsWind(c) ? "loadaudit.filter.wind" : "loadaudit.filter.seismic", c.Name), "case:" + c.Key)),
        ]);
        _filling = true;
        AuditFilter = AuditFilters.FirstOrDefault(f => f.Value == was) ?? AuditFilters[0];
        _filling = false;
    }

    private void RefreshAudit()
    {
        if (!ShowsAudit)
        {
            Painting = null;
            return;
        }

        if (AuditFilter?.Value is not { } filter)
            return;
        var d = _document();
        // "Sem carga" só na soma de todos os casos da natureza: num caso só, a laje pode ter a carga em outro.
        var whole = !filter.StartsWith("case:", StringComparison.Ordinal);
        List<int> keys = whole ? [.. LoadAudit.CasesOf(d, Enum.Parse<LoadNature>(filter)).Select(c => c.Key)] : [int.Parse(filter[5..], CultureInfo.InvariantCulture)];
        var rows = LoadAudit.Of(d, keys, missing: whole);
        var keep = Line?.Title;
        _filling = true;
        Lines = rows.Select(ToLine).ToList();
        Line = Lines.FirstOrDefault(r => r.Title == keep);
        _filling = false;
        var typed = rows.Count(r => r.Untagged);
        var changed = rows.Count(r => r.Changed);
        var wind = rows.Where(r => r.Kind == LoadAuditKind.Pressure).ToList();
        AuditSummary = wind.Count > 0
            ? L.Format("loadaudit.summary.wind", wind.Sum(r => r.Count), N(wind.Min(r => r.Parts.Min(p => p.Min))), N(wind.Max(r => r.Parts.Max(p => p.Max))))
            : L.Format("loadaudit.summary", N(Math.Round(rows.Where(r => r.Kind != LoadAuditKind.Pressure).Sum(r => r.Total), 1)), typed, changed);
        Painting = Paint ? ToPainting(Lines) : null;
    }

    /// <summary>Marca as cargas da linha com o item escolhido na biblioteca, sem mudar os valores.</summary>
    [RelayCommand]
    public void Identify()
    {
        if (Line is not { } line || Selected?.Item is not { } item || !CanIdentify)
            return;
        Message = _run(LoadLibraryEdits.Identify(line.Row.Loads, item)) ? L.Format("loadaudit.identified", line.Row.Loads.Count, item.Name) : L["loadaudit.identify.none"];
    }

    private LoadAuditLine ToLine(LoadAuditRow r)
    {
        var area = r.Kind is LoadAuditKind.Area or LoadAuditKind.Stair or LoadAuditKind.Pressure;
        var unit = area ? "kN/m²" : "kN/m";
        string Range(double a, double b) => Math.Abs(b - a) < 0.005 ? N(b) : L.Format("loadaudit.range", N(a), N(b));
        string Value(LoadAuditPart p) => $"{Range(p.Min, p.Max)} {unit}" + (p.Source is { } s && (area ? s.Unit == "kN/m³" : s.Unit == "kN/m²")
            ? $" ({N(s.Weight)} {s.Unit} × {Range(p.Min / s.Weight, p.Max / s.Weight)} m)" : "");
        var (title, value) = r.Kind switch
        {
            LoadAuditKind.Missing => (L["loadaudit.missing"], "—"),
            LoadAuditKind.Other => (L["loadaudit.other"], "—"),
            LoadAuditKind.Stair => (L["loadaudit.stair"], Value(r.Parts[0])),
            // Com faixas, a média do pano e entre parênteses a menor e a maior zona.
            LoadAuditKind.Pressure => (L[r.Parts[0].Max <= 0 ? "loadaudit.suction" : "loadaudit.pressure"],
                string.Join(" + ", r.Parts.Select(p => Math.Abs(p.Max - p.Min) < 0.005 ? $"{N(p.Max)} {unit}" : L.Format("loadaudit.bands", N(r.Total / r.Amount), N(p.Min), N(p.Max), unit)))),
            _ => (string.Join(" + ", r.Parts.Select(p => p.Source?.Name ?? L["loadaudit.typed"])), string.Join(" + ", r.Parts.Select(Value))),
        };
        var status = r.Kind == LoadAuditKind.Missing ? L["loadaudit.status.missing"]
            : r.Changed ? L["loadaudit.status.changed"]
            : r.Untagged ? L["loadaudit.status.typed"]
            : r.Kind is LoadAuditKind.Area or LoadAuditKind.Line ? L["loadaudit.status.ok"] : "";
        return new LoadAuditLine(r, r.Color == 0 ? "Transparent" : "#" + r.Color.ToString("X8", CultureInfo.InvariantCulture), title, value,
            string.Join(", ", r.Parts.Select(p => p.Case).Distinct()), r.Count.ToString(L.Culture),
            r.Amount == 0 ? "" : $"{r.Amount.ToString("0.0", L.Culture)} {(r.Kind == LoadAuditKind.Line ? "m" : "m²")}",
            r.Kind is LoadAuditKind.Area or LoadAuditKind.Line ? r.Total.ToString("0.0", L.Culture) + " kN"
                : r.Kind == LoadAuditKind.Pressure ? L.Format("loadaudit.normal", r.Total.ToString("0.0", L.Culture)) : "", status,
            r.Kind == LoadAuditKind.Missing || r.Changed);
    }

    private static LoadPainting ToPainting(IEnumerable<LoadAuditLine> lines)
    {
        var painting = (Members: new Dictionary<int, uint>(), Plates: new Dictionary<int, uint>(), Panels: new Dictionary<int, uint>(),
            Notes: new Dictionary<int, string>(), Labels: new Dictionary<(bool, int), string>());
        foreach (var line in lines.Where(l => l.Row.Color != 0))
        {
            // Na laje cabe pouco: só o local ("Dormitórios"), sem o tipo de edificação.
            var label = line.Row.Parts.Any(p => p.Source is not null)
                ? string.Join(" + ", line.Row.Parts.Select(p => p.Source is { } s ? $"{s.Name.Split(": ")[^1]} {p.Max.ToString("0.##", Localizer.Instance.Culture)}" : p.Max.ToString("0.##", Localizer.Instance.Culture)))
                : line.Row.Kind == LoadAuditKind.Missing ? line.Title : line.Value;
            foreach (var id in line.Row.Elements.Members)
            {
                painting.Members[id] = line.Row.Color;
                painting.Notes[id] = $"{line.Title}: {line.Value}";
            }

            foreach (var id in line.Row.Elements.Plates)
                (painting.Plates[id], painting.Labels[(false, id)]) = (line.Row.Color, label);
            foreach (var id in line.Row.Elements.Panels)
                (painting.Panels[id], painting.Labels[(true, id)]) = (line.Row.Color, label);
        }

        return new LoadPainting(painting.Members, painting.Plates, painting.Panels, painting.Notes, painting.Labels);
    }

    // ---- Textos ----

    private void BuildTexts()
    {
        Title = L["loadlib.title"];
        var (family, group) = (Family?.Value, Group?.Value);
        var first = Families.Count == 0;
        Fill(Families, [new(L["loadlib.family.all"], null), .. Enum.GetValues<LoadFamily>().Select(f => new Choice<LoadFamily?>(L["loadlib.family." + f], f))]);
        Family = Families.First(f => f.Value == (first ? LoadFamily.Use : family));
        Group = Groups.FirstOrDefault(g => g.Value == group) ?? Groups[0];
        Refresh();
        OnPropertyChanged(nameof(IdentifyLabel));
    }

    private void Fill<T>(ObservableCollection<T> list, IReadOnlyList<T> values)
    {
        var was = _filling;
        _filling = true;
        list.Clear();
        foreach (var v in values)
            list.Add(v);
        _filling = was;
    }

    private string N(double v) => v.ToString("0.###", L.Culture);

    private static double? Number(string text) =>
        double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : null;
}
