using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;

namespace Reacao.App.Modules.Ligacoes;

public partial class ConnectionsView : UserControl
{
    public ConnectionsView() => InitializeComponent();

    // Paradas da escala contínua do mapa da malha (ColorScale), para a barra embaixo da vista 3D.
    public static Avalonia.Media.Color Scale0 { get; } = ConnectionPieces.FemColor(0);

    public static Avalonia.Media.Color Scale1 { get; } = ConnectionPieces.FemColor(0.25);

    public static Avalonia.Media.Color Scale2 { get; } = ConnectionPieces.FemColor(0.5);

    public static Avalonia.Media.Color Scale3 { get; } = ConnectionPieces.FemColor(0.75);

    public static Avalonia.Media.Color Scale4 { get; } = ConnectionPieces.FemColor(1);

    /// <summary>Cola na tabela de esforços o bloco copiado da planilha.</summary>
    private async void OnPasteForces(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ConnectionsViewModel vm && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard
            && await clipboard.TryGetTextAsync() is { } text)
            vm.PasteForces(text);
    }
}
