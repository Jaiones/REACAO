using Reacao.App.ViewModels.Panes;

namespace Reacao.App.ViewModels;

// Conferência das seções da proposta pela arquitetura (painel Máscaras), em arquivo próprio.
public sealed partial class MainWindowViewModel
{
    public void ReviewSections() => Track(ReviewSectionsAsync());

    /// <summary>
    /// Calcula (se ainda não), abre a conferência (cálculo, verificação e troca das seções de concreto que reprovam, fora da
    /// tela); aplicada, a troca é um passo de desfazer e o modelo é calculado e verificado de novo.
    /// </summary>
    public async Task ReviewSectionsAsync()
    {
        if (!HasResults)
            await RunAnalysisAsync();
        if (!HasResults)
            return;
        var review = new SectionReviewViewModel(_l, Session.Document) { Linear = LinearResults };
        var run = review.RunAsync();
        var apply = await Dialogs.ConfirmSectionReviewAsync(review);
        review.Cancel();
        await run;
        if (!apply || review.Accept() is not { } edit)
            return;
        Session.History.Execute(edit);
        await RunAnalysisAsync();
        if (!HasResults)
            return;
        await OpenMemberChecksAsync();
        Message = _l.Format("secreview.applied", review.Rows.Count(r => r.Include && r.CanInclude));
    }
}
