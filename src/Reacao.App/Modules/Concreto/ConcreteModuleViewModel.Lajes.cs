using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Concrete.Slabs;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;

namespace Reacao.App.Modules.Concreto;

/// <summary>Laje de concreto da lista do módulo.</summary>
public sealed record ConcreteSlabItem(int Id, string Label)
{
    public override string ToString() => Label;
}

/// <summary>
/// Aba Lajes do módulo Concreto: As necessária pelas cascas (Wood-Armer, <see cref="SlabChecks.Flexure"/>), malhas
/// adotadas editáveis por face e direção (formato 34), verificações de 20.1 (<see cref="SlabDetailing.Check"/>) e lista
/// de ferros das malhas (<see cref="ConcreteMemberDesigner.SlabRebars"/>).
/// </summary>
public sealed partial class ConcreteModuleViewModel
{
    public ObservableCollection<ConcreteSlabItem> Slabs { get; } = [];

    public ObservableCollection<DetailingRow> SlabChecks { get; } = [];

    public ObservableCollection<SummaryRow> SlabSummary { get; } = [];

    [ObservableProperty] private ConcreteSlabItem? _selectedSlab;
    [ObservableProperty] private string _slabBottomXDiameter = "";
    [ObservableProperty] private string _slabBottomXSpacing = "";
    [ObservableProperty] private string _slabBottomYDiameter = "";
    [ObservableProperty] private string _slabBottomYSpacing = "";
    [ObservableProperty] private string _slabTopXDiameter = "";
    [ObservableProperty] private string _slabTopXSpacing = "";
    [ObservableProperty] private string _slabTopYDiameter = "";
    [ObservableProperty] private string _slabTopYSpacing = "";
    [ObservableProperty] private string _slabMessage = "";
    [ObservableProperty] private string _slabRequiredText = "";
    [ObservableProperty] private string _slabTotalText = "";

    /// <summary>Maciça, com as malhas editáveis; falso na nervurada, treliçada e de vigota.</summary>
    [ObservableProperty] private bool _slabIsMesh = true;

    /// <summary>Pavimento da laje escolhida, para o desenho em planta.</summary>
    [ObservableProperty] private SlabFloor? _slabPlan;

    /// <summary>O que o desenho mostra: <see cref="SlabPlanLayer"/>.</summary>
    [ObservableProperty] private int _slabPlanLayer;

    /// <summary>Desenho enquadrado na laje escolhida, e não no pavimento inteiro.</summary>
    [ObservableProperty] private bool _slabPlanNear;

    /// <summary>Laje destacada no desenho; o clique nele escolhe outra.</summary>
    public int SlabPlanId
    {
        get => SelectedSlab?.Id ?? 0;
        set => SelectedSlab = Slabs.FirstOrDefault(s => s.Id == value) ?? SelectedSlab;
    }

    partial void OnSelectedSlabChanged(ConcreteSlabItem? value)
    {
        OnPropertyChanged(nameof(SlabPlanId));
        RecalculateSlab();
    }

    private static bool IsRibbed(Plate p) => p.System is { Type: SlabType.Ribbed or SlabType.Lattice or SlabType.PrecastJoist };

    private static double Length(RebarPlacement b) => b.Points.Zip(b.Points.Skip(1), (p, q) => (q - p).Length).Sum();

    private (StructuralModel Model, WeakReference<ResultSet> Set, Lazy<SlabSteel> Steel)? _slabSteel;
    private SlabSteel? _floorSteel;

