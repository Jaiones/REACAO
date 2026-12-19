using Reacao.App.ViewModels.Panes;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Apoio inclinado nas Propriedades e eixos inclinados no gerador (roadmap 5.4d).</summary>
public sealed class InclinedScreenTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Support_inclination_is_edited_in_properties_and_the_axis_generator_rotates()
    {
        await _s.Vm.OpenExampleAsync();
        var id = _s.Vm.Session.Document.Supports.Keys.First();
        _s.Vm.Interaction.Selection = SelectionSet.Of(supports: [id]);
        TextField Angle() => _s.Vm.Dock.Properties.Fields.OfType<TextField>().Single(f => f.Label == "Inclinação no plano XZ");
        Assert.Equal("0", Angle().Text);
        var field = Angle();
        field.Text = "120";
        field.CommitCommand.Execute(null);
        Assert.NotEmpty(field.Error);
        field = Angle();
        field.Text = "15";
        field.CommitCommand.Execute(null);
        Assert.Equal(15, DrawEdits.SupportAngle(_s.Vm.Session.Document.Supports[id])!.Value, 9);
        _s.Vm.Registry.Run("edit.undo");
        Assert.Null(_s.Vm.Session.Document.Supports[id].Axes);

        _s.Vm.OpenAxes();
        var refs = _s.Vm.AxesPane!;
        refs.AxesX.Spacings = "6";
        refs.AxesY.Spacings = "6";
        refs.Angle = 30;
        Assert.True(refs.Apply());
        var axis1 = _s.Vm.Session.Document.GridAxes.Single(a => a.Name == "1");
        // Eixo 1 (paralelo a Y antes de girar) passa pela origem e fica a 30° + 90° do X.
        var dir = Math.Atan2(axis1.EndY - axis1.StartY, axis1.EndX - axis1.StartX) * 180 / Math.PI;
        Assert.Equal(120, dir, 6);
        Assert.Equal(0, axis1.StartX * Math.Cos(Math.PI / 6) + axis1.StartY * Math.Sin(Math.PI / 6), 6); // distância à origem na direção x' é zero
    }
}
