using Reacao.Interop.Revit;
using Xunit;

namespace Reacao.Interop.Tests;

public class RevitContourTests
{
    private static double Area(IReadOnlyList<double> loop) =>
        Enumerable.Range(0, loop.Count / 2).Sum(i => (loop[2 * i] * loop[(2 * i + 3) % loop.Count] - loop[(2 * i + 2) % loop.Count] * loop[2 * i + 1]) / 2);

    [Fact]
    public void Shapes_back_to_back_become_one_loop()
    {
        // Dois C de 40 x 100 x 4 mm, com o canto do dorso chanfrado, encostados no dorso.
        List<double> right = [0, 0.004, 0.004, 0, 0.04, 0, 0.04, 0.004, 0.004, 0.004, 0.004, 0.096, 0.04, 0.096, 0.04, 0.1, 0.004, 0.1, 0, 0.096];
        List<double> left = [.. Enumerable.Range(0, 10).Reverse().SelectMany(i => new[] { -right[2 * i], right[2 * i + 1] })];

        var joined = Assert.Single(RevitContour.Join([right, left]));
        Assert.Equal(Area(right) + Area(left), Area(joined), 1e-9);
        Assert.True(Area(right) > 0);
        var shape = RevitContour.IShape(joined);
        Assert.Equal((0.004, 0.008, 0.0), (Math.Round(shape.Flange, 9), Math.Round(shape.Web, 9), Math.Round(shape.Fillet, 4)));
        // À mão: duas mesas de 80 x 4 a 48 mm do eixo, menos o entalhe dos chanfros (16 mm² a 48,67 mm), mais a alma de 8 x 92.
        Assert.Equal(2 * ((80 * 4 * 48.0) - (16 * (50 - (4 / 3.0)))) + (8 * 92 * 92 / 4.0), shape.StrongPlastic * 1e9, 10.0);
        // Seis lados de cada C, sem os dorsos encostados, mais os chanfros.
        Assert.Equal((4 * 36 + 4 * 4 + 4 * 36 + 2 * 92 + 4 * 4 * Math.Sqrt(2)) / 1000, shape.Perimeter, 1e-9);

        // Afastados, continuam dois.
        Assert.Equal(2, RevitContour.Join([right, [.. left.Select((v, i) => i % 2 == 0 ? v - 0.01 : v)]]).Count);
    }

    [Fact]
    public void Fillet_of_an_I_is_where_its_web_starts_to_widen()
    {
        // I de 100 x 100, mesas de 10, alma de 6, com mísula de 8 x 8 mm entre as duas.
        List<double> quarter = [0.05, 0.05, 0.05, 0.04, 0.011, 0.04, 0.003, 0.032];
        List<double> Turn(bool back, int y, int z) => [.. (back ? Enumerable.Range(0, 4).Reverse() : Enumerable.Range(0, 4)).SelectMany(i => new[] { y * quarter[2 * i], z * quarter[(2 * i) + 1] })];
        List<double> loop = [.. Turn(false, -1, 1), .. Turn(true, -1, -1), .. Turn(false, 1, -1), .. Turn(true, 1, 1)];

        var shape = RevitContour.IShape(loop);
        Assert.Equal((0.01, 0.006, 0.008), (Math.Round(shape.Flange, 9), Math.Round(shape.Web, 9), Math.Round(shape.Fillet, 4)));
    }
}
