using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>Ferramenta Parede (7.1d, ADR 0241): placa de papel parede num plano vertical, a partir da linha de base.</summary>
public sealed class WallEditsTests
{
    private static PlateSpec Wall(double size = 1) => new(0.15, SampleModels.Concrete, size);

    [Fact]
    public void Base_line_and_height_give_a_vertical_wall_plate_tied_to_the_frame()
    {
        var h = PlateEditsTests.Bay();
        PlateReport? report = null;
        // Base de (0,0,0) a (4; 0; 0,5): a cota do fim é ignorada, a parede sobe 3 m da cota do início.
        Assert.True(h.Execute(PlateEdits.AddWall(new Vec3(0, 0, 0), new Vec3(4, 0, 0.5), 3, Wall(), r => report = r)));

        var plate = Assert.Single(h.Current.Plates.Values);
        Assert.Equal(PlateKind.Wall, plate.Kind);
        Assert.Equal(new Vector3[] { new(0, 0, 0), new(4, 0, 0), new(4, 0, 3), new(0, 0, 3) }, plate.Outline);
        Assert.Equal(0.15, plate.Thickness);
        Assert.True(Plate.IsVertical(plate.Outline));
        // 4 m × 3 m com elementos de 1 m: 12 quadriláteros, ligada aos pilares 1 e 2 e à viga 11.
        Assert.Equal(12, report!.Shells);
        Assert.True(report.Connected);
        Assert.Equal("edit.addWall", h.UndoCommand!.NameKey);
    }

    [Theory]
    [InlineData(0, 0, 3, "wall.error.length")] // base vertical: sem comprimento em planta
    [InlineData(4, 0, 0, "wall.error.height")]
    public void Wall_without_length_in_plan_or_height_is_refused(double x, double z, double height, string key)
    {
        var end = new Vec3(x, 0, z);
        Assert.Equal(key, PlateEdits.WallProblem(new Vec3(0, 0, 0), end, height, Wall()));
        Assert.Null(PlateEdits.WallProblem(new Vec3(0, 0, 0), new Vec3(4, 4, 0), 3, Wall())); // diagonal em planta serve
    }
}
