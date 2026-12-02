using Reacao.App.Commands;
using Reacao.App.Localization;
using Xunit;

namespace Reacao.App.Tests;

public class CommandRegistryTests
{
    private sealed class Dummy : IShellActions
    {
        public int Theme, Language, Future;
        public void ToggleTheme() => Theme++;
        public void ToggleLanguage() => Language++;
        public void ToggleFutureFeatures() => Future++;
    }

    private static CommandRegistry Create() => BuiltInCommands.Create(new Dummy());

    [Fact]
    public void Ids_are_unique()
    {
        var ids = Create().All.Select(c => c.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    [Fact]
    public void Registering_the_same_id_twice_fails()
    {
        var r = new CommandRegistry();
        var c = new AppCommand("x", RibbonTab.File, "g", "l", "save", CommandStatus.Planned, "0.4");
        r.Register(c);
        Assert.Throws<InvalidOperationException>(() => r.Register(c));
    }

    // ADR 0020, decisão 7: nenhum botão finge funcionar.
    [Fact]
    public void Only_ready_commands_have_an_action()
    {
        foreach (var c in Create().All)
        {
            if (c.Status == CommandStatus.Ready)
                Assert.True(c.Execute is not null, $"{c.Id} está pronto mas não tem ação");
            else
                Assert.True(c.Execute is null, $"{c.Id} não está pronto mas tem ação");
        }
    }

    [Fact]
    public void Planned_commands_belong_to_a_later_version()
    {
        foreach (var c in Create().All.Where(c => c.Status == CommandStatus.Planned))
            Assert.True(CommandRegistry.CompareVersions(c.AvailableIn, CommandRegistry.CurrentVersion) > 0, c.Id);
        foreach (var c in Create().All.Where(c => c.Status != CommandStatus.Planned))
            Assert.Equal(CommandRegistry.CurrentVersion, c.AvailableIn);
    }

    [Fact]
    public void Every_text_and_icon_key_exists()
    {
        var keys = Localizer.KeysOf("pt-BR").ToHashSet();
        foreach (var c in Create().All)
        {
            Assert.Contains(c.LabelKey, keys);
            Assert.Contains(c.Group, keys);
            if (c.TooltipKey is not null)
                Assert.Contains(c.TooltipKey, keys);
        }
        foreach (var tab in Enum.GetValues<RibbonTab>())
            Assert.Contains("tab." + tab.ToString().ToLowerInvariant(), keys);

        var icons = IconKeys();
        foreach (var c in Create().All)
            Assert.True(icons.Contains(c.Icon), $"Ícone ausente em Icons.axaml: {c.Icon} ({c.Id})");
    }

    [Fact]
    public void Run_executes_only_ready_commands()
    {
        var shell = new Dummy();
        var r = BuiltInCommands.Create(shell);
        Assert.True(r.Run("app.theme"));
        Assert.Equal(1, shell.Theme);
        Assert.False(r.Run("file.open"));      // em desenvolvimento
        Assert.False(r.Run("design.steel"));   // v0.4
        Assert.False(r.Run("nao.existe"));
    }

    [Fact]
    public void Every_tab_has_commands_and_the_file_tab_has_the_preferences()
    {
        var r = Create();
        foreach (var tab in Enum.GetValues<RibbonTab>())
            Assert.Contains(r.All, c => c.Tab == tab);
        Assert.All(new[] { "app.theme", "app.language", "app.futureFeatures" }, id => Assert.True(r.Get(id).IsEnabled));
    }

    [Theory]
    [InlineData("0.2", "0.10", -1)]
    [InlineData("1.0", "0.9", 1)]
    [InlineData("0.4", "0.4", 0)]
    public void Versions_compare_numerically(string a, string b, int sign) =>
        Assert.Equal(sign, Math.Sign(CommandRegistry.CompareVersions(a, b)));

    internal static HashSet<string> IconKeys()
    {
        var dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "Reacao.sln")))
            dir = Path.GetDirectoryName(dir)!;
        var xaml = File.ReadAllText(Path.Combine(dir, "src", "Reacao.App", "Themes", "Icons.axaml"));
        return System.Text.RegularExpressions.Regex.Matches(xaml, "x:Key=\"Icon\\.([A-Za-z0-9]+)\"")
            .Select(m => m.Groups[1].Value).ToHashSet();
    }
}
