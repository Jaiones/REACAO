using Reacao.App.ViewModels;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Ferramenta "Linha na laje": a parede sobre laje sem viga desenhada à mão, em vez de só pela proposta das paredes.</summary>
public sealed class SlabLineToolTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public void Two_clicks_on_a_slab_put_a_line_load_on_it_and_the_next_line_starts_at_the_end()
    {
        _s.Vm.Registry.Run("file.new");
        var h = _s.Vm.Session.History;
        var spec = new PlateSpec(0.12, new Material("C25", 28e6, 25, 11.7e6), 0.5);
        h.Execute(PlateEdits.AddPlate([new Vec3(0, 0, 3), new Vec3(5, 0, 3), new Vec3(5, 4, 3), new Vec3(0, 4, 3)], spec));
        var slab = _s.Vm.Session.Document.Plates.Keys.Single();

        Assert.True(_s.Vm.Registry.Run("loads.slabLine"));
        Assert.Equal(ToolMode.SlabLine, _s.Vm.Interaction.Tool);
        var t = _s.Vm.Tools;
        t.Options.SlabLineLoad = -6.5;
        var plane = WorkPlane.Horizontal(0); // clique na planta de baixo: a linha vai para a cota da laje

        Assert.True(t.Point(new Vec3(1, 1, 0), plane));
        Assert.True(t.Point(new Vec3(4, 1, 0), plane));
        Assert.True(t.Point(new Vec3(4, 3, 0), plane)); // segue do fim da anterior
        Assert.False(t.Point(new Vec3(8, 3, 0), plane)); // ponta fora da laje
        Assert.Equal(_s.L["tool.slabline.none"], t.Message);

        var lines = _s.Vm.Session.Document.LoadCases.SelectMany(c => c.Loads).OfType<PlateLineLoad>().ToList();
        Assert.Equal(2, lines.Count);
        Assert.All(lines, l => Assert.Equal((slab, -6.5, 3.0), (l.Plate, l.Value, l.Start.Z)));
        Assert.Equal(new Vector3(4, 1, 3), lines[1].Start);
        Assert.Equal("edit.addPlateLineLoad", h.UndoCommand?.NameKey);
        h.Undo();
        Assert.Single(_s.Vm.Session.Document.LoadCases.SelectMany(c => c.Loads).OfType<PlateLineLoad>());
    }
}
