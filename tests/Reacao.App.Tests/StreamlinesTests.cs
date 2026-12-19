using Reacao.App.Views.Controls;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Linhas de corrente nos cortes do túnel virtual.</summary>
public sealed class StreamlinesTests
{
    private static (List<(double X, double Y)> P, List<(double X, double Y)> V) Grid(Func<double, double, (double, double)?> field)
    {
        var p = new List<(double X, double Y)>();
        var v = new List<(double X, double Y)>();
        for (var x = 0.25; x < 20; x += 0.5)
        for (var y = 0.25; y < 10; y += 0.5)
            if (field(x, y) is { } u)
            {
                p.Add((x, y));
                v.Add(u);
            }

        return (p, v);
    }

    [Fact]
    public void Uniform_wind_gives_straight_lines_across_from_the_windward_edge()
    {
        var (p, v) = Grid((_, _) => (5.0, 0.0));
        var lines = Streamlines.Trace(p, v, seeds: 10);
        Assert.Equal(10, lines.Count);
        foreach (var line in lines)
        {
            Assert.True(line[0].X < 0.3);
            Assert.True(line[^1].X > 19);
            Assert.All(line, q => Assert.Equal(line[0].Y, q.Y, 9));
        }
    }

    [Fact]
    public void Lines_stop_at_the_building_and_follow_the_flow_direction()
    {
        // Vento em −X (entra pela direita) com um bloco sem amostras em 8 < x < 12, y < 4 (a edificação).
        var (p, v) = Grid((x, y) => x is > 8 and < 12 && y < 4 ? null : (-3.0, 0.0));
        var lines = Streamlines.Trace(p, v, seeds: 10);
        Assert.All(lines, l => Assert.True(l[0].X > 19.5));
        Assert.Contains(lines, l => l[0].Y < 4 && l[^1].X > 11); // parou no bloco
        Assert.Contains(lines, l => l[0].Y > 4.5 && l[^1].X < 1); // passou por cima
    }
}
