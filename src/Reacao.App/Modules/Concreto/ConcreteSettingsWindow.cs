using Avalonia.Controls;
using Reacao.App.Localization;

namespace Reacao.App.Modules.Concreto;

/// <summary>Janela das configurações do concreto, separada da janela onde se editam vigas, pilares e lajes: uma só; abrir de novo traz a aberta para a frente.</summary>
public static class ConcreteSettingsWindow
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
            Title = Localizer.Instance["concreteModule.settings.title"],
            Width = 1080,
            Height = 760,
            MinWidth = 760,
            MinHeight = 440,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new ConcreteSettingsView { DataContext = vm },
        };
        window.Closed += (_, _) => _open = null;
        _open = window;
        Reacao.App.Views.WindowFit.ToScreen(window);
        window.Show(owner);
        return window;
    }
}
