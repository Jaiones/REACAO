using Reacao.App.ViewModels.Panes;

namespace Reacao.App.ViewModels;

// Tela do vento dinâmico (NBR 6123:2023, 9.4), em arquivo próprio.
public sealed partial class MainWindowViewModel
{
    public DynamicWindViewModel? DynamicWind { get; private set; }

    public void OpenDynamicWind()
    {
        if (DynamicWind?.Owner is not Dock.Model.Core.IDock { VisibleDockables: { } open } || !open.Contains(DynamicWind))
            DynamicWind = new DynamicWindViewModel(_l, () => Session.Document, edit => Session.History.Execute(edit));
        DynamicWind.Refresh();
        Dock.AddDocument(DynamicWind);
    }
}
