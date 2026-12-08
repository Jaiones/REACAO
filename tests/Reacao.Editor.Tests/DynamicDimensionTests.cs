using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>Cota dinâmica (tela de 08/12, item 1): comprimento digitado na direção do cursor, como no CYPE 3D.</summary>
public sealed class DynamicDimensionTests
{
    private static readonly WorkPlane Plan = WorkPlane.Horizontal(3);

    [Fact]
    public void A_single_number_is_the_length_toward_the_cursor()
    {
        var from = new Vec3(1, 1, 3);
        var p = CoordinateInput.Parse("2,5", Plan, from, new Vec3(1, 4, 3)).Point!.Value;
        Assert.Equal((1, 3.5, 3), (p.X, p.Y, p.Z), (x, y) => Math.Abs(x.Item1 - y.Item1) + Math.Abs(x.Item2 - y.Item2) + Math.Abs(x.Item3 - y.Item3) < 1e-12);

        // Na vertical (pilar a partir do nó), também.
        var up = CoordinateInput.Parse("0.859", Plan, from, new Vec3(1, 1, 7)).Point!.Value;
        Assert.Equal(3.859, up.Z, 12);

        // Cursor em cima do ponto: sem direção. Sem cursor, "1,5" segue sendo o ponto (1; 5) no plano.
        Assert.Equal("coord.error.direction", CoordinateInput.Parse("2", Plan, from, from).ErrorKey);
        Assert.Equal(5, CoordinateInput.Parse("1,5", Plan, from).Point!.Value.Y, 12);
        // Com separador ou @, a regra antiga vale mesmo com cursor.
        Assert.Equal(4, CoordinateInput.Parse("@0;3", Plan, from, new Vec3(9, 9, 3)).Point!.Value.Y, 12);
    }

    [Fact]
    public void Measure_gives_length_and_angle_in_the_plane_or_against_it()
    {
        var (len, ang) = CoordinateInput.Measure(new Vec3(0, 0, 3), new Vec3(3, 3, 3), Plan);
        Assert.Equal(Math.Sqrt(18), len, 12);
        Assert.Equal(45, ang, 9);
        Assert.Equal(90, CoordinateInput.Measure(new Vec3(0, 0, 3), new Vec3(0, 0, 4), Plan).Angle, 9);
    }
}
