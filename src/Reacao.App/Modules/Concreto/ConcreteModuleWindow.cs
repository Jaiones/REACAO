using Avalonia.Controls;
using Reacao.App.Localization;

namespace Reacao.App.Modules.Concreto;

/// <summary>Janela própria do módulo Concreto (molde da ADR 0100): uma só; abrir de novo traz a aberta para a frente.</summary>
public static class ConcreteModuleWindow
{
    private static Window? _open;

    /// <summary>A peça escolhida é detalhada fora da tela: o primeiro detalhe pode levar dezenas de segundos.</summary>
    public static void Background(Action work, Action then) =>
        Task.Run(work).ContinueWith(_ => Avalonia.Threading.Dispatcher.UIThread.Post(then), TaskScheduler.Default);

    public static Window Show(Window owner, ConcreteModuleViewModel vm)
    {
        if (_open is { } w)
        {
            w.Activate();
            return w;
        }

        vm.RunInBackground ??= Background;
        var window = new Window
        {
            Title = Localizer.Instance["concreteModule.title"],
            Width = 1240,
            Height = 760,
            MinWidth = 760,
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
