using Reacao.App.Commands;
using Reacao.App.Settings;
using Reacao.App.ViewModels;
using Reacao.App.ViewModels.Panes;
using Xunit;

namespace Reacao.App.Tests;

public class RibbonViewModelTests
{
    [Fact]
    public void Tabs_follow_the_workflow_and_model_starts_selected()
    {
        using var s = new Shell();
        Assert.Equal(["Arquivo", "Configuração", "Vista", "Modelo", "Cargas", "Análise", "Resultados"], s.Vm.Ribbon.Tabs.Select(t => t.Header));
        Assert.Equal(RibbonTab.Model, s.Vm.Ribbon.SelectedTab!.Tab);
        Assert.Single(s.Vm.Ribbon.Tabs, t => t.IsSelected);
    }

    // Faixa mais limpa (João, 20/12): módulos auxiliares na Análise; seção, liberações e tipo de barra só nas Propriedades;
    // Desfazer, Refazer e Recursos futuros fora da aba Arquivo, mas ainda pelos atalhos e pela busca.
    [Fact]
    public void Ribbon_keeps_modules_in_analysis_and_drops_duplicates()
    {
        using var s = new Shell();
        string[] Ids(RibbonTab tab) => [.. s.Vm.Ribbon.Tabs.Single(t => t.Tab == tab).Groups.SelectMany(g => g.Items).Select(b => b.Id)];
        Assert.Subset(Ids(RibbonTab.Analysis).ToHashSet(), new HashSet<string> { "model.connections", "model.foundations", "loads.openfoam" });
        Assert.DoesNotContain("model.connections", Ids(RibbonTab.Model));
        Assert.DoesNotContain("loads.openfoam", Ids(RibbonTab.Loads));
        Assert.Empty(Ids(RibbonTab.Model).Intersect(["model.section", "model.releases", "model.memberDesign"]));
        Assert.Empty(Ids(RibbonTab.File).Intersect(["edit.undo", "edit.redo", "app.futureFeatures"]));
        Assert.Contains(s.Vm.Ribbon.QuickAccess, b => b.Id == "edit.undo");
        Assert.True(s.Vm.Registry.Get("app.futureFeatures").IsAvailable);
    }

    [Fact]
    public async Task Starts_locked_on_the_file_tab_until_a_project_is_started()
    {
        using var s = new Shell();
        s.Vm.Ribbon.IsLocked = true;
        Assert.Equal(RibbonTab.File, s.Vm.Ribbon.SelectedTab!.Tab);
        Assert.All(s.Vm.Ribbon.Tabs, t => Assert.Equal(t.Tab == RibbonTab.File, t.IsEnabled));
        Assert.False(s.Vm.Registry.Run("analysis.run"));
        Assert.False(s.Vm.Ribbon.QuickAccess.Single(b => b.Id == "analysis.run").IsEnabled);
        Assert.True(s.Vm.Ribbon.Tabs.Single(t => t.Tab == RibbonTab.File).Groups.SelectMany(g => g.Items).Single(b => b.Id == "file.openExample").IsEnabled);

        await s.Vm.OpenExampleAsync();
        Assert.False(s.Vm.Ribbon.IsLocked);
        Assert.Equal(RibbonTab.Model, s.Vm.Ribbon.SelectedTab!.Tab);
        Assert.All(s.Vm.Ribbon.Tabs, t => Assert.True(t.IsEnabled));
    }

    [Fact]
    public void Selecting_a_tab_moves_the_selection()
    {
        using var s = new Shell();
        var results = s.Vm.Ribbon.Tabs.First(t => t.Tab == RibbonTab.Results);
        s.Vm.Ribbon.SelectTabCommand.Execute(results);
        Assert.True(results.IsSelected);
        Assert.Single(s.Vm.Ribbon.Tabs, t => t.IsSelected);
        Assert.Contains(results.Groups, g => g.Key == "grp.resultType");
    }

    [Fact]
    public void Future_commands_show_with_version_tag_and_disabled()
    {
        using var s = new Shell();
        s.Vm.Ribbon.Select(RibbonTab.View);
        var revit = s.Vm.Ribbon.SelectedTab!.Groups.SelectMany(g => g.Items).Single(b => b.Id == "revit.link");
        Assert.True(revit.IsPlanned);
        Assert.Equal("v1.0", revit.VersionTag);
        Assert.False(revit.RunCommand.CanExecute(null));
        Assert.Contains("v1.0", revit.Tooltip);
    }

