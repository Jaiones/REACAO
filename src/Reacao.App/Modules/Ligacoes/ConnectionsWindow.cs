using Avalonia.Controls;
using Reacao.App.Localization;

namespace Reacao.App.Modules.Ligacoes;

/// <summary>Janela própria do módulo de Ligações (ADR 0100): uma só; abrir de novo traz a aberta para a frente.</summary>
public static class ConnectionsWindow
{
    private static Window? _open;

    public static Window Show(Window owner, ConnectionsViewModel vm)
    {
        // Só a do mesmo dono: uma janela esquecida aberta de outra principal (testes) deixava esta destravada.
        if (_open is { } w && w.Owner == owner)
        {
            w.Activate();
            return w;
        }

        var window = new Window
        {
            Title = Localizer.Instance["connections.title"],
            Width = 1440,
            Height = 820,
            MinWidth = 760,
            MinHeight = 440,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new ConnectionsView { DataContext = vm },
        };
        // A janela principal fica travada com o módulo aberto: nada se move na estrutura enquanto se modela a ligação.
        owner.IsEnabled = false;
        window.Closed += (_, _) =>
        {
            if (_open == window)
                _open = null;
            owner.IsEnabled = true;
        };
        _open = window;
        Reacao.App.Views.WindowFit.ToScreen(window);
        window.Show(owner);
        return window;
    }
}
