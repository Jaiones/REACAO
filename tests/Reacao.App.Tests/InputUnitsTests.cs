using Reacao.App.ViewModels;
using Reacao.App.ViewModels.Panes;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Caixas de entrada nas unidades de exibição: coordenadas, nós no inspetor e cargas da ferramenta.</summary>
public sealed class InputUnitsTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Coordinates_node_fields_and_loads_are_typed_in_the_display_units()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.Units = new DisplayUnits(ForceUnit.TonneForce, LengthUnit.Centimeter);

        // Coordenadas em cm: "300; 0; 50" cria o nó em (3; 0; 0,5) m.
        _s.Vm.NodeTool();
        _s.Vm.CoordinateText = "300; 0; 50";
        _s.Vm.SubmitCoordinates();
        var node = _s.Vm.Session.Document.Nodes.Values.Last();
        Assert.Equal((3.0, 0.0, 0.5), (node.X, node.Y, node.Z));
        Assert.Equal("cm", _s.Vm.Interaction.DynamicInput!.Fields[0].Unit);

        // Inspetor do nó: mostra e recebe cm.
        _s.Vm.Escape();
        _s.Vm.Interaction.Selection = SelectionSet.Of(nodes: [node.Id]);
        var x = _s.Vm.Dock.Properties.Fields.OfType<TextField>().Single(f => f.Label == "X");
        Assert.Equal(("300", "cm"), (x.Text, x.Unit));
        x.Text = "450";
        x.CommitCommand.Execute(null);
        Assert.Equal(4.5, _s.Vm.Session.Document.Nodes[node.Id].X, 9);

        // Carga nodal em tf: o padrão de −10 kN vira −1,02 tf, e 2 tf digitados chegam como 19,6 kN.
        Assert.Equal(-10 / 9.80665, _s.Vm.Tools.Options.Fz, 9);
        Assert.Equal("tf", _s.Vm.Tools.Options.ForceUnit);
        _s.Vm.Tools.Options.Fz = -2;
        Assert.Equal(-2 * 9.80665, _s.Vm.Tools.Options.NodalInBase.Fz, 9);
        _s.Vm.Tools.Options.LoadValue = 1;
        Assert.Equal("tf/cm", _s.Vm.Tools.Options.ValueUnit);
        Assert.Equal(9.80665 * 100, _s.Vm.Tools.Options.LoadSpec.Value, 6);
    }
}
