using CommunityToolkit.Mvvm.ComponentModel;
using Reacao.Editor.Results;
using Reacao.OpenFoam;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Cp do túnel virtual pintado sobre os panos na vista 3D do modelo, e as linhas de corrente nos cortes.</summary>
public sealed partial class OpenFoamViewModel
{
    /// <summary>Pinta o Cp da direção escolhida sobre os panos de carga, nas vistas do modelo.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CpMap))]
    private bool _showCpOnModel;

    /// <summary>Linhas de corrente no corte, além das setas.</summary>
    [ObservableProperty]
    private bool _showStreamlines = true;

    /// <summary>Mapa de Cp para as vistas; nulo com a opção desligada ou sem escoamento lido.</summary>
    public ShellMap? CpMap => ShowCpOnModel && Flow is { } f ? WindCpMap.Build(_document.LoadPanels.Values, f.Building.Points, f.Building.Cp) : null;

    partial void OnFlowChanged(FlowField? value) => OnPropertyChanged(nameof(CpMap));
}
