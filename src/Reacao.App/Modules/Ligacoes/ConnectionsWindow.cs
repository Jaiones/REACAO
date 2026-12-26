using Avalonia.Controls;
using Reacao.App.Localization;

namespace Reacao.App.Modules.Ligacoes;

/// <summary>Janela própria do módulo de Ligações (ADR 0100): uma só; abrir de novo traz a aberta para a frente.</summary>
public static class ConnectionsWindow
{
    private static Window? _open;

    public static Window Show(Window owner, ConnectionsViewModel vm)
    {
        if (_open is { } w)
        {
            if (w.Owner == owner)
            {
                w.Activate();
                return w;
            }

            // A aberta é de outra janela principal (fechada, ou outra sessão no mesmo processo): fecha, para esta travar e
            // ganhar a sua. Antes, esta ficava destravada e o módulo seguia preso à janela velha (CI do main, 26/12).
            w.Close();
        }

        var window = new Window
        {
            Title = Localizer.Instance["connections.title"],
            Width = 1440,
            Height = 820,
            MinWidth = 800,
            MinHeight = 480,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new ConnectionsView { DataContext = vm },
        };
        // A janela principal fica travada com o módulo aberto: nada se move na estrutura enquanto se modela a ligação.
        owner.IsEnabled = false;
        window.Closed += (_, _) =>
        {
            _open = null;
            owner.IsEnabled = true;
        };
        _open = window;
        window.Show(owner);
        return window;
    }
}
