using Avalonia.Controls;
using Avalonia.Interactivity;
using Reacao.App.ViewModels.Panes;

namespace Reacao.App.Views.Panes;

/// <summary>Gerenciador de camadas. A lógica fica em LayersViewModel.</summary>
public partial class LayersView : UserControl
{
    public LayersView() => InitializeComponent();

    private void OnNameLostFocus(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: LayerRow row })
            row.CommitNameCommand.Execute(null);
    }
}
