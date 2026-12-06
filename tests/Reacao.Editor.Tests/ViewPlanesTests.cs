using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>Planos das vistas criadas por pontos (ADR 0038). Geometria pura, sem número de engenharia.</summary>
public sealed class ViewPlanesTests
{
    [Fact]
    public void Section_by_two_points_is_the_vertical_plane_through_the_line()
    {
        var p = ViewPlanes.Vertical(new Vec3(0, 0, 3), new Vec3(4, 3, 9))!;
        Assert.Equal((0.8, 0.6, 0.0), (p.AxisA.X, p.AxisA.Y, p.AxisA.Z));
        Assert.Equal(Vec3.UnitZ, p.AxisB);
        Assert.Equal(0, Vec3.Dot(p.Normal, new Vec3(4, 3, 0)), 12); // a linha do corte fica no plano
        Assert.Null(ViewPlanes.Vertical(new Vec3(1, 2, 0), new Vec3(1, 2, 5))); // mesmo ponto em planta
    }

    [Fact]
    public void Plane_by_three_points_follows_a_roof_slope_and_rejects_aligned_points()
    {
        // Água do telhado: beiral em z = 6 ao longo de Y e cumeeira em x = 10, z = 7,8.
        var p = ViewPlanes.Through(new Vec3(0, 0, 6), new Vec3(0, 18, 6), new Vec3(10, 0, 7.8))!;
        Assert.Equal(Vec3.UnitY, p.AxisA);
        foreach (var q in new[] { new Vec3(5, 9, 6.9), new Vec3(10, 18, 7.8) })
            Assert.Equal(0, Vec3.Dot(q - p.Origin, p.Normal), 9);
        Assert.Null(ViewPlanes.Through(new Vec3(0, 0, 0), new Vec3(1, 1, 1), new Vec3(2, 2, 2)));
    }
}
