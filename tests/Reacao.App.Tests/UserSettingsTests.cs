using Reacao.App.Settings;
using Xunit;

namespace Reacao.App.Tests;

public class UserSettingsTests
{
    private static string TempFile() => Path.Combine(Path.GetTempPath(), "reacao-settings-" + Guid.NewGuid().ToString("N"), "settings.json");

    [Fact]
    public void Missing_file_gives_defaults()
    {
        var s = new UserSettingsStore(TempFile()).Load();
        Assert.Equal(AppTheme.Dark, s.Theme);
        Assert.Equal("pt-BR", s.Language);
        Assert.True(s.ShowFutureFeatures);
    }

    [Fact]
    public void Round_trip()
    {
        var store = new UserSettingsStore(TempFile());
        var s = new UserSettings { Theme = AppTheme.Light, Language = "en-US", ShowFutureFeatures = false };
        store.Save(s);
        Assert.Equal(s, store.Load());
        Directory.Delete(Path.GetDirectoryName(store.Path)!, true);
    }

    [Fact]
    public void Corrupted_file_gives_defaults()
    {
        var path = TempFile();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{ isto não é json");
        Assert.Equal(new UserSettings(), new UserSettingsStore(path).Load());
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }
}
