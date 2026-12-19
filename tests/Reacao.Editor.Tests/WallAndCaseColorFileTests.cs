using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>Formato 17 (ADR 0241) no editor: parede e cor do caso atravessam o documento.</summary>
public sealed class WallAndCaseColorFileTests
{
    [Fact]
    public void Wall_kind_and_case_color_cross_the_document()
    {
        var m = new StructuralModel();
        m.SetPlate(new Plate(1, [new(0, 0, 0), new(4, 0, 0), new(4, 0, 3), new(0, 0, 3)], 0.15, new Material("C30", 30e6, 0.2, 25), 0.5)
        {
            Kind = PlateKind.Wall,
        });
        m.AddLoadCase(new LoadCase("Vento") { Color = "#FF8800" });

        var doc = ModelBridge.FromModel(m);
        Assert.Equal("#FF8800", doc.LoadCases[0].Color);

        var back = ModelBridge.ToModel(doc);
        Assert.Equal(PlateKind.Wall, back.FindPlate(1)!.Kind);
        Assert.Equal("#FF8800", back.LoadCases[0].Color);
    }

    [Fact]
    public void Changing_thickness_keeps_wall_kind_and_slab_system()
    {
        var m = new StructuralModel();
        m.SetPlate(new Plate(1, [new(0, 0, 3), new(4, 0, 3), new(4, 4, 3), new(0, 4, 3)], 0.3, new Material("C30", 30e6, 0.2, 25), 0.5)
        {
            System = new SlabSystem(SlabType.Lattice) { TwoWay = true, Topping = 0.04, Product = "TR8644" },
        });
        var doc = PlateEdits.SetPlates([1], thickness: 0.25).Apply(ModelBridge.FromModel(m));
        Assert.Equal((0.25, SlabType.Lattice), (doc.Plates[1].Thickness, doc.Plates[1].System!.Type));
    }
}
