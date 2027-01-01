using Reacao.Core.Model;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>Mapa de Cp do túnel virtual sobre os panos (cada triângulo com o Cp do ponto mais perto na mesma face).</summary>
public sealed class WindCpMapTests
{
    [Fact]
    public void Each_panel_takes_the_cp_of_its_own_face_and_covers_its_area()
    {
        // Caixa 4 × 2 × 3 m: parede a barlavento (y = 0) e cobertura (z = 3), que se tocam na aresta de cima.
        LoadPanel wall = new(1, [new(0, 0, 0), new(4, 0, 0), new(4, 0, 3), new(0, 0, 3)]);
        LoadPanel roof = new(2, [new(0, 0, 3), new(4, 0, 3), new(4, 2, 3), new(0, 2, 3)]);
        // Pontos na parede: Cp 0,8 à esquerda, 0,6 à direita; na cobertura, −0,9. O da cobertura junto à aresta não
        // pode pintar a parede.
        Vector3[] points = [new(1, 0, 1.5), new(3, 0, 1.5), new(2, 0.05, 3), new(2, 1, 3)];
        double[] cp = [0.8, 0.6, -0.9, -0.9];

        var map = WindCpMap.Build([wall, roof], points, cp, cell: 0.5)!;

        Assert.Equal(ShellMapQuantity.Cp, map.Quantity);
        Assert.Equal((-0.9, 0.8), (map.Min, map.Max));
        var onWall = map.Faces.Where(f => f.ShellId == 1).ToList();
        Assert.All(onWall, f => Assert.Contains(f.Value, new[] { 0.8, 0.6 }));
        Assert.All(map.Faces.Where(f => f.ShellId == 2), f => Assert.Equal(-0.9, f.Value));
        Assert.Contains(onWall, f => f.Value == 0.8 && f.Corners.Average(c => c.X) < 2);
        Assert.Contains(onWall, f => f.Value == 0.6 && f.Corners.Average(c => c.X) > 2);
        // Os triângulos cobrem a área de cada pano (12 m² e 8 m²).
        double Area(MapFace f) => Reacao.Editor.Scene.Vec3.Cross(f.Corners[1] - f.Corners[0], f.Corners[2] - f.Corners[0]).Length / 2;
        Assert.Equal(12, onWall.Sum(Area), 9);
        Assert.Equal(8, map.Faces.Where(f => f.ShellId == 2).Sum(Area), 9);
    }

    /// <summary>
    /// Cobertura em L (40 × 20 m sem o canto de 20 × 10 m, como no teste do túnel): começa num vértice côncavo, que virava
    /// a normal, e o leque do centro pintava o canto que não existe. O mapa cobre só os 600 m² do L, com o Cp da ala.
    /// </summary>
    [Fact]
    public void Concave_panel_is_covered_only_inside_its_outline()
    {
        LoadPanel roof = new(1, [new(20, 10, 6), new(20, 20, 6), new(0, 20, 6), new(0, 0, 6), new(40, 0, 6), new(40, 10, 6)]);
        Vector3[] points = [new(10, 15, 6), new(30, 5, 6), new(19.9, 10.1, 6)];
        double[] cp = [-0.7, -0.4, -0.9];

        var map = WindCpMap.Build([roof], points, cp, cell: 2)!;

        double Area(MapFace f) => Reacao.Editor.Scene.Vec3.Cross(f.Corners[1] - f.Corners[0], f.Corners[2] - f.Corners[0]).Length / 2;
        Assert.Equal(600, map.Faces.Sum(Area), 6);
        Assert.DoesNotContain(map.Faces, f => f.Corners.Average(c => c.X) > 20.001 && f.Corners.Average(c => c.Y) > 10.001);
        Assert.Contains(map.Faces, f => f.Value == -0.4 && f.Corners.Average(c => c.X) > 30);
        Assert.Contains(map.Faces, f => f.Value == -0.7 && f.Corners.Average(c => c.Y) > 15);
    }

    [Fact]
    public void No_points_gives_no_map() =>
        Assert.Null(WindCpMap.Build([new LoadPanel(1, [new(0, 0, 0), new(1, 0, 0), new(1, 0, 1)])], [], []));
}
