using Reacao.App.ViewModels.Panes;

namespace Reacao.App.ViewModels;

// Estabilidade global (4.4d): γz, α e B2 na tela e a imperfeição geométrica inicial no cálculo.
public sealed partial class MainWindowViewModel
{
    /// <summary>Documento da estabilidade global, criado ao abrir.</summary>
    public GlobalStabilityViewModel? GlobalStability { get; private set; }

    /// <summary>
    /// Imperfeição geométrica do próximo cálculo pelo motor do Reação (opção de <see cref="GlobalStabilityViewModel.Imperfections"/>).
    /// Fica na sessão: o formato do arquivo ainda não tem o campo.
    /// </summary>
    public int Imperfection { get; set; }

    private (double X, double Y)? Sway => GlobalStabilityViewModel.SwayOf(Imperfection);

    public void OpenGlobalStability()
    {
        if (!HasResults)
            return;
        if (GlobalStability?.Owner is not Dock.Model.Core.IDock { VisibleDockables: { } open } || !open.Contains(GlobalStability))
            GlobalStability = new GlobalStabilityViewModel(_l, Imperfection) { ImperfectionChanged = i => Imperfection = i };
        GlobalStability.Show(ResultsView.Set);
        Dock.AddDocument(GlobalStability);
    }
}
