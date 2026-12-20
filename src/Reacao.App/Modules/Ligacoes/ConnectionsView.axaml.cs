using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;

namespace Reacao.App.Modules.Ligacoes;

public partial class ConnectionsView : UserControl
{
    public ConnectionsView() => InitializeComponent();

    /// <summary>Cola na tabela de esforços o bloco copiado da planilha.</summary>
    private async void OnPasteForces(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ConnectionsViewModel vm && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard
            && await clipboard.TryGetTextAsync() is { } text)
            vm.PasteForces(text);
    }
}
