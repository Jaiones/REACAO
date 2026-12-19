using Reacao.App.ViewModels.Panes;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Apoios selecionáveis (roadmap 5.4a): filtro, tipo nas Propriedades e apagar só o apoio.</summary>
public sealed class SupportSelectionTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Selected_supports_change_type_and_are_deleted_without_their_nodes()
    {
        await _s.Vm.OpenExampleAsync();
        var d = _s.Vm.Session.Document;
        var ids = d.Supports.Keys.Take(2).ToList();
        _s.Vm.Interaction.Apply(SelectionSet.Of(supports: ids), Reacao.App.ViewModels.SelectionModifier.Replace);
        Assert.Equal(ids, _s.Vm.Interaction.Selection.Supports.ToList());

        var type = _s.Vm.Dock.Properties.Fields.OfType<ChoiceField>().Single(f => f.Label == "Tipo de apoio");
        type.Selected = type.Items.Single(i => Equals(i.Value, SupportType.Pinned));
        Assert.All(ids, id => Assert.Equal(SupportPresets.Of(SupportType.Pinned).Fixes, _s.Vm.Session.Document.Supports[id].Fixes));

        var nodes = _s.Vm.Session.Document.Nodes.Count;
        Assert.True(_s.Vm.Registry.Run("edit.delete"));
        Assert.All(ids, id => Assert.False(_s.Vm.Session.Document.Supports.ContainsKey(id)));
        Assert.Equal(nodes, _s.Vm.Session.Document.Nodes.Count);

        // Filtro sem apoios: a seleção ignora os apoios.
        _s.Vm.Interaction.FilterSupports = false;
        _s.Vm.Interaction.Apply(SelectionSet.Of(supports: d.Supports.Keys.Skip(2)), Reacao.App.ViewModels.SelectionModifier.Replace);
        Assert.True(_s.Vm.Interaction.Selection.IsEmpty);
    }
}
