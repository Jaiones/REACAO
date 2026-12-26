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
        var (flange, web) = RevitContour.Thickness(joined);
        Assert.Equal((0.004, 0.008), (Math.Round(flange, 9), Math.Round(web, 9)));

        // Afastados, continuam dois.
        Assert.Equal(2, RevitContour.Join([right, [.. left.Select((v, i) => i % 2 == 0 ? v - 0.01 : v)]]).Count);
    }
}
