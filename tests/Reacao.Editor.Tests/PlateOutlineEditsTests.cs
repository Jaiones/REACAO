using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>Edição do contorno e do papel da placa (7.1d, ADR 0241).</summary>
public sealed class PlateOutlineEditsTests
{
    private static readonly Vec3[] Square = [new(0, 0, 3), new(4, 0, 3), new(4, 4, 3), new(0, 4, 3)];

    private static DocumentHistory WithSlab()
    {
        var h = new DocumentHistory(new ModelDocument());
        Assert.True(h.Execute(PlateEdits.AddPlate(Square, new PlateSpec(0.12, SampleModels.Concrete, 1))));
        return h;
    }

    [Fact]
    public void Moving_a_corner_in_the_plane_changes_the_outline_in_one_step()
    {
        var h = WithSlab();
        Vec3[] bigger = [new(0, 0, 3), new(6, 0, 3), new(4, 4, 3), new(0, 4, 3)];
        Assert.Null(PlateEdits.OutlineProblem(h.Current, 1, bigger));
        Assert.True(h.Execute(PlateEdits.SetOutline(1, bigger)));
        Assert.Equal(new Vector3(6, 0, 3), h.Current.Plates[1].Outline[1]);
        Assert.Equal("edit.plateOutline", h.UndoCommand!.NameKey);
        h.Undo();
        Assert.Equal(new Vector3(4, 0, 3), h.Current.Plates[1].Outline[1]);
    }

    [Fact]
    public void Corner_out_of_the_plane_is_refused_and_changes_nothing()
    {
        var h = WithSlab();
        Vec3[] warped = [new(0, 0, 3), new(4, 0, 3.5), new(4, 4, 3), new(0, 4, 3)];
        Assert.NotNull(PlateEdits.OutlineProblem(h.Current, 1, warped));
        Assert.False(h.Execute(PlateEdits.SetOutline(1, warped)));
    }

    [Fact]
    public void Only_a_vertical_plate_can_become_a_wall()
    {
        var h = WithSlab();
        Assert.False(h.Execute(PlateEdits.SetKind([1], PlateKind.Wall))); // laje horizontal continua laje

        Vec3[] upright = [new(0, 0, 0), new(4, 0, 0), new(4, 0, 3), new(0, 0, 3)];
        Assert.True(h.Execute(PlateEdits.SetOutline(1, upright)));
        Assert.True(h.Execute(PlateEdits.SetKind([1], PlateKind.Wall)));
        Assert.Equal(PlateKind.Wall, h.Current.Plates[1].Kind);
        // Parede não volta a ser horizontal pelo contorno.
        Assert.NotNull(PlateEdits.OutlineProblem(h.Current, 1, Square));
    }
}
