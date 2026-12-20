using Reacao.App.ViewModels.Panes;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

// Agrupar barras (João, 20/12): o comando agrupa a seleção, a aba Grupos lista e seleciona, e mudar uma muda as outras.
public sealed class MemberGroupsTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Groups_the_selection_lists_it_and_keeps_the_members_alike()
    {
        await _s.Vm.OpenExampleAsync();
        var ids = _s.Vm.Session.Document.Members.Keys.Take(3).ToArray();
        _s.Vm.Interaction.Selection = SelectionSet.Of(members: ids);
        Assert.False(_s.Vm.Registry.Get("model.ungroupMembers").IsEnabled);
        Assert.True(_s.Vm.Registry.Run("model.groupMembers"));
        Assert.Equal("Grupo 1", Assert.Single(_s.Vm.Session.Document.MemberGroups).Name);

        // Mudar a seção de uma muda as outras, num passo de desfazer.
        var section = _s.Vm.Session.Document.Members[ids[0]].Section with { Name = "W 530 x 66" };
        _s.Vm.Session.History.Execute(new EditCommand("edit.test", d => d with { Members = d.Members.SetItem(ids[1], d.Members[ids[1]].With(section: section)) }));
        Assert.All(ids, id => Assert.Equal("W 530 x 66", _s.Vm.Session.Document.Members[id].Section.Name));

        // Aba Grupos do painel Projeto: a linha seleciona as barras do grupo.
        var p = _s.Vm.Dock.Project;
        p.SelectedSegment = p.Segments.Single(x => x.Key == "project.segment.groups");
        var row = p.Sections.Single().Items.Single();
        Assert.Equal(("Grupo 1", "3"), (row.Label, row.Count));
        _s.Vm.Interaction.Selection = SelectionSet.Empty;
        p.ActivateCommand.Execute(row);
        Assert.Equal(ids.Order(), _s.Vm.Interaction.Selection.Members.Order());

        Assert.True(_s.Vm.Registry.Run("model.ungroupMembers"));
        Assert.Empty(_s.Vm.Session.Document.MemberGroups);
    }
}
