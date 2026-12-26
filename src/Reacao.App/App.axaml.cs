using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using Reacao.App.Localization;
using Reacao.App.Settings;
using Reacao.App.Themes;
using Reacao.App.ViewModels;
using Reacao.App.Views;

namespace Reacao.App;

public partial class App : Application, IThemeHost
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var vm = new MainWindowViewModel(Localizer.Instance, new UserSettingsStore(), this, Reacao.Editor.Catalog.UserProfileRegistry.Shared);
            // Começa na aba Arquivo, com o resto travado até Novo, Abrir ou Exemplo (pedido do João, 20/12).
            vm.Ribbon.IsLocked = true;
            desktop.MainWindow = new MainWindow { DataContext = vm };
            _ = vm.StartAssistantChannelAsync();
            desktop.Exit += (_, _) => vm.StopAssistantChannelAsync().GetAwaiter().GetResult();

            // Duplo clique no .reacao: o Windows e o Linux passam o caminho na linha de comando; o macOS, por evento.
            if (desktop.Args is [var path, ..])
                OpenFromSystem(desktop.MainWindow, vm, path);
            // Windows e Linux: duplo clique com o programa aberto chega pela outra instância.
            if (Program.Instance is { IsFirst: true } single)
            {
                single.Received += path => Dispatcher.UIThread.Post(() =>
                {
                    var window = desktop.MainWindow;
                    if (window.WindowState == WindowState.Minimized)
                        window.WindowState = WindowState.Normal;
                    window.Activate();
                    if (path.Length > 0)
                        OpenFromSystem(window, vm, path);
                });
                single.Listen();
            }

            if (this.TryGetFeature<IActivatableLifetime>() is { } activatable)
                activatable.Activated += (_, e) =>
                {
                    if (e is FileActivatedEventArgs { Files: [var file, ..] } && file.TryGetLocalPath() is { } local)
                        OpenFromSystem(desktop.MainWindow, vm, local);
                };
        }
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Abre o arquivo que o sistema mandou; espera a janela aparecer, porque a mensagem de erro precisa dela.</summary>
    internal static void OpenFromSystem(Window window, MainWindowViewModel vm, string path)
    {
        if (window.IsVisible)
            vm.OpenRecent(path);
        else
            window.Opened += (_, _) => vm.OpenRecent(path);
    }

    /// <summary>Aplica o tema claro ou escuro (IThemeHost).</summary>
    public void Apply(AppTheme theme) =>
        RequestedThemeVariant = theme == AppTheme.Dark ? ThemeVariant.Dark : ThemeVariant.Light;
}
