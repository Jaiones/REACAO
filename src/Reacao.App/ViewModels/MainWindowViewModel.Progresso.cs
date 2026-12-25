using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Reacao.App.ViewModels;

// Cartão de progresso do cálculo (pedido do João, 20/12): no meio da tela, com a etapa, a barra de % e o Cancelar, em vez
// de só o texto no canto da barra de status.
public sealed partial class MainWindowViewModel
{
    /// <summary>Porcentagem do cálculo (0 a 100); nula enquanto a etapa não tem contagem (montagem, OpenSees, modal).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProgressIndeterminate), nameof(ProgressText), nameof(ProgressValue))]
    private double? _progressPercent;

    public double ProgressValue => ProgressPercent ?? 0;

    public bool ProgressIndeterminate => ProgressPercent is null;

    public string ProgressText => ProgressPercent is { } p ? $"{p:0} %" : "";

    /// <summary>Para o cálculo em andamento; o que já foi calculado é descartado.</summary>
    [RelayCommand]
    private void CancelRun() => CancelAnalysis();

    /// <summary>Começo de um cálculo: etapa sem contagem até o primeiro aviso de andamento.</summary>
    private void StartProgress(string stage)
    {
        ProgressPercent = null;
        ProgressTitle = _l["progress.title"];
        StatusBar.Analysis = stage;
    }
}
