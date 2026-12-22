using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>Aberturas na laje pela tela: a laje que contém a abertura recebe o furo, e a malha do cálculo o contorna.</summary>
public sealed class PlateOpeningEditsTests
{
    private static readonly Vec3[] Square = [new(0, 0, 3), new(4, 0, 3), new(4, 4, 3), new(0, 4, 3)];
    private static readonly Vec3[] Hole = [new(1, 1, 3), new(2, 1, 3), new(2, 2, 3), new(1, 2, 3)];

    private static DocumentHistory WithSlab()
    {
        var h = new DocumentHistory(new ModelDocument());
        Assert.True(h.Execute(PlateEdits.AddPlate(Square, new PlateSpec(0.12, SampleModels.Concrete, 0.5))));
        return h;
    }

    [Fact]
    public void Opening_inside_the_slab_is_added_in_one_step_and_the_mesh_goes_around_it()
    {
        var h = WithSlab();
        Assert.Equal((1, null), PlateEdits.OpeningTarget(h.Current, Hole));
        Assert.True(h.Execute(PlateEdits.AddOpening(Hole)));
        Assert.Single(h.Current.Plates[1].Openings!);
        Assert.Equal("edit.addOpening", h.UndoCommand!.NameKey);
        Assert.Empty(h.Current.Plates[1].Validate());

        // Área da malha = 16 − 1 m²: nenhum elemento cobre a abertura.
        var elements = PlateEdits.Mesh(h.Current, 1).Elements;
        var area = elements.Sum(e => PlaneGeometry.Area(e.Select(v => new Vector3(v.X, v.Y, v.Z)).ToList()));
        Assert.Equal(15, area, 6);

        Assert.True(h.Execute(PlateEdits.RemoveOpening(1, 0)));
        Assert.Null(h.Current.Plates[1].Openings);
        h.Undo();
        Assert.Single(h.Current.Plates[1].Openings!);
    }

    [Fact]
    public void Opening_outside_out_of_plane_or_over_another_is_refused()
    {
        var h = WithSlab();
        Vec3[] crossing = [new(3, 1, 3), new(5, 1, 3), new(5, 2, 3), new(3, 2, 3)];
        Vec3[] above = [.. Hole.Select(v => v + new Vec3(0, 0, 1))];
        Assert.Equal("plate.opening.outside", PlateEdits.OpeningTarget(h.Current, crossing).Problem);
        Assert.Equal("plate.opening.outside", PlateEdits.OpeningTarget(h.Current, above).Problem);
        Assert.False(h.Execute(PlateEdits.AddOpening(crossing)));

        Assert.True(h.Execute(PlateEdits.AddOpening(Hole)));
        Vec3[] overlapping = [new(1.5, 1.5, 3), new(3, 1.5, 3), new(3, 3, 3), new(1.5, 3, 3)];
        Assert.Equal("plate.opening.outside", PlateEdits.OpeningTarget(h.Current, overlapping).Problem);
    }
}