    [Fact]
    public void Hiding_future_features_removes_planned_items_and_empty_groups_and_is_saved()
    {
        using var s = new Shell();
        s.Vm.Ribbon.Select(RibbonTab.Results);
        Assert.True(s.Vm.Registry.Run("app.futureFeatures"));
        var all = s.Vm.Ribbon.Tabs.SelectMany(t => t.Groups).SelectMany(g => g.Items).ToList();
        Assert.DoesNotContain(all, b => b.IsPlanned);
        // No grupo Dimensionamento só fica o que está pronto (aço NBR 8800, desde a 4.1b).
        Assert.Equal(["design.steel", "design.concrete", "design.timber", "design.concreteElement", "design.connections", "design.optimizeGroups"],
            s.Vm.Ribbon.Tabs.Single(t => t.Tab == RibbonTab.Results).Groups.Single(g => g.Key == "grp.design").Items.Select(b => b.Id));
        Assert.Equal(RibbonTab.Results, s.Vm.Ribbon.SelectedTab!.Tab);   // a aba escolhida se mantém
        Assert.False(s.Store.Load().ShowFutureFeatures);
    }

    [Fact]
    public async Task Temperature_button_starts_the_member_load_tool_with_temperature()
    {
        // Antes ficava apagado como "Em desenvolvimento", embora a carga de temperatura em barra já existisse.
        using var s = new Shell();
        await s.Vm.OpenExampleAsync();
        var button = s.Vm.Ribbon.Tabs.Single(t => t.Tab == Reacao.App.Commands.RibbonTab.Loads).Groups.SelectMany(g => g.Items).Single(b => b.Id == "loads.thermal");
        Assert.True(button.IsEnabled);
        Assert.True(s.Vm.Registry.Run("loads.thermal"));
        Assert.Equal(Reacao.App.ViewModels.ToolMode.MemberLoad, s.Vm.Interaction.Tool);
        Assert.Equal(Reacao.Editor.Editing.MemberLoadType.Temperature, s.Vm.Tools.Options.LoadType);
    }

    [Fact]
    public void Quick_access_has_save_undo_redo_and_run()
    {
        using var s = new Shell();
        Assert.Equal(["file.save", "edit.undo", "edit.redo", "analysis.run"], s.Vm.Ribbon.QuickAccess.Select(b => b.Id));
    }

    [Fact]
    public void Language_switch_rebuilds_the_ribbon_in_english_keeping_the_tab()
    {
        using var s = new Shell();
        s.Vm.Ribbon.Select(RibbonTab.Loads);
        s.Vm.Registry.Run("app.language");
        Assert.Equal(["File", "Settings", "View", "Model", "Loads", "Analysis", "Results"], s.Vm.Ribbon.Tabs.Select(t => t.Header));
        Assert.Equal(RibbonTab.Loads, s.Vm.Ribbon.SelectedTab!.Tab);
        Assert.Equal("en-US", s.Store.Load().Language);
        Assert.Equal("Untitled", s.Vm.ProjectName);
        Assert.Equal("Project", s.Vm.Dock.Project.Title);
    }
}

public class MainWindowViewModelTests
{
    [Fact]
    public void Starts_from_saved_preferences()
    {
        using var s = new Shell(new UserSettings { Theme = AppTheme.Light, Language = "en-US", ShowFutureFeatures = false });
        Assert.Equal(AppTheme.Light, s.Theme.Last);
        Assert.Equal("en-US", s.L.Language);
        Assert.False(s.Vm.Ribbon.ShowFuture);
    }

    [Fact]
    public void Theme_toggle_applies_and_saves()
    {
        using var s = new Shell();
        Assert.Equal(AppTheme.Dark, s.Theme.Last);
        s.Vm.Registry.Run("app.theme");
        Assert.Equal(AppTheme.Light, s.Theme.Last);
        Assert.False(s.Vm.IsDark);
        Assert.Equal(AppTheme.Light, s.Store.Load().Theme);
    }

