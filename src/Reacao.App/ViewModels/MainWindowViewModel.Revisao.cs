using Reacao.App.ViewModels.Panes;

namespace Reacao.App.ViewModels;

// Revisão do modelo na tela (a mesma do reacao_revisar_modelo do assistente).
public sealed partial class MainWindowViewModel
{
    /// <summary>Documento da revisão, criado ao abrir.</summary>
    public ModelReviewViewModel? ModelReview { get; private set; }

    public void OpenModelReview() => Track(OpenModelReviewAsync());

    public async Task OpenModelReviewAsync()
    {
        if (ModelReview?.Owner is not Dock.Model.Core.IDock { VisibleDockables: { } open } || !open.Contains(ModelReview))
            ModelReview = new ModelReviewViewModel(_l, () => Session.Document, () => LinearResults);
        Dock.AddDocument(ModelReview);
        await ModelReview.RunAsync();
    }
}
