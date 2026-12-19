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

    [Fact]
    public void Selected_shell_shows_in_properties_and_is_deleted_without_its_nodes()
    {
        var m = new Reacao.Core.Model.StructuralModel();
        var concrete = new Reacao.Core.Model.Material("C30", 26e6, 25, 10.8e6, 1e-5, 2.5);
        var n = new[] { m.AddNode(1, 0, 0, 0), m.AddNode(2, 2, 0, 0), m.AddNode(3, 2, 2, 0), m.AddNode(4, 0, 2, 0) };
        m.AddShell(new Reacao.Core.Model.ShellElement(1, n[0], n[1], n[2], n[3], 0.12, concrete));
        _s.Vm.Session.OpenJson(Reacao.Core.IO.ModelFile.ToJson(m));

        _s.Vm.Interaction.Apply(SelectionSet.Of(shells: [1]), Reacao.App.ViewModels.SelectionModifier.Replace);
        Assert.Equal("Casca 1", _s.Vm.Dock.Properties.SelectionTitle);
        Assert.Contains(_s.Vm.Dock.Properties.Fields.OfType<ReadOnlyField>(), f => f.Value == "C30");

        Assert.True(_s.Vm.Registry.Run("edit.delete"));
        Assert.Empty(_s.Vm.Session.Document.Shells);
        Assert.Equal(4, _s.Vm.Session.Document.Nodes.Count);
    }

    [Fact]
    public async Task Selected_load_shows_its_case_and_text_and_delete_removes_only_it()
    {
        await _s.Vm.OpenExampleAsync();
        var d = _s.Vm.Session.Document;
        var c = d.LoadCases.First(x => x.Loads.Count > 1);
        var load = c.Loads[0];
        _s.Vm.Interaction.Apply(SelectionSet.Empty with { Loads = SelectionSet.LoadSet([load]) }, Reacao.App.ViewModels.SelectionModifier.Replace);
        Assert.Equal("Carga", _s.Vm.Dock.Properties.SelectionTitle);
        Assert.Contains(_s.Vm.Dock.Properties.Fields.OfType<ReadOnlyField>(), f => f.Label == c.Name);

        Assert.True(_s.Vm.Registry.Run("edit.delete"));
        var after = _s.Vm.Session.Document.LoadCases.Single(x => x.Key == c.Key);
        Assert.Equal(c.Loads.Count - 1, after.Loads.Count);
        Assert.DoesNotContain(after.Loads, l => ReferenceEquals(l, load));
    }
}
