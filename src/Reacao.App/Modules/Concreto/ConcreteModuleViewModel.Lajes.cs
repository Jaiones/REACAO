using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Detailing;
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

    partial void OnSelectedSlabChanged(ConcreteSlabItem? value) => RecalculateSlab();

    private void RefreshSlabs(ModelDocument document)
    {
        var keep = SelectedSlab?.Id;
        Slabs.Clear();
        foreach (var p in document.Plates.Values.Where(p => p.Kind == PlateKind.Slab && ConcreteMemberDesigner.IsConcrete(p.Material)).OrderBy(p => p.Id))
            Slabs.Add(new ConcreteSlabItem(p.Id, _l.Format("concreteModule.slab.item", p.Id, (p.Thickness * 100).ToString("0.#", _l.Culture))));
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
            SlabMessage = Slabs.Count == 0 ? _l["concreteModule.slab.none"] : "";
            return;
        }

        var model = Model();
        var plate = model.Plates.First(p => p.Id == item.Id);
        string Num(double v, string f = "0.##") => double.IsFinite(v) ? v.ToString(f, _l.Culture) : "—";

        // As necessária pelas cascas, quando há resultados; sem ela, só as malhas gravadas.
        (double, double, double, double)? required = null;
        var set = _results();
        var flexure = set.HasResults ? Reacao.Editor.Results.SlabChecks.Flexure(model, set) : [];
        if (!set.HasResults)
            SlabMessage = _l["concreteModule.error.noResults"];
        else if (flexure.FirstOrDefault(r => r.Plate == item.Id) is { } row)
        {
            if (row.Ok)
            {
                required = (row.AsBottomX, row.AsBottomY, row.AsTopX, row.AsTopY);
                SlabRequiredText = _l.Format("concreteModule.slab.required", Num(row.AsBottomX * 1e4), Num(row.AsBottomY * 1e4),
                    Num(row.AsTopX * 1e4), Num(row.AsTopY * 1e4));
            }
            else
                SlabMessage = row.Error!;
        }

        var (bx, by, tx, ty) = ConcreteMemberDesigner.SlabLayers(model, item.Id, required);
        (SlabBottomXDiameter, SlabBottomXSpacing) = Fields(bx);
        (SlabBottomYDiameter, SlabBottomYSpacing) = Fields(by);
        (SlabTopXDiameter, SlabTopXSpacing) = Fields(tx);
        (SlabTopYDiameter, SlabTopYSpacing) = Fields(ty);
        var needed = required ?? (0, 0, 0, 0);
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
        List<BarMark> marks = set.HasResults && Reacao.Editor.Results.SlabChecks.Studs(Reacao.Editor.Results.SlabChecks.PunchingChecks(model, set))
            .TryGetValue(item.Id, out var studs) ? [.. studs] : [];
        if (ConcreteMemberDesigner.SlabRebars(model, item.Id, required,
                set.HasResults ? Reacao.Editor.Results.SlabChecks.Moments(model, set) : null,
                flexure.Where(r => r.Ok).ToDictionary(r => r.Plate, r => (r.AsBottomX, r.AsBottomY, r.AsTopX, r.AsTopY))) is { } rebars)
            marks.AddRange(rebars.Bars.Select(b => new BarMark(b.Mark, b.Diameter, b.Count,
                b.Points.Zip(b.Points.Skip(1), (p, q) => (q - p).Length).Sum())));
        if (marks.Count > 0)
        {
            foreach (var s in BarSchedule.Summary(marks))
                SlabSummary.Add(new SummaryRow($"φ {Num(s.Diameter * 1000, "0.#")}", Num(s.Length, "0.0"), Num(s.Mass, "0.0")));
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