    // A armadura das lajes todas sai de uma vez e fica guardada: trocar de laje não refaz a conta, que na casa de 1.484 combinações
    // leva 5 s e por isso começa em segundo plano (Forces). O conjunto de resultados fica por referência fraca, para não ficar preso
    // na memória depois de fechado o projeto.
    private Lazy<SlabSteel> SteelOf(StructuralModel model, ResultSet set)
    {
        if (_slabSteel is { } s && ReferenceEquals(s.Model, model) && s.Set.TryGetTarget(out var known) && ReferenceEquals(known, set))
            return s.Steel;
        var weak = new WeakReference<ResultSet>(set);
        var steel = new Lazy<SlabSteel>(() => new SlabSteel(model, weak.TryGetTarget(out var alive) ? alive : ResultSet.Empty));
        _slabSteel = (model, weak, steel);
        return steel;
    }

    /// <summary>As de cálculo e barras das lajes de concreto do modelo, como no quantitativo e no Revit.</summary>
    private sealed class SlabSteel(StructuralModel model, ResultSet set)
    {
        private readonly IReadOnlyList<SlabMoment>? _moments = set.HasResults ? Reacao.Editor.Results.SlabChecks.Moments(model, set) : null;
        private readonly Dictionary<int, MemberRebars?> _bars = [];
        private IReadOnlyDictionary<int, (double, double, double, double)>? _required;

        public IReadOnlyList<SlabFlexureRow> Flexure { get; } = set.HasResults ? Reacao.Editor.Results.SlabChecks.Flexure(model, set) : [];

        public IReadOnlyDictionary<int, (double AsPerRib, double AsTopPerRib, double SolidTop, double SolidBottom, (double Bottom, double Top)? Cross)> Ribbed { get; } =
            set.HasResults ? Reacao.Editor.Results.SlabChecks.RibbedSteel(model, set) : new Dictionary<int, (double, double, double, double, (double, double)?)>();

        public IReadOnlyDictionary<int, IReadOnlyList<BarMark>> Studs { get; } = set.HasResults
            ? Reacao.Editor.Results.SlabChecks.Studs(Reacao.Editor.Results.SlabChecks.PunchingChecks(model, set)) : new Dictionary<int, IReadOnlyList<BarMark>>();

        public MemberRebars? Bars(int id) => _bars.TryGetValue(id, out var known) ? known : _bars[id] = Find(id);

        private MemberRebars? Find(int id)
        {
            _required ??= ConcreteMemberDesigner.WithJoists(model, Flexure.Where(r => r.Ok).ToDictionary(r => r.Plate, r => (r.AsBottomX, r.AsBottomY, r.AsTopX, r.AsTopY)), Ribbed);
            return IsRibbed(model.Plates.First(p => p.Id == id)) && !Ribbed.ContainsKey(id) ? null : ConcreteMemberDesigner.PlateRebars(model, id, _required, _moments, Ribbed);
        }
    }

    private void RefreshSlabs(ModelDocument document)
    {
        var keep = SelectedSlab?.Id;
        Slabs.Clear();
        foreach (var p in document.Plates.Values.Where(p => p.Kind == PlateKind.Slab && ConcreteMemberDesigner.IsConcrete(p.Material)).OrderBy(p => p.Id))
            Slabs.Add(new ConcreteSlabItem(p.Id, _l.Format("concreteModule.slab.item", p.Id, ((IsRibbed(p) ? p.System!.TotalHeight ?? p.Thickness : p.Thickness) * 100).ToString("0.#", _l.Culture))));
        var next = Slabs.FirstOrDefault(i => i.Id == keep) ?? Slabs.FirstOrDefault();
        if (next == SelectedSlab)
            RecalculateSlab();
        else
            SelectedSlab = next;
    }

    private bool _slabPending;

