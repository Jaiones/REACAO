using Avalonia.Controls;
using Reacao.App.Localization;

namespace Reacao.App.Modules.Fundacoes;

/// <summary>Janela própria do módulo de Fundações (ADR 0131): uma só; abrir de novo traz a aberta para a frente.</summary>
public static class FoundationsWindow
{
    private static Window? _open;

    public static Window Show(Window owner, FoundationsViewModel vm)
    {
        if (_open is { } w)
        {
            w.Activate();
            return w;
        }

        var window = new Window
        {
            Title = Localizer.Instance["foundations.title"],
            Width = 1440,
            Height = 860,
            MinWidth = 760,
            MinHeight = 440,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new FoundationsView { DataContext = vm },
        };
        window.Closed += (_, _) =>
        {
            _open = null;
            vm.IsOpen = false;
        };
        _open = window;
        Reacao.App.Views.WindowFit.ToScreen(window);
        window.Show(owner);
        return window;
    }
}
