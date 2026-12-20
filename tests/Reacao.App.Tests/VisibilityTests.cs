using Reacao.App.ViewModels.Panes;
using Xunit;

namespace Reacao.App.Tests;

// Qualidade de vida (João, 20/12): olho por tipo de elemento, Esc volta à vista 3D e o seletor de caso só com cargas.
public sealed class VisibilityTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private ProjectPaneViewModel P => _s.Vm.Dock.Project;

    [Fact]
    public async Task Eye_on_the_project_tree_hides_and_shows_a_kind_of_element()
    {
        await _s.Vm.OpenExampleAsync();
        var view = _s.Vm.Dock.View3D;
        Assert.NotEmpty(view.Scene.Members);

        var members = P.Sections.SelectMany(s => s.Items).Single(i => i.Label == "Barras");
        Assert.True(members.CanHide);
        members.IsShown = false;
        Assert.Empty(view.Scene.Members);
        Assert.NotEmpty(view.Scene.Nodes);

        P.Sections.SelectMany(s => s.Items).Single(i => i.Label == "Barras").IsShown = true;
        Assert.NotEmpty(view.Scene.Members);
    }

    [Fact]
    public async Task Escape_leaves_a_table_and_returns_to_the_3d_view()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.Registry.Run("loads.manager");
        Assert.IsNotType<ViewDocumentViewModel>(_s.Vm.Dock.Views!.ActiveDockable);

        _s.Vm.Escape();
        Assert.Same(_s.Vm.Dock.View3D, _s.Vm.Dock.Views!.ActiveDockable);
    }

    [Fact]
    public async Task Active_case_selector_shows_only_with_loads_on()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.Ribbon.Select(Reacao.App.Commands.RibbonTab.Model);
        _s.Vm.Display.ShowLoads = false;
        Assert.False(P.ShowActiveCase);

        _s.Vm.Ribbon.Select(Reacao.App.Commands.RibbonTab.Loads);
        Assert.True(P.ShowActiveCase);
    }
}
