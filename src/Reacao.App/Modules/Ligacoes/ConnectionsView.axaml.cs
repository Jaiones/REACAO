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

    public static Avalonia.Media.IBrush Band0 { get; } = new Avalonia.Media.SolidColorBrush(ConnectionPieces.Bands[0]);

    public static Avalonia.Media.IBrush Band1 { get; } = new Avalonia.Media.SolidColorBrush(ConnectionPieces.Bands[1]);

    public static Avalonia.Media.IBrush Band2 { get; } = new Avalonia.Media.SolidColorBrush(ConnectionPieces.Bands[2]);

    public static Avalonia.Media.IBrush Band3 { get; } = new Avalonia.Media.SolidColorBrush(ConnectionPieces.Bands[3]);

    public static Avalonia.Media.IBrush Band4 { get; } = new Avalonia.Media.SolidColorBrush(ConnectionPieces.Bands[4]);

    public static Avalonia.Media.IBrush Band5 { get; } = new Avalonia.Media.SolidColorBrush(ConnectionPieces.Bands[5]);

    public static Avalonia.Media.IBrush SelectedBrush { get; } = new Avalonia.Media.SolidColorBrush(ConnectionPieces.SelectedColor);

    /// <summary>Cola na tabela de esforços o bloco copiado da planilha.</summary>
    private async void OnPasteForces(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ConnectionsViewModel vm && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard
            && await clipboard.TryGetTextAsync() is { } text)
            vm.PasteForces(text);
    }
}
