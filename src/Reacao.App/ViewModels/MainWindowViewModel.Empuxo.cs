using Reacao.App.ViewModels.Panes;

namespace Reacao.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    public WallPressureViewModel? WallPressure { get; private set; }

    /// <summary>Abre a tela do empuxo de terra ou de água nas paredes selecionadas.</summary>
    public void OpenWallPressure()
    {
        if (WallPressure?.Owner is not Dock.Model.Core.IDock { VisibleDockables: { } open } || !open.Contains(WallPressure))
            WallPressure = new WallPressureViewModel(_l, () => Session.Document, () => [.. Interaction.Selection.Plates], edit => Session.History.Execute(edit));
        Dock.AddDocument(WallPressure);
    }
}
