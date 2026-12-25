using Reacao.App.ViewModels.Panes;

namespace Reacao.App.ViewModels;

// Troca pelo mais leve por grupo de barras (aba Resultados), em arquivo próprio.
public sealed partial class MainWindowViewModel
{
    public void OptimizeGroups() => Track(OptimizeGroupsAsync());

    /// <summary>
    /// Abre a proposta (o cálculo e a verificação rodam fora da tela até os perfis pararem de mudar); aplicada, a troca é um
    /// passo de desfazer e o modelo é calculado e verificado de novo, porque aceitar só parte dos grupos muda a rigidez.
    /// </summary>
    public async Task OptimizeGroupsAsync()
    {
        if (!HasResults)
            return;
        var optimize = new GroupOptimizeViewModel(_l, Session.Document) { Linear = ResultsAreCurrent && ReferenceEquals(_linearOf, Session.Document) ? LastResults : null };
        var run = optimize.RunAsync();
        var apply = await Dialogs.ConfirmGroupOptimizationAsync(optimize);
        optimize.Cancel();
        await run;
        if (!apply || optimize.Accept() is not { } edit)
            return;
        Session.History.Execute(edit);
        await RunAnalysisAsync();
        if (!HasResults)
            return;
        await OpenMemberChecksAsync();
        Message = _l.Format("optgroups.applied", optimize.Rows.Count(r => r.Include && r.CanInclude));
    }
}
