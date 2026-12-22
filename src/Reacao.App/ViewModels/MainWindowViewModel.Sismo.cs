using Reacao.App.ViewModels.Panes;

namespace Reacao.App.ViewModels;

// Tela de sismo (7.2d). Arquivo próprio para a frente não mexer nos outros trechos.
public sealed partial class MainWindowViewModel
{
    public SeismicViewModel? Seismic { get; private set; }

    /// <summary>Abre a tela dos casos sísmicos por espectro de resposta (NBR 15421 ou pontos do usuário).</summary>
    public void OpenSeismic()
    {
        if (Seismic?.Owner is not Dock.Model.Core.IDock { VisibleDockables: { } open } || !open.Contains(Seismic))
            Seismic = new SeismicViewModel(_l, edit => Session.History.Execute(edit)) { Results = () => CurrentResults() };
        Seismic.Refresh(Session.Document);
        Dock.AddDocument(Seismic);
    }
}
