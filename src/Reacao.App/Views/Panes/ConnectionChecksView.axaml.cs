using Avalonia.Controls;
using Reacao.App.ViewModels.Panes;

namespace Reacao.App.Views.Panes;

/// <summary>Verificação das ligações nos resultados. A lógica fica em ConnectionChecksViewModel.</summary>
public partial class ConnectionChecksView : UserControl
{
    public ConnectionChecksView()
    {
        InitializeComponent();
        ConnectionGrid.DoubleTapped += (_, _) =>
        {
            if (ConnectionGrid.SelectedItem is ConnectionCheckLine line && DataContext is ConnectionChecksViewModel { OpenConnection: { } open })
                open(line.Node);
        };
    }
}
