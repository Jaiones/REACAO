using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Core.Model;
using Reacao.Editor.Editing;

namespace Reacao.App.Modules.Concreto;

/// <summary>Combinação da lista da envoltória do pilar, com o aproveitamento dela.</summary>
public sealed record InteractionChoice(string Combination, string Label)
{
    public override string ToString() => Label;
}

/// <summary>Armadura da lista ao lado do gráfico; nula = a escolha do programa.</summary>
public sealed record BarOption(BarSet? Bars, string Label)
{
    public override string ToString() => Label;
}

// Gráficos das abas Pilares e Vigas: envoltória do pilar com os esforços e As ao longo da viga, com a troca da armadura ao lado.
public sealed partial class ConcreteModuleViewModel
{
    private static readonly double[] ColumnDiameters = [.. BarChoice.Standard.Where(d => d >= 0.010)];

    [ObservableProperty] private bool _isColumn;
    [ObservableProperty] private BeamSteelChart? _steel;
    [ObservableProperty] private ColumnInteraction? _interaction;
    [ObservableProperty] private InteractionChoice? _selectedInteraction;
    [ObservableProperty] private string _chartText = "";
    [ObservableProperty] private bool _chartOk = true;
    [ObservableProperty] private BarOption? _selectedBottom;
    [ObservableProperty] private BarOption? _selectedTop;

    /// <summary>Combinações últimas do pilar, da mais desfavorável à mais folgada.</summary>
    public ObservableCollection<InteractionChoice> Interactions { get; } = [];

    /// <summary>Armaduras de baixo da viga, ou as do pilar, que cobrem a As necessária.</summary>
    public ObservableCollection<BarOption> BottomOptions { get; } = [];

    public ObservableCollection<BarOption> TopOptions { get; } = [];

    // Verdadeiro enquanto a tela é preenchida: a lista recebe a armadura atual sem gravar nada.
    private bool _filling;

    partial void OnSelectedBottomChanged(BarOption? value) => Swap(value, (r, bars) => IsColumn ? r with { Longitudinal = bars } : r with { Bottom = bars });

    partial void OnSelectedTopChanged(BarOption? value) => Swap(value, (r, bars) => r with { Top = bars });

    // Troca só a posição escolhida; as outras ficam como estavam (gravadas ou automáticas), menos o estribo gravado que só reprova com as barras novas.
    private void Swap(BarOption? option, Func<MemberReinforcement, BarSet?, MemberReinforcement> change)
    {
        if (_filling || option is null || SelectedMember is not { } item || _run is null)
            return;
        _run(ReinforcementEdits.Set(FollowBars(change(ReinforcementEdits.Of(_document, item.Id) ?? new MemberReinforcement(item.Id), option.Bars), item.IsColumn)));
        Recalculate(useEdited: true);
    }

    private void ClearCharts()
    {
        _filling = true;
        IsColumn = SelectedMember is { IsColumn: true };
        (Steel, Interaction, SelectedInteraction, SelectedBottom, SelectedTop, ChartText, ChartOk) = (null, null, null, null, null, "", true);
        Interactions.Clear();
        BottomOptions.Clear();
        TopOptions.Clear();
        _filling = false;
    }

    private void ShowInteraction(StructuralModel model, int id, ConcreteColumnDetail detail, bool edited)
    {
        Interaction = ConcreteMemberDesigner.InteractionOf(model, id, detail);
        if (Interaction is { Points: [var worst, ..] } found)
        {
            foreach (var p in found.Points.DistinctBy(p => p.Combination))
                Interactions.Add(new(p.Combination, _l.Format("concreteCharts.combination", p.Combination, Percent(p.Utilization))));
            SelectedInteraction = Interactions[0];
            ChartOk = worst.Utilization <= 1;
            var outside = found.Points.Where(p => p.Utilization > 1).Select(p => p.Combination).Distinct().Count();
            ChartText = ChartOk ? _l.Format("concreteCharts.column.inside", Interactions.Count, Percent(worst.Utilization), worst.Combination)
                : _l.Format("concreteCharts.column.outside", outside, Interactions.Count, Percent(worst.Utilization), worst.Combination);
        }

        var criteria = ConcreteCriteria.For(model, model.GetMember(id));
        var sets = double.IsFinite(detail.RequiredArea) ? ColumnDiameters.SelectMany(phi => Enumerable.Range(2, 19).Select(k => new AdoptedBars(2 * k, phi))
            .Where(b => b.Area >= detail.RequiredArea - 1e-12 && Fits(b)).Take(2)).OrderBy(b => b.Area) : Enumerable.Empty<AdoptedBars>();
        Fill(BottomOptions, sets.Select(b => (b, 1)), detail.Bars, edited, o => SelectedBottom = o);

        bool Fits(AdoptedBars b) => detail.Circle
            ? b.Count >= 6 && ColumnDetailing.CheckCircular(detail.Width, detail.Cover, detail.RequiredArea, b, detail.Stirrups, criteria.Aggregate).All(c => c.Ok)
            : ColumnDetailing.Check(detail.Width, detail.Height, detail.Cover, detail.RequiredArea, b,
                ColumnDetailing.AutoStirrups(detail.Width, detail.Height, b.Diameter, criteria.StirrupDiameter, b.Count, criteria.StirrupSpacing, criteria.ColumnLongFaces), criteria.Aggregate, criteria.ColumnLongFaces).All(c => c.Ok);
    }

