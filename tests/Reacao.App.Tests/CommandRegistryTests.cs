using Reacao.App.Commands;
using Reacao.App.Localization;
using Xunit;

namespace Reacao.App.Tests;

public class CommandRegistryTests
{
    private sealed class Dummy : IShellActions
    {
        public int Theme, Language, Future, Opened, Undone;
        public List<string> Calls { get; } = [];
        public bool CanUndo { get; set; }
        public bool CanRedo => false;
        public string? UndoDetail => CanUndo ? "Desfazer: mover 1 nó(s)" : null;
        public string? RedoDetail => null;
        public void OpenView(Reacao.App.ViewModels.Panes.ViewKind kind) => Calls.Add("view." + kind);
        public void SplitViews() => Calls.Add("split");
        public void OpenUnderlays() => Calls.Add("underlays");

        public void OpenGenerators() => Calls.Add("generators");
        public void OpenSelectionView() => Calls.Add("selectionView");
        public void ZoomFit() => Calls.Add("fit");
        public void SelectTool() => Calls.Add("selectTool");
        public void SelectAll() => Calls.Add("all");
        public void InvertSelection() => Calls.Add("invert");
        public void SelectSameSection() => Calls.Add("similar");
        public void Escape() => Calls.Add("esc");
        public void DeleteSelection() => Calls.Add("delete");
        public void NodeTool() => Calls.Add("node");
        public void OpenCriteria(Reacao.App.ViewModels.Panes.CriteriaSection section) => Calls.Add("criteria." + section);
        public void CheckCriteria() => Calls.Add("checkCriteria");
        public void RunAnalysis() => Calls.Add("run");

        public void RunPDelta() => Calls.Add("pdelta");

        public void RunModal() => Calls.Add("modal");

        public void RunBuckling() => Calls.Add("buckling");
        public void VerifyModel() => Calls.Add("verify");
        public bool CanRunAnalysis => true;
        public bool HasResults => false;
        public void ToggleDeformed() { }
        public void ToggleReactions() { }
        public void ToggleDiagrams() { }
        public void ToggleProbe() { }
        public void ShowExtremes() { }
        public void OpenTables(Reacao.App.ViewModels.Panes.TableTab tab) => Calls.Add("tables." + tab);
        public void OpenUserProfiles() => Calls.Add("userProfiles");
        public void OpenEngines() => Calls.Add("engines");
        public void OpenLoadCases() => Calls.Add("loadCases");
        public void OpenAxes() => Calls.Add("axes");

        public void OpenLevels() => Calls.Add("levels");
        public void OpenLayers() => Calls.Add("layers");
        public void OpenMemberDesign() => Calls.Add("memberDesign");

        public void OpenMemberDesignAt(int tab) => Calls.Add("memberDesign:" + tab);

        public void OpenProposals() => Calls.Add("proposals");

        public void OpenReleases() => Calls.Add("releases");

        public void OpenStories() => Calls.Add("stories");

        public void AssignSection() => Calls.Add("section");
        public void OpenComparison() => Calls.Add("comparison");
        public bool HasComparison => false;
        public string EngineLabel => "";
        public void StartTool(Reacao.App.ViewModels.ToolMode tool) => Calls.Add("tool." + tool);
        public bool HasSelection => false;
        public bool HasMemberSelection => false;
        public void ToggleTheme() => Theme++;
        public void ToggleLanguage() => Language++;
        public void ToggleFutureFeatures() => Future++;
        public void NewProject() { }
        public void OpenProject() => Opened++;
        public void OpenExample() { }
        public void SaveProject() { }
        public void SaveProjectAs() { }
        public void Undo() => Undone++;
        public void Redo() { }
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
        Assert.True(r.Run("file.open"));
        Assert.Equal(1, shell.Opened);
        Assert.False(r.Run("model.releases")); // em desenvolvimento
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

    [Fact]
    public void Undo_depends_on_the_history_and_explains_itself()
    {
        var shell = new Dummy();
        var r = BuiltInCommands.Create(shell);
        var l = new Localizer();
        Assert.False(r.Get("edit.undo").IsEnabled);
        Assert.False(r.Run("edit.undo"));
        Assert.Equal("Desfazer (Ctrl+Z)\nNada para desfazer.", Reacao.App.ViewModels.RibbonButtonViewModel.BuildTooltip(r.Get("edit.undo"), l));
        shell.CanUndo = true;
        Assert.True(r.Run("edit.undo"));
        Assert.Equal(1, shell.Undone);
        Assert.Equal("Desfazer (Ctrl+Z)\nDesfazer: mover 1 nó(s)", Reacao.App.ViewModels.RibbonButtonViewModel.BuildTooltip(r.Get("edit.undo"), l));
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

// O nome do passo de desfazer ("Desfazer: …") vem da chave de cada EditCommand: chave sem texto aparecia crua, como
// "edit.changeLoads", na dica do botão (conferência do desfazer, 26/12).
public sealed class UndoLabelTests
{
    [Fact]
    public void Every_edit_command_name_has_a_text_in_both_languages()
    {
        var dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "Reacao.sln")))
            dir = Path.GetDirectoryName(dir)!;
        var keys = Directory.EnumerateFiles(Path.Combine(dir, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .SelectMany(f => System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(f), "new(?: EditCommand)?\\(\"(edit\\.[A-Za-z.]+)\"").Select(m => m.Groups[1].Value))
            .ToHashSet();
        Assert.True(keys.Count > 50);
        foreach (var language in new[] { "pt-BR", "en-US" })
        {
            var l = new Reacao.App.Localization.Localizer(language);
            Assert.Empty(keys.Where(k => l[k] == $"[{k}]").Order());
        }
    }
}
