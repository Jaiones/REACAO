using Avalonia;
using Avalonia.Controls;

namespace Reacao.App.Views;

/// <summary>
/// Janela que nasce maior que a área útil da tela (1366 × 768 com escala de 125 % ou 150 % dá 1093 × 614 ou 911 × 512
/// pontos) ficava com a barra de status e os botões fora da tela. Ao abrir, encolhe para caber, ou maximiza.
/// </summary>
public static class WindowFit
{
    /// <summary>Encolhe <paramref name="window"/> para a área útil da tela dela; com <paramref name="maximize"/>, maximiza quando não cabe.</summary>
    public static void ToScreen(Window window, bool maximize = false) =>
        window.Opened += (_, _) => Fit(window, maximize);

    internal static void Fit(Window window, bool maximize)
    {
        if (window.Screens?.ScreenFromWindow(window) is not { } screen)
            return;
        var area = screen.WorkingArea.ToRect(screen.Scaling); // em pontos (pixels / escala)
        var fits = window.Width <= area.Width && window.Height <= area.Height;
        if (fits)
            return;
        if (maximize)
        {
            window.WindowState = WindowState.Maximized;
            return;
        }

        window.Width = Math.Max(Math.Min(window.Width, area.Width), window.MinWidth);
        window.Height = Math.Max(Math.Min(window.Height, area.Height - 32), window.MinHeight); // 32: barra de título
        window.Position = new PixelPoint(screen.WorkingArea.X, screen.WorkingArea.Y);
    }
}
