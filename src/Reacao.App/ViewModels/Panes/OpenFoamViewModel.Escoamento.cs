using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Reacao.App.Views.Controls;
using Reacao.OpenFoam;

namespace Reacao.App.ViewModels.Panes;

/// <summary>
/// Vista do escoamento do túnel virtual: escolhe uma direção rodada nesta sessão e mostra o plano horizontal (planta) ou
/// o vertical (corte) lidos por <see cref="OpenFoamFlowField.Read"/>, com o Cp nas faces da edificação.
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
        : _l.Format("openfoam.flow.legend", WindFlowView.MaxSpeed(IsSection ? f.Vertical : f.Horizontal).ToString("0.0", _l.Culture));

    /// <summary>Chamado a cada direção rodada; a primeira já aparece.</summary>
    private void AddFlowDirection(OpenFoamWindCases.Direction run)
    {
        FlowView ??= FlowViews[0];
        FlowDirections.Add(new Choice<int>(Angle(run.Case.Direction), _runs.Count - 1));
        FlowDirection ??= FlowDirections[0];
    }

    private void ClearFlow()
    {
        FlowDirections.Clear();
        FlowDirection = null;
        Flow = null;
        FlowError = "";
    }

    partial void OnFlowDirectionChanged(Choice<int>? value)
    {
        FlowError = "";
        Flow = null;
        if (value is null || value.Value >= _runs.Count)
            return;
        var run = _runs[value.Value];
        try
        {
            Flow = OpenFoamFlowField.Read(run.Case, run.CaseDirectory);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or KeyNotFoundException or InvalidOperationException)
        {
            FlowError = e is DirectoryNotFoundException ? _l["openfoam.flow.missing"] : e.Message;
        }
    }
}