    [Fact]
    public void Results_state_shows_in_the_title()
    {
        using var s = new Shell();
        Assert.Equal("Sem resultados", s.Vm.ResultsText);
        s.Vm.Results = ResultsState.Outdated;
        Assert.Equal("Resultados: desatualizados", s.Vm.ResultsText);
    }

    [Fact]
    public void Default_layout_has_project_left_views_center_properties_right()
    {
        using var s = new Shell();
        var main = (Dock.Model.Core.IDock)s.Vm.Layout.ActiveDockable!;
        var docks = main.VisibleDockables!.OfType<Dock.Model.Core.IDock>().Where(d => d is not Dock.Model.Controls.IProportionalDockSplitter).ToList();
        Assert.Equal(["LeftDock", "Center", "RightDock"], docks.Select(d => d.Id));
        Assert.Same(s.Vm.Dock.Project, docks[0].ActiveDockable);
        Assert.Same(s.Vm.Dock.Properties, docks[2].ActiveDockable);
        // No centro: vistas em cima e mensagens embaixo.
        var center = docks[1].VisibleDockables!.OfType<Dock.Model.Core.IDock>().Where(d => d is not Dock.Model.Controls.IProportionalDockSplitter).ToList();
        Assert.Equal(["Views", "BottomDock"], center.Select(d => d.Id));
        Assert.Same(s.Vm.Dock.View3D, center[0].ActiveDockable);
        Assert.Same(s.Vm.Dock.Messages, center[1].ActiveDockable);
    }
}

public class CommandSearchTests
{
    [Fact]
    public void Search_ignores_accents_and_case_and_puts_ready_commands_first()
    {
        using var s = new Shell();
        s.Vm.Search.Query = "tema";
        Assert.True(s.Vm.Search.IsOpen);
        Assert.Equal("app.theme", s.Vm.Search.Selected!.Button.Id);

        s.Vm.Search.Query = "ANALISE";
        Assert.Empty(s.Vm.Search.Results);   // "Análise" é aba, não comando
        s.Vm.Search.Query = "calcul";
        Assert.Contains(s.Vm.Search.Results, r => r.Button.Id == "analysis.run");
    }

    [Fact]
    public void Enter_runs_only_ready_commands()
    {
        using var s = new Shell();
        s.Vm.Search.Query = "idioma";
        Assert.True(s.Vm.Search.RunSelected());
        Assert.Equal("en-US", s.L.Language);
        Assert.False(s.Vm.Search.IsOpen);

        s.Vm.Search.Query = "Revit";
        s.Vm.Search.Selected = s.Vm.Search.Results.Single(r => r.Button.Id == "revit.link");
        Assert.False(s.Vm.Search.RunSelected());   // previsto para a v1.0
    }
}

public class PaneTests
{
    [Fact]
    public void Project_pane_lists_sections_and_filters()
    {
        using var s = new Shell();
        var p = s.Vm.Dock.Project;
        Assert.Equal(["REFERÊNCIAS", "ELEMENTOS", "ATRIBUTOS"], p.Sections.Select(x => x.Header));
        p.FilterText = "barr";
        Assert.Equal("Barras", Assert.Single(Assert.Single(p.Sections).Items).Label);
        p.FilterText = "xyz";
        Assert.True(p.HasNoRows);
    }

    [Fact]
    public void Project_pane_segments_switch_and_counts_update()
    {
        using var s = new Shell();
        var p = s.Vm.Dock.Project;
        p.SelectSegmentCommand.Execute(p.Segments[2]);
        Assert.Equal(["CARGAS"], p.Sections.Select(x => x.Header));
        p.SelectSegmentCommand.Execute(p.Segments[0]);
        p.SetSummary(ModelSummary.Empty with { Members = 96, Nodes = 58 });
        var elements = p.Sections.Single(x => x.Header == "ELEMENTOS").Items;
        Assert.Equal("96", elements.Single(i => i.Label == "Barras").Count);
        Assert.Single(p.Segments, x => x.IsSelected);
    }

    [Fact]
    public void Status_toggles_are_screen_state_only()
    {
        using var s = new Shell();
        var grid = s.Vm.StatusBar.Toggles.Single(t => t.Key == "status.grid");
        Assert.True(grid.IsOn);
        s.Vm.ToggleStatusCommand.Execute("status.grid");
        Assert.False(grid.IsOn);
        Assert.Equal("Grade", grid.Label);
    }
}
