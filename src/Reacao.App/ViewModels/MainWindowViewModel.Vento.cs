using Reacao.App.ViewModels.Panes;

namespace Reacao.App.ViewModels;

// Assistente de vento (5.1d). Arquivo próprio para a frente de vento não mexer nos outros trechos.
public sealed partial class MainWindowViewModel
{
    public WindViewModel? Wind { get; private set; }

    /// <summary>Abre o assistente de vento da NBR 6123 (dados do projeto e geração dos casos sobre os panos).</summary>
    public void OpenWind()
    {
        if (Wind?.Owner is not Dock.Model.Core.IDock { VisibleDockables: { } open } || !open.Contains(Wind))
            Wind = new WindViewModel(_l, edit => Session.History.Execute(edit));
        Wind.Refresh(Session.Document);
        Dock.AddDocument(Wind);
    }
}
