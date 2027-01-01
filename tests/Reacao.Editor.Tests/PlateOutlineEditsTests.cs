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
    public void A_corner_is_added_in_the_middle_of_a_side_and_removed_again()
    {
        var h = WithSlab();
        var five = PlateEdits.WithCornerAfter(h.Current, 1, 1)!;
        Assert.Equal(new Vec3(4, 2, 3), five[2]); // meio do lado do canto 2 ao 3
        Assert.True(h.Execute(PlateEdits.SetOutline(1, five)));
        Assert.Equal(5, h.Current.Plates[1].Outline.Count);

        // O canto novo vai para fora e a laje vira um L ao contrário (pentágono); tirar volta ao quadrado.
        var moved = h.Current.Plates[1].Outline.Select(v => new Vec3(v.X, v.Y, v.Z)).ToList();
        moved[2] = new Vec3(6, 2, 3);
        Assert.True(h.Execute(PlateEdits.SetOutline(1, moved)));
        Assert.Equal(new Vector3(6, 2, 3), h.Current.Plates[1].Outline[2]);
        Assert.True(h.Execute(PlateEdits.SetOutline(1, PlateEdits.WithoutCorner(h.Current, 1, 2)!)));
        Assert.Equal(Square.Select(v => new Vector3(v.X, v.Y, v.Z)), h.Current.Plates[1].Outline);

        // O último canto liga ao primeiro; triângulo não perde canto; índice fora não faz nada.
        Assert.Equal(new Vec3(0, 2, 3), PlateEdits.WithCornerAfter(h.Current, 1, 3)![4]);
        Assert.Null(PlateEdits.WithCornerAfter(h.Current, 1, 4));
        Assert.True(h.Execute(PlateEdits.SetOutline(1, PlateEdits.WithoutCorner(h.Current, 1, 3)!)));
        Assert.Null(PlateEdits.WithoutCorner(h.Current, 1, 0));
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
