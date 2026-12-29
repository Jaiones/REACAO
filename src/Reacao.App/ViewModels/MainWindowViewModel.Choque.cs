using Reacao.App.ViewModels.Panes;

namespace Reacao.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    public VehicleImpactViewModel? VehicleImpact { get; private set; }

    /// <summary>Abre a tela do choque de veículo nos pilares selecionados (NBR 6120:2019, 6.6.1).</summary>
    public void OpenVehicleImpact()
    {
        if (VehicleImpact?.Owner is not Dock.Model.Core.IDock { VisibleDockables: { } open } || !open.Contains(VehicleImpact))
            VehicleImpact = new VehicleImpactViewModel(_l, () => Session.Document, () => [.. Interaction.Selection.Members], edit => Session.History.Execute(edit));
        Dock.AddDocument(VehicleImpact);
    }
}
