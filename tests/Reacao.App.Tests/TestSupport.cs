using Reacao.App.Localization;
using Reacao.App.Settings;
using Reacao.App.Themes;
using Reacao.App.ViewModels;

namespace Reacao.App.Tests;

/// <summary>Monta a janela principal sem tela, com preferências numa pasta temporária.</summary>
internal sealed class Shell : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "reacao-tests-" + Guid.NewGuid().ToString("N"));

    public Shell(UserSettings? initial = null, Localizer? localizer = null, Reacao.Editor.Catalog.UserProfileRegistry? profiles = null)
    {
        Store = new UserSettingsStore(Path.Combine(_dir, "settings.json"));
        if (initial is not null)
            Store.Save(initial);
        L = localizer ?? new Localizer();
        Vm = new MainWindowViewModel(L, Store, Theme, profiles);
    }

    public UserSettingsStore Store { get; }

    public Localizer L { get; }

    public NullThemeHost Theme { get; } = new();

    public MainWindowViewModel Vm { get; }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }
}
