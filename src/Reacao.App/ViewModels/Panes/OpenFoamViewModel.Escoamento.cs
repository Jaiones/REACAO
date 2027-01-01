using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Reacao.App.Views.Controls;
using Reacao.OpenFoam;

namespace Reacao.App.ViewModels.Panes;

/// <summary>
/// Vista do escoamento do túnel virtual: escolhe uma direção guardada no documento (formato 22) e mostra o plano
/// horizontal (planta) ou o vertical (corte), com o Cp nas faces da edificação.
/// </summary>
public sealed partial class OpenFoamViewModel
{
    public ObservableCollection<Choice<int>> FlowDirections { get; } = [];

    public IReadOnlyList<Choice<bool>> FlowViews => _flowViews ??= [new(_l["openfoam.flow.plan"], false), new(_l["openfoam.flow.section"], true)];

    private IReadOnlyList<Choice<bool>>? _flowViews;

    [ObservableProperty]
    private Choice<int>? _flowDirection;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSection), nameof(FlowLegend))]
    private Choice<bool>? _flowView;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFlow), nameof(FlowLegend))]
    private FlowField? _flow;

    [ObservableProperty]
    private string _flowError = "";

    public bool IsSection => FlowView?.Value == true;

    public bool HasFlow => Flow is not null;

    /// <summary>Escala das setas e do Cp do plano mostrado.</summary>
    public string FlowLegend => Flow is not { } f ? ""
        : _l.Format("openfoam.flow.legend", WindFlowView.MaxSpeed(IsSection ? f.Vertical : f.Horizontal).ToString("0.0", _l.Culture))
          + (f.Building.Cp.Count == 0 ? "" : " · " + _l.Format("openfoam.flow.cpLegend",
              f.Building.Cp.Max().ToString("+0.00;-0.00;0.00", _l.Culture), f.Building.Cp.Min().ToString("+0.00;-0.00;0.00", _l.Culture)));

    /// <summary>Uma escolha por direção guardada, mantendo a que estava aberta; a primeira já aparece.</summary>
    private void ShowFlowDirections()
    {
        var keep = FlowDirection?.Label;
        FlowDirections.Clear();
        FlowDirection = null;
        Flow = null;
        FlowError = "";
        for (var i = 0; i < _document.WindTunnel.Count; i++)
            FlowDirections.Add(new Choice<int>(Angle(_document.WindTunnel[i].Direction), i));
        if (FlowDirections.Count == 0)
            return;
        FlowView ??= FlowViews[0];
        FlowDirection = FlowDirections.FirstOrDefault(d => d.Label == keep) ?? FlowDirections[0];
    }

    partial void OnFlowDirectionChanged(Choice<int>? value)
    {
        FlowError = "";
        Flow = null;
        if (value is null || value.Value >= _document.WindTunnel.Count)
            return;
        var t = _document.WindTunnel[value.Value];
        if (t is { Horizontal: { } h, Vertical: { } v, Building: { } b })
            Flow = new FlowField(t.Direction, new FlowPlane(OpenFoamFlowField.HorizontalPlane, h.Points, h.Velocities),
                new FlowPlane(OpenFoamFlowField.VerticalPlane, v.Points, v.Velocities), new SurfacePressure(b.Points, b.Cp));
        else
            FlowError = _l["openfoam.flow.missing"];
    }
}
