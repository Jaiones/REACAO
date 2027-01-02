using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reacao.App.Localization;
using Reacao.App.ViewModels;
using Reacao.Codes;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;

namespace Reacao.App.Modules.Fundacoes;

/// <summary>
/// Aba da sapata corrida da janela de Fundações (formato 69, ADR 0293): dimensiona, verifica e grava a sapata sob parede de alvenaria, com a
/// carga digitada, ou sob parede de concreto do modelo, com as reações do cálculo (<see cref="StripFootingChecks"/>).
/// </summary>
public sealed partial class StripFootingsViewModel(Localizer l, Func<ResultSet> results, Action<EditCommand>? run) : ObservableObject
{
    private ModelDocument _document = ModelDocument.Empty();
    private IReadOnlyCollection<int> _picked = [];
    private bool _refreshing;

    public ObservableCollection<Choice<StripFooting>> Items { get; } = [];

    public ObservableCollection<FootingCheckRow> Checks { get; } = [];

    public ObservableCollection<string> Notes { get; } = [];

    [ObservableProperty] private Choice<StripFooting>? _item;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsMasonry))] private string _wall = "";
    [ObservableProperty] private string _dead = "";
    [ObservableProperty] private string _live = "0";
    [ObservableProperty] private string _thickness = (0.14).ToString(CultureInfo.CurrentCulture);
    [ObservableProperty] private string _length = "";
    [ObservableProperty] private string _soil = "";
    [ObservableProperty] private string _fck = "25";
    [ObservableProperty] private string _cover = (0.05).ToString(CultureInfo.CurrentCulture);
    [ObservableProperty] private string _fill = "";
    [ObservableProperty] private string _friction = "";
    [ObservableProperty] private string _b = "";
    [ObservableProperty] private string _h = "";
    [ObservableProperty] private string _mainPhi = "";
    [ObservableProperty] private string _mainSpacing = "";
    [ObservableProperty] private string _distPhi = "";
    [ObservableProperty] private string _distSpacing = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsEdge))] private Choice<StripEdge> _edge = new(l["strips.edge.none"], StripEdge.None);
    [ObservableProperty] private string _tieSpacing = "";
    [ObservableProperty] private string _tieSpan = "";
    [ObservableProperty] private string _tieWidth = (0.14).ToString(CultureInfo.CurrentCulture);
    [ObservableProperty] private string _tieHeight = (0.30).ToString(CultureInfo.CurrentCulture);
    [ObservableProperty] private string _tieInner = "";
    [ObservableProperty] private string _tieText = "";
    [ObservableProperty] private string _error = "";
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private FootingCheckRow? _selectedCheck;

    /// <summary>A sapata do corte desenhado: a última dimensionada, verificada ou escolhida na lista.</summary>
    [ObservableProperty] private StripFooting? _drawn;

    public IReadOnlyList<Choice<StripEdge>> Edges { get; } =
        [new(l["strips.edge.none"], StripEdge.None), new(l["strips.edge.left"], StripEdge.Left), new(l["strips.edge.right"], StripEdge.Right)];

    /// <summary>Parede rente a uma borda: mostra os campos das travessas.</summary>
    public bool IsEdge => Edge.Value != StripEdge.None;

    private IReadOnlyList<FoundationBars>? _tieBars; // da última dimensionada ou gravada

    /// <summary>Carga, espessura e comprimento digitados; com parede do modelo, são os dela.</summary>
    public bool IsMasonry => Wall.Trim().Length == 0;

    /// <summary>Relê as sapatas do documento; os campos só mudam se a escolhida mudou de fato.</summary>
    public void Refresh(ModelDocument d, SelectionSet selection)
    {
        _document = d;
        _picked = [.. selection.Plates.Where(p => d.Plates.TryGetValue(p, out var plate) && SlabChecks.IsConcreteWall(plate))];
        if (d.StripFootings.SequenceEqual(Items.Select(i => i.Value)))
            return;
        var id = Item?.Value.Id;
        _refreshing = true;
        Items.Clear();
        foreach (var f in d.StripFootings)
            Items.Add(new(f.Wall is { } wall ? l.Format("strips.item", f.Id, wall) : l.Format("strips.item.masonry", f.Id), f));
        Item = Items.FirstOrDefault(i => i.Value.Id == id) ?? (id is null ? Items.FirstOrDefault() : null);
        _refreshing = false;
        if (Item is { } chosen)
            Show(chosen.Value);
    }

    partial void OnItemChanged(Choice<StripFooting>? value)
    {
        if (!_refreshing && value is not null)
            Show(value.Value);
    }

    private void Show(StripFooting f)
    {
        Clear();
        Wall = f.Wall?.ToString(CultureInfo.InvariantCulture) ?? "";
        (Dead, Live, Soil, Fck, Cover) = (Num(f.Dead), Num(f.Live), Num(f.SoilPressure), Num(f.Fck / 1000), Num(f.Cover));
        (Fill, Friction) = (f.FillHeight is { } h ? Num(h) : "", f.SoilFriction is { } mu ? Num(mu) : "");
        Edge = Edges.First(e => e.Value == f.Edge);
        ShowSize(f);
    }

    private void ShowSize(StripFooting f)
    {
        (Thickness, Length, B, H) = (Num(f.WallThickness), Num(f.Length), Num(f.B), Num(f.H));
        (MainPhi, MainSpacing) = f.Main is { } m ? (Num(m.Diameter * 1000), Num(m.Spacing * 100)) : ("", "");
        (DistPhi, DistSpacing) = f.Distribution is { } d ? (Num(d.Diameter * 1000), Num(d.Spacing * 100)) : ("", "");
        (TieSpacing, TieSpan) = f.Tie is { } t ? (Num(t.Spacing), Num(t.Span)) : ("", "");
        if (f.Tie is { } beam)
            (TieWidth, TieHeight) = (Num(beam.Width), Num(beam.Height));
        TieInner = f.Tie is { Held: true } held ? held.InnerStrip is { } strip ? $"SC{strip}" : string.Join("; ", held.InnerNodes!) : "";
        _tieBars = f.Tie?.Bars;
        TieText = _tieBars is null ? "" : l.Format("strips.tie.bars", string.Join("; ", _tieBars.Select(b =>
            $"{b.Position.Replace("viga ", "", StringComparison.Ordinal)}: " + (b.Spacing is { } s ? $"φ {Num(b.Diameter * 1000)} c/{Num(s * 100)}" : $"{b.Count} φ {Num(b.Diameter * 1000)}"))));
        Drawn = f;
    }

    private void Clear()
    {
        Error = Summary = "";
        Checks.Clear();
        Notes.Clear();
        SelectedCheck = null;
    }

    /// <summary>Sapata nova; o solo, o concreto e a parede ficam, para repetir.</summary>
    [RelayCommand]
    private void New()
    {
        Item = null;
        Wall = B = H = MainPhi = MainSpacing = DistPhi = DistSpacing = "";
        (TieText, _tieBars) = ("", null);
        Drawn = null;
        Clear();
    }

    [RelayCommand]
    private void FromSelection()
    {
        Error = _picked.Count == 1 ? "" : l["strips.error.selection"];
        if (_picked.Count != 1)
            return;
        var wall = _picked.First();
        // Parede que já tem sapata corrida abre a dela, em vez de começar outra.
        if (Items.FirstOrDefault(i => i.Value.Wall == wall) is { } known)
        {
            Item = known;
            return;
        }

        New();
        Wall = wall.ToString(CultureInfo.InvariantCulture);
        var plate = _document.Plates[wall];
        var (a, b) = StripFooting.BaseOf(plate);
        (Thickness, Length) = (Num(plate.Thickness), Num((b - a).Length));
    }

    // Os campos como registro; nulo com o erro na tela. No dimensionamento a largura, a altura e as barras podem faltar.
    private StripFooting? Read(bool sizing)
    {
        static double? N(string s) => FoundationsViewModel.ParseNumber(s);
        static bool Blank(string s) => s.Trim().Length == 0;
        int? wall = null;
        if (!IsMasonry)
        {
            if (!int.TryParse(Wall.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || !_document.Plates.TryGetValue(id, out var plate) || !SlabChecks.IsConcreteWall(plate))
            {
                Error = l["strips.error.selection"];
                return null;
            }

            wall = id;
        }

        StripBars? Bars(string phi, string spacing) => N(phi) is { } d && N(spacing) is { } s ? new(d / 1000, s / 100) : null;
        bool Half(string phi, string spacing) => !(Blank(phi) && Blank(spacing)) && Bars(phi, spacing) is null;
        var tied = IsEdge && !Blank(TieSpacing);
        var (t, length) = wall is { } w ? (_document.Plates[w].Thickness, StripFooting.BaseOf(_document.Plates[w]) is var (p, q) ? (q - p).Length : 0) : (N(Thickness), N(Length));
        if (t is not { } thickness || length is not { } meters || N(Soil) is not { } soil || N(Fck) is not { } fck || N(Cover) is not { } cover
            || (wall is null && ((!Blank(Dead) && N(Dead) is null) || (!Blank(Live) && N(Live) is null))) || (!Blank(Fill) && N(Fill) is null) || (!Blank(Friction) && N(Friction) is null)
            || (IsEdge && Blank(TieSpacing) != Blank(TieSpan)) || (tied && (N(TieSpacing) is null || N(TieSpan) is null || N(TieWidth) is null || N(TieHeight) is null))
            || (!sizing && (N(B) is null || N(H) is null || Half(MainPhi, MainSpacing) || Half(DistPhi, DistSpacing))))
        {
            Error = l["strips.error.number"];
            return null;
        }

        if (Inner() is not var (nodes, strip) || (!tied && !Blank(TieInner) && IsEdge))
        {
            Error = l["strips.error.inner"];
            return null;
        }

        var f = new StripFooting(Item?.Value.Id ?? StripFootingEdits.NextId(_document), thickness, meters, sizing ? thickness + 0.1 : N(B)!.Value, sizing ? cover + 1 : N(H)!.Value, cover, fck * 1000, soil)
        {
            Wall = wall, Dead = wall is null ? N(Dead) ?? 0 : 0, Live = wall is null ? N(Live) ?? 0 : 0, FillHeight = N(Fill), FillUnitWeight = Item?.Value.FillUnitWeight, SoilFriction = N(Friction),
            Edge = Edge.Value, Tie = tied ? new(N(TieSpacing)!.Value, N(TieSpan)!.Value, N(TieWidth)!.Value, N(TieHeight)!.Value) { Bars = sizing ? null : _tieBars, InnerNodes = nodes, InnerStrip = strip } : null,
            Main = sizing ? null : Bars(MainPhi, MainSpacing), Distribution = sizing ? null : Bars(DistPhi, DistSpacing),
        };
        if (f.Validate() is { Count: > 0 } errors)
        {
            Error = string.Join(Environment.NewLine, errors);
            return null;
        }

        if (wall is null && f.Dead + f.Live <= 0)
            Error = l["strips.error.load"];
        else if (wall is not null && results().Model is null)
            Error = l["foundations.error.noResults"];
        return Error.Length == 0 ? f : null;
    }

    // "5; 8" são pilares e "SC2", outra sapata corrida; nulo = texto que não se entende.
    private (IReadOnlyList<int>? Nodes, int? Strip)? Inner()
    {
        var parts = TieInner.Split([';', ',', ' '], StringSplitOptions.RemoveEmptyEntries);
        static int? Id(string s) => int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;
        if (parts.Length == 0)
            return (null, null);
        if (parts.Length == 1 && parts[0].StartsWith("SC", StringComparison.OrdinalIgnoreCase))
            return Id(parts[0][2..]) is { } strip ? (null, strip) : null;
        return parts.Select(Id).ToList() is var ids && ids.All(i => i is not null) ? (ids.ConvertAll(i => i!.Value), null) : null;
    }

    /// <summary>A menor sapata que atende, com as barras, nos campos; o projeto só muda com Gravar.</summary>
    [RelayCommand]
    private void Size()
    {
        Clear();
        if (Read(sizing: true) is not { } f)
            return;
        var model = ModelBridge.ToModel(_document);
        var sized = StripFootingChecks.Size(model, results(), f);
        if (sized is null)
        {
            // Sem sapata que sirva, o motivo está nas notas da verificação (base sem apoio, parede tracionada).
            ShowResult(StripFootingChecks.One(model, results(), f));
            (Error, Summary) = (l["strips.error.size"], "");
            return;
        }

        ShowSize(sized);
        ShowResult(StripFootingChecks.One(model, results(), sized));
        if (Item?.Value != sized)
            Notes.Insert(0, l["strips.notSaved"]);
    }

    [RelayCommand]
    private void Check()
    {
        Clear();
        if (Read(sizing: false) is not { } f)
            return;
        Drawn = f;
        ShowResult(StripFootingChecks.One(ModelBridge.ToModel(_document), results(), f));
    }

    [RelayCommand]
    private void Save()
    {
        Error = "";
        if (run is null || Read(sizing: false) is not { } f)
            return;
        try
        {
            run(StripFootingEdits.Set(f));
            Item = Items.FirstOrDefault(i => i.Value.Id == f.Id);
            Check();
        }
        catch (ArgumentException e)
        {
            Error = e.Message;
        }
    }

    [RelayCommand]
    private void Delete()
    {
        if (run is null || Item is not { } chosen)
            return;
        run(StripFootingEdits.Remove([chosen.Value.Id]));
        New();
    }

    private void ShowResult(MemberCheckResult result)
    {
        foreach (var c in result.Checks)
            Checks.Add(new FootingCheckRow(c.Title, c.Combination, Text(c.Utilization), c.Ok,
                string.Join("\n", c.Trail.Symbols.Select(x => $"{x.Name} = {x.Value.ToString("G5", l.Culture)} {x.Unit}: {x.Meaning}").Prepend(c.Trail.ToText()))));
        foreach (var n in result.Notes)
            Notes.Add(n.Message);
        SelectedCheck = Checks.FirstOrDefault(c => !c.Ok) ?? Checks.FirstOrDefault();
        var fails = result.Checks.Count(c => !c.Ok) + result.Notes.Count(n => n.Kind == CriteriaIssueKind.Error);
        Summary = fails == 0 ? l[result.Notes.Any(PendingChecks.IsPending) ? "strips.pending" : "foundations.ok"] : l.Format("foundations.fail", fails);
    }

    private string Num(double v) => v.ToString("0.###", l.Culture);

    private string Text(double v) => double.IsFinite(v) ? v.ToString("0.00", l.Culture) : "∞";
}