    // Só com a aba à vista, como a prumada: a conta das nervuradas leva segundos, e abrir a janela num pilar esperava por ela.
    private void RecalculateSlab()
    {
        if (_slabPending = TabIndex != SlabsTab)
            return;
        SlabMessage = SlabRequiredText = SlabTotalText = "";
        SlabChecks.Clear();
        SlabSummary.Clear();
        if (SelectedSlab is not { } item)
        {
            SlabPlan = null;
            SlabMessage = Slabs.Count == 0 ? _l["concreteModule.slab.none"] : "";
            return;
        }

        var model = Model();
        var plate = model.Plates.First(p => p.Id == item.Id);
        string Num(double v, string f = "0.##") => double.IsFinite(v) ? v.ToString(f, _l.Culture) : "—";

        string Shores(string kind) => LatticeShoring.Of(plate) is not { } e ? "" : e.Lines == 0 ? _l[$"slabPlan.{kind}.noShores"]
            : _l.Format($"slabPlan.{kind}.{(e.Lines == 1 ? "shore" : "shores")}", e.Lines, Num(e.Spacing), Num(e.LineLoad, "0.0"));

        // As necessária pelas cascas ou pela nervura, quando há resultados; sem ela, só as malhas gravadas.
        (double, double, double, double)? required = null;
        var set = _results();
        var steel = SteelOf(model, set).Value;
        SlabIsMesh = !IsRibbed(plate);
        if (!ReferenceEquals(_floorSteel, steel) || SlabPlan?.Slabs.Any(s => s.Id == item.Id) != true)
        {
            _floorSteel = steel;
            SlabPlan = SlabFloor.Of(model, item.Id, steel.Bars);
        }

        if (!set.HasResults)
            SlabMessage = _l["concreteModule.error.noResults"];
        else if (steel.Flexure.FirstOrDefault(r => r.Plate == item.Id) is { } row)
        {
            if (row.Ok)
            {
                required = (row.AsBottomX, row.AsBottomY, row.AsTopX, row.AsTopY);
                SlabRequiredText = _l.Format("concreteModule.slab.required", Num(row.AsBottomX * 1e4), Num(row.AsBottomY * 1e4),
                    Num(row.AsTopX * 1e4), Num(row.AsTopY * 1e4)) + (Shores("plank") is { Length: > 0 } text ? "\n" + text : "");
            }
            else
                SlabMessage = row.Error!;
        }
        else if (steel.Ribbed.TryGetValue(item.Id, out var rib))
            SlabRequiredText = string.Join("\n", new[]
            {
                _l.Format("slabPlan.rib.required", Num(rib.AsPerRib * 1e4), Num(rib.AsTopPerRib * 1e4)),
                rib.Cross is var (crossBottom, crossTop) ? _l.Format("slabPlan.rib.cross", Num(crossBottom * 1e4), Num(crossTop * 1e4)) : "",
                ConcreteMemberDesigner.JoistChord(plate) is var (area, phi, count) ? _l.Format(area >= rib.AsPerRib ? "slabPlan.rib.chordEnough" : "slabPlan.rib.chord",
                    plate.System!.Product!, Num(phi * 1000, "0.0"), Num(area * 1e4), Num((rib.AsPerRib - area) * 1e4), count) : "",
                plate.System is { PinnedRibs: true } && rib.AsTopPerRib <= 0 ? _l["slabPlan.rib.pinned"] : "",
                ConcreteMemberDesigner.CrossRibs(plate) is { Count: > 0 } locking ? _l.Format("slabPlan.rib.locking", locking.Count == 1 ? _l["slabPlan.rib.locking.one"]
                    : _l.Format("slabPlan.rib.locking.many", locking.Count, Num(locking.Spacing)), Num(locking.Width * 100, "0"), locking.Bars, Num(locking.Diameter * 1000, "0.#")) : "",
                Shores("rib"),
            }.Where(t => t.Length > 0));
        else if (!SlabIsMesh)
            SlabMessage = _l["slabPlan.rib.failed"];

        var (bx, by, tx, ty) = ConcreteMemberDesigner.SlabLayers(model, item.Id, required);
        (SlabBottomXDiameter, SlabBottomXSpacing) = Fields(bx);
        (SlabBottomYDiameter, SlabBottomYSpacing) = Fields(by);
        (SlabTopXDiameter, SlabTopXSpacing) = Fields(tx);
        (SlabTopYDiameter, SlabTopYSpacing) = Fields(ty);
        var needed = required ?? (0, 0, 0, 0);
        if (!SlabIsMesh)
            (bx, by, tx, ty) = (null, null, null, null); // as malhas digitadas são da maciça
        foreach (var (layer, area, key) in new[] { (bx, needed.Item1, "bottomX"), (by, needed.Item2, "bottomY"), (tx, needed.Item3, "topX"), (ty, needed.Item4, "topY") })
        {
            if (layer is null)
                continue;
            foreach (var c in SlabDetailing.Check(plate.Thickness, area, layer, main: true))
            {
                var (scale, unit) = c.Unit == "m" ? (100.0, "cm") : (1.0, c.Unit);
                SlabChecks.Add(new DetailingRow(_l.Format("concreteModule.slab.layer", _l["concreteModule.slab." + key], c.Title), c.Item,
                    $"{Num(c.Required * scale)} {unit}".Trim(), $"{Num(c.Provided * scale)} {unit}".Trim(), c.Ok));
            }
        }

        // Barras das malhas e conectores de punção dos pilares sem viga.
        List<BarMark> marks = steel.Studs.TryGetValue(item.Id, out var studs) ? [.. studs] : [];
        if (steel.Bars(item.Id) is { } rebars)
            marks.AddRange(rebars.Bars.Select(b => new BarMark(b.Mark, b.Diameter, b.Count, Length(b))));
        if (marks.Count > 0)
        {
            foreach (var s in BarSchedule.Summary(marks))
                SlabSummary.Add(SummaryRow.Of(s, _l.Culture));
            SlabTotalText = _l.Format("concreteModule.total", Num(marks.Sum(m => m.Mass), "0.0"));
        }

        (string, string) Fields(SlabLayer? layer) =>
            layer is null ? ("", "") : (Num(layer.Diameter * 1000, "0.#"), Num(layer.Spacing * 100, "0.#"));
    }

