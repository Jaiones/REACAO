using Reacao.App.ViewModels.Panes;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

// Setinhas do painel Projeto (itens 2 e 11 da avaliação do João): grupos de nós, barras, apoios, eixos e níveis.
public sealed class ProjectTreeTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private ProjectPaneViewModel P => _s.Vm.Dock.Project;

    private IReadOnlyList<ProjectItemViewModel> Elements => P.Sections.Single(s => s.Header == "ELEMENTOS").Items;

    [Fact]
    public async Task Node_groups_open_with_the_arrow_and_select_by_joint_type()
    {
        await _s.Vm.OpenExampleAsync();
        var nodes = Elements.Single(i => i.Label == "Nós");
        Assert.True(nodes.HasChildren);
        Assert.Equal("▸", nodes.Chevron);
        Assert.DoesNotContain(Elements, i => i.Label == "Rotulados");

        P.ToggleCommand.Execute(nodes);
        Assert.Equal("▾", Elements.Single(i => i.Label == "Nós").Chevron);
        var pinned = Elements.Single(i => i.Label == "Rotulados" && i.Level == 1);
        var withSupport = Elements.Single(i => i.Label == "Com apoio");
        Assert.Equal("8", withSupport.Count);

        P.ActivateCommand.Execute(pinned);
        var d = _s.Vm.Session.Document;
        Assert.NotEmpty(_s.Vm.Interaction.Selection.Nodes);
        Assert.All(_s.Vm.Interaction.Selection.Nodes, id => Assert.Equal(NodeGroup.Pinned, Classification.JointGroup(d, id)));

        // Apoios por tipo.
        P.ToggleCommand.Execute(Elements.Single(i => i.Label == "Apoios"));
        var supportGroup = Elements.First(i => i.Level == 1 && i.Key.StartsWith("select:supportType:", StringComparison.Ordinal));
        P.ActivateCommand.Execute(supportGroup);
        Assert.Equal(int.Parse(supportGroup.Count, System.Globalization.CultureInfo.InvariantCulture), _s.Vm.Interaction.Selection.Nodes.Count);
    }

    [Fact]
    public async Task Axes_and_levels_list_each_one_and_select_what_lies_on_it()
    {
        await _s.Vm.OpenExampleAsync();
        var d = _s.Vm.Session.Document;
        var z = d.Nodes.Values.Max(n => n.Z);
        _s.Vm.Session.History.Execute(new EditCommand("edit.test", x => x with
        {
            GridAxes = [new GridAxis("A", 0, -100, 0, 100)],
            Levels = [new Level("Térreo", 0), new Level("Topo", z)],
        }));

        var refs = P.Sections.Single(s => s.Header == "REFERÊNCIAS").Items;
        P.ToggleCommand.Execute(refs.Single(i => i.Label == "Níveis"));
        refs = P.Sections.Single(s => s.Header == "REFERÊNCIAS").Items;
        var top = refs.Single(i => i.Label.StartsWith("Topo (+", StringComparison.Ordinal));
        P.ActivateCommand.Execute(top);
        Assert.All(_s.Vm.Interaction.Selection.Nodes, id => Assert.Equal(z, _s.Vm.Session.Document.Nodes[id].Z, 6));
        Assert.NotEmpty(_s.Vm.Interaction.Selection.Members);

        P.ToggleCommand.Execute(refs.Single(i => i.Label == "Eixos"));
        refs = P.Sections.Single(s => s.Header == "REFERÊNCIAS").Items;
        P.ActivateCommand.Execute(refs.Single(i => i.Label == "A" && i.Level == 1));
        Assert.All(_s.Vm.Interaction.Selection.Nodes, id => Assert.Equal(0, _s.Vm.Session.Document.Nodes[id].X, 6));
    }
}
