using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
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
        }
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Aplica o tema claro ou escuro (IThemeHost).</summary>
    public void Apply(AppTheme theme) =>
        RequestedThemeVariant = theme == AppTheme.Dark ? ThemeVariant.Dark : ThemeVariant.Light;
}
