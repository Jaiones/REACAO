using Avalonia.Controls;
using Reacao.App.Localization;

namespace Reacao.App.Modules.Concreto;

/// <summary>Janela própria do módulo Concreto (molde da ADR 0100): uma só; abrir de novo traz a aberta para a frente.</summary>
public static class ConcreteModuleWindow
{
    private static Window? _open;

    public static Window Show(Window owner, ConcreteModuleViewModel vm)
    {
        if (_open is { } w)
        {
            w.Activate();
            return w;
        }

        var window = new Window
        {
            Title = Localizer.Instance["concreteModule.title"],
            Width = 1240,
            Height = 760,
            MinWidth = 1080,
            MinHeight = 440,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new ConcreteModuleView { DataContext = vm },
        };
        window.Closed += (_, _) => _open = null;
        _open = window;
        Reacao.App.Views.WindowFit.ToScreen(window);
        window.Show(owner);
        return window;
    }
}
