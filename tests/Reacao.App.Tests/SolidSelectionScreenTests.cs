using Reacao.App.ViewModels.Panes;
using Reacao.Core.IO;
using Reacao.Core.Meshing;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Sólido selecionado: título e campos só de leitura nas Propriedades; Delete tira o sólido e deixa os nós.</summary>
public sealed class SolidSelectionScreenTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public void Selected_solid_shows_type_and_material_and_delete_removes_it()
    {
        var m = new StructuralModel();
        SolidMesher.Box(m, new Vector3(0, 0, 0), new Vector3(1, 1, 2), 1, 1, 2, new Material("C30", 30e6, 0.2, 12.5e6));
        _s.Vm.Session.OpenJson(ModelFile.ToJson(m));
        var nodes = _s.Vm.Session.Document.Nodes.Count;

        _s.Vm.Interaction.Selection = SelectionSet.Of(solids: [1]);
        var p = _s.Vm.Dock.Properties;
        Assert.Equal("Sólido 1", p.SelectionTitle);
        Assert.Equal("hexaedro", p.Fields.OfType<ReadOnlyField>().Single(f => f.Label == "Tipo").Value);
        Assert.Equal("C30", p.Fields.OfType<ReadOnlyField>().Single(f => f.Label == "Material").Value);

        _s.Vm.Registry.Run("edit.delete");
        Assert.Single(_s.Vm.Session.Document.Solids);
        Assert.Equal(nodes, _s.Vm.Session.Document.Nodes.Count);
    }
}
