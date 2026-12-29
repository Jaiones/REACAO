using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;
using Reacao.Codes.Nbr;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.App.ViewModels.Panes;

/// <summary>
/// Choque de veículo em pilar (NBR 6120:2019, 6.6.1): a situação, a direção do fluxo e os pilares selecionados viram quatro casos
/// excepcionais por pilar (<see cref="VehicleImpact.Cases"/>), num passo do desfazer.
/// </summary>
public sealed partial class VehicleImpactViewModel : Document
{
    private readonly Localizer _l;
    private readonly Func<ModelDocument> _document;
    private readonly Func<IReadOnlyCollection<int>> _selected;
    private readonly Action<EditCommand> _run;

    public VehicleImpactViewModel(Localizer l, Func<ModelDocument> document, Func<IReadOnlyCollection<int>> selected, Action<EditCommand> run)
    {
        (_l, _document, _selected, _run) = (l, document, selected, run);
        Id = "VehicleImpact";
        CanClose = true;
        CanFloat = true;
        Title = l["impact.title"];
        l.OnLanguageChange(this, () => Title = _l["impact.title"]);
        Kinds = VehicleImpact.Kinds.Select(k => new Choice<string>(l["impact.kind." + k], k)).ToList();
        _kind = Kinds[0];
        Flows = [new(l["impact.flow.x"], false), new(l["impact.flow.y"], true)];
        _flow = Flows[0];
    }

    public IReadOnlyList<Choice<string>> Kinds { get; }

    /// <summary>Direção do fluxo: verdadeiro em Y.</summary>
    public IReadOnlyList<Choice<bool>> Flows { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStreet), nameof(Forces))]
    private Choice<string> _kind;

    [ObservableProperty]
    private Choice<bool> _flow;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Forces))]
    private bool _nearRamp;

    /// <summary>Distância à via, m (Tabela 14).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Forces))]
    private string _distance = "0";

    /// <summary>Cota do piso dos veículos, m; vazia = o pé de cada pilar.</summary>
    [ObservableProperty]
    private string _floor = "";

    [ObservableProperty]
    private string _message = "";

    public bool IsStreet => Kind is not null && VehicleImpact.IsStreet(Kind.Value);

    /// <summary>Forças e altura da situação escolhida.</summary>
    public string Forces => Impact() is { } i ? _l.Format("impact.forces", N(i.Along), N(i.Across), N(i.Height)) : _l["impact.distance.invalid"];

    [RelayCommand]
    private void Apply()
    {
        double? floor = null;
        if (!string.IsNullOrWhiteSpace(Floor))
        {
            if (!Number(Floor, out var z))
            {
                Message = _l["impact.floor.invalid"];
                return;
            }

            floor = z;
        }

        var ids = _selected().ToHashSet();
        var columns = ModelBridge.ToModel(_document()).Members.Where(m => ids.Contains(m.Id)).ToList();
        if (columns.Count == 0 || Impact() is not { } impact)
        {
            Message = _l[columns.Count == 0 ? "impact.none" : "impact.distance.invalid"];
            return;
        }

        try
        {
            var cases = impact.Cases(columns, Flow.Value, floor);
            _run(SeismicEdits.PutForceCases(cases, "edit.vehicleImpact"));
            Message = _l.Format("impact.done", cases.Count, columns.Count);
        }
        catch (ArgumentException e)
        {
            Message = e.Message;
        }
    }

    private VehicleImpact? Impact() =>
        !IsStreet ? VehicleImpact.Of(Kind.Value, NearRamp) : Number(Distance, out var d) && d >= 0 ? VehicleImpact.Of(Kind.Value, distance: d) : null;

    private string N(double v) => v.ToString("0.##", _l.Culture);

    private static bool Number(string text, out double value) =>
        double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
}