    /// <summary>Grava no arquivo as malhas digitadas (formato 34); a camada com as duas caixas vazias fica automática.</summary>
    [RelayCommand]
    private void ApplySlabBars()
    {
        if (SelectedSlab is not { } item || _run is null)
            return;
        double? Read(string s) => double.TryParse(s.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
                                  && v > 0 && double.IsFinite(v) ? v : null;
        var ok = true;
        SlabBars? Layer(string diameter, string spacing)
        {
            if (string.IsNullOrWhiteSpace(diameter) && string.IsNullOrWhiteSpace(spacing))
                return null;
            if (Read(diameter) is { } d && Read(spacing) is { } s)
                return new SlabBars(d / 1000, s / 100);
            ok = false;
            return null;
        }

        var value = new SlabReinforcement(item.Id)
        {
            BottomX = Layer(SlabBottomXDiameter, SlabBottomXSpacing),
            BottomY = Layer(SlabBottomYDiameter, SlabBottomYSpacing),
            TopX = Layer(SlabTopXDiameter, SlabTopXSpacing),
            TopY = Layer(SlabTopYDiameter, SlabTopYSpacing),
        };
        if (!ok || value.Validate() is [_, ..])
        {
            SlabMessage = _l["concreteModule.slab.error"];
            return;
        }

        _run(ReinforcementEdits.SetSlab(value));
        RecalculateSlab();
        if (SlabMessage.Length == 0)
            SlabMessage = _l["concreteModule.bars.saved"];
    }

    /// <summary>Apaga do arquivo as malhas da laje e volta à escolha do programa.</summary>
    [RelayCommand]
    private void AutoSlabBars()
    {
        if (SelectedSlab is { } item && ReinforcementEdits.OfSlab(_document, item.Id) is not null)
            _run?.Invoke(ReinforcementEdits.SetSlab(new SlabReinforcement(item.Id)));
        RecalculateSlab();
    }
}
