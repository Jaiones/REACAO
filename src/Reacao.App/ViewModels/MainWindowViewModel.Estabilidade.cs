using Reacao.App.ViewModels.Panes;

namespace Reacao.App.ViewModels;

// Estabilidade global (4.4d): γz, α e B2 na tela e a imperfeição geométrica inicial no cálculo.
public sealed partial class MainWindowViewModel
{
    /// <summary>Documento da estabilidade global, criado ao abrir.</summary>
    public GlobalStabilityViewModel? GlobalStability { get; private set; }

    /// <summary>
    /// Imperfeição geométrica do cálculo pelo motor do Reação (opção de <see cref="GlobalStabilityViewModel.Imperfections"/>),
    /// gravada no projeto (formato 16) com desfazer.
    /// </summary>
    public int Imperfection
    {
        get => Reacao.Editor.Editing.CriteriaEdits.HasSwayEnvelope(Session.Document) ? GlobalStabilityViewModel.AllDirections
            : GlobalStabilityViewModel.OptionOf(Session.Document.Analysis.Imperfection);
        set
        {
            if (value != Imperfection)
                Session.History.Execute(Reacao.Editor.Editing.CriteriaEdits.SetSway(GlobalStabilityViewModel.SwayOf(value),
                    value == GlobalStabilityViewModel.AllDirections ? Reacao.Core.Preprocessing.GeometricImperfection.SteelSwayRatio : null));
        }
    }

    public void OpenGlobalStability() => Track(OpenGlobalStabilityAsync());

    public async Task OpenGlobalStabilityAsync()
    {
        if (!HasResults)
            return;
        if (GlobalStability?.Owner is not Dock.Model.Core.IDock { VisibleDockables: { } open } || !open.Contains(GlobalStability))
            GlobalStability = new GlobalStabilityViewModel(_l, Imperfection) { ImperfectionChanged = i => Imperfection = i };
        Dock.AddDocument(GlobalStability);
        var set = ResultsView.Set;
        ShowsResultsOf(GlobalStability, set);
        await GlobalStability.ShowAsync(set);
    }
}