    private void ShowSteel(StructuralModel model, int id, ConcreteBeamDetail detail, Reacao.Codes.Design.IDesignForces forces, MemberReinforcement? saved)
    {
        Steel = ConcreteMemberDesigner.SteelAlong(model, id, forces);
        if (Steel is { } steel)
        {
            var worst = steel.Points.SelectMany(p => new[] { (p.X, Top: true, Need: p.NeedTop, Have: p.HaveTop), (p.X, Top: false, Need: p.NeedBottom, Have: p.HaveBottom) })
                .MaxBy(p => p.Need - p.Have);
            ChartOk = worst.Need <= worst.Have + 1e-7;
            ChartText = ChartOk ? _l["concreteCharts.beam.covered"]
                : _l.Format("concreteCharts.beam.short", _l[worst.Top ? "concreteCharts.top" : "concreteCharts.bottom"], worst.X.ToString("0.00", _l.Culture),
                    (worst.Need * 1e4).ToString("0.00", _l.Culture), (worst.Have * 1e4).ToString("0.00", _l.Culture));
        }

        var criteria = ConcreteCriteria.For(model, model.GetMember(id));
        IEnumerable<(AdoptedBars, int)> Sets(string check, double vibrator = 0)
        {
            var need = (detail.Result.Checks.FirstOrDefault(c => c.Id == check)?.Required ?? 0) * 1e-4;
            return BarChoice.Standard.SelectMany(phi => new[] { 0, 1 }.Select(more => (More: more, Phi: phi))).Select(x =>
            {
                try
                {
                    // Uma barra a mais da mesma bitola: a área pedida sobe até ela.
                    var least = BarChoice.ForArea(need, detail.Width, detail.Cover, detail.Stirrups.Diameter, criteria.Aggregate, [x.Phi], vibrator: vibrator);
                    return x.More == 0 ? least : BarChoice.ForArea(least.Area * (1 + 0.5 / least.Count), detail.Width, detail.Cover, detail.Stirrups.Diameter, criteria.Aggregate, [x.Phi], vibrator: vibrator);
                }
                catch (ArgumentException)
                {
                    return null;
                }
            }).OfType<ChosenBars>().Where(c => c.Layers <= 3).OrderBy(c => c.Area).Select(c => (new AdoptedBars(c.Count, c.Diameter), c.Layers));
        }

        Fill(BottomOptions, Sets("AS_INFERIOR"), detail.Bottom, saved?.Bottom is not null, o => SelectedBottom = o);
        Fill(TopOptions, Sets("AS_SUPERIOR", detail.VibratorGap), detail.Top ?? new AdoptedBars(2, 0.008), saved?.Top is not null, o => SelectedTop = o);
    }

    // Lista: a automática primeiro, depois as que cobrem a As da menor área à maior; a gravada que não cobre entra também.
    private void Fill(ObservableCollection<BarOption> list, IEnumerable<(AdoptedBars Bars, int Layers)> sets, AdoptedBars current, bool edited, Action<BarOption> select)
    {
        string Text(AdoptedBars b, int layers) => _l.Format(layers > 1 ? "concreteCharts.option.layers" : "concreteCharts.option", b.Count,
            (b.Diameter * 1000).ToString("0.#", _l.Culture), (b.Area * 1e4).ToString("0.00", _l.Culture), layers);
        var all = sets.ToList();
        list.Add(new(null, edited ? _l["concreteCharts.option.auto"] : _l.Format("concreteCharts.option.autoCurrent", Text(current, 1))));
        if (edited && !all.Any(s => s.Bars == current))
            all.Insert(0, (current, 1));
        foreach (var (bars, layers) in all)
            list.Add(new(new BarSet(bars.Count, bars.Diameter), Text(bars, layers)));
        _filling = true;
        select(edited ? list.First(o => o.Bars is { } b && b.Count == current.Count && b.Diameter == current.Diameter) : list[0]);
        _filling = false;
    }

    private string Percent(double utilization) => double.IsFinite(utilization) ? (utilization * 100).ToString("0.#", _l.Culture) + " %" : "∞";
}
