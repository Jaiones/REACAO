using Reacao.App.ViewModels.Panes;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Inspetor da placa (7.1d): papel laje/parede e um campo "x; y; z" por canto do contorno.</summary>
public sealed class PlateOutlineInspectorTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public void Corners_are_edited_in_the_inspector_and_a_bad_corner_shows_the_reason()
    {
        var material = new Material("C30", 30e6, 0.2, 12.5e6);
        _s.Vm.Session.History.Execute(PlateEdits.AddPlate(
            [new Vec3(0, 0, 0), new Vec3(4, 0, 0), new Vec3(4, 0, 3), new Vec3(0, 0, 3)], new PlateSpec(0.15, material, 1)));
        _s.Vm.Interaction.Selection = SelectionSet.Of(plates: [1]);
        var p = _s.Vm.Dock.Properties;

        var kind = p.Fields.OfType<ChoiceField>().Single(f => f.Label == "Papel");
        Assert.Equal("Laje", kind.Selected!.Label);
        kind.Selected = kind.Items.Single(i => i.Label == "Parede");
        Assert.Equal(PlateKind.Wall, _s.Vm.Session.Document.Plates[1].Kind);

        var corner = _s.Vm.Dock.Properties.Fields.OfType<TextField>().Single(f => f.Label == "Canto 3");
        Assert.Equal("4; 0; 3", corner.Text);
        corner.Text = "5; 0; 3";
        corner.Commit();
        Assert.Equal("", corner.Error);
        Assert.Equal(new Vector3(5, 0, 3), _s.Vm.Session.Document.Plates[1].Outline[2]);

        corner = _s.Vm.Dock.Properties.Fields.OfType<TextField>().Single(f => f.Label == "Canto 3");
        corner.Text = "5; 2; 3"; // tira a parede do plano
        corner.Commit();
        Assert.NotEmpty(corner.Error);
        Assert.Equal(new Vector3(5, 0, 3), _s.Vm.Session.Document.Plates[1].Outline[2]);

        corner.Text = "5; 0";
        corner.Commit();
        Assert.Equal("Digite x; y; z separados por ponto e vírgula.", corner.Error);
    }
}
