using Reacao.Interop.Revit;
using Xunit;

namespace Reacao.Interop.Tests;

public class RevitZoneLabelsTests
{
    [Fact]
    public void Far_zones_keep_the_label_right_below() =>
        Assert.Equal([(0, 0), (40, 0), (90, 0)], RevitZoneLabels.Place([0, 40, 90], [28, 28, 28]));

    [Theory]
    [InlineData(new[] { 0.0, 5.0, 10.0 })]
    [InlineData(new[] { 0.0, 4.0, 30.0, 34.0, 60.0, 64.0 })]
    [InlineData(new[] { 0.0, 12.0, 15.0, 40.0, 43.0, 46.0, 80.0, 83.0, 110.0, 112.0, 115.0, 140.0 })]
    public void No_label_or_leader_crosses_the_neighbour(double[] centers)
    {
        const double Text = 23, Tall = 4.8;
        var labels = RevitZoneLabels.Place(centers, [.. centers.Select(_ => Text)]);

        Assert.All(labels.Zip(centers), l => Assert.InRange(Math.Abs(l.First.At - l.Second), 0, 30));
        for (var i = 0; i < centers.Length; i++)
        {
            var end = RevitZoneLabels.First + labels[i].Row * RevitZoneLabels.Line - Tall / 2;
            for (var j = 0; j < centers.Length; j++)
            {
                if (i == j)
                    continue;
                var y = RevitZoneLabels.First + labels[j].Row * RevitZoneLabels.Line;
                var shorter = Math.Min(end, y - Tall / 2);
                double On(int k) => centers[k] + (labels[k].At - centers[k]) * shorter / (RevitZoneLabels.First + labels[k].Row * RevitZoneLabels.Line - Tall / 2);
                Assert.True((centers[j] - centers[i]) * (On(j) - On(i)) > 0);
                Assert.False(labels[i].Row == labels[j].Row && Math.Abs(labels[i].At - labels[j].At) < Text);
                // A chamada de i, ponto a ponto, fora do texto de j.
                for (var t = 0.0; t < 1; t += 0.01)
                    Assert.False(Math.Abs(t * end - y) < Tall / 2 && Math.Abs(centers[i] + (labels[i].At - centers[i]) * t - labels[j].At) < Text / 2);
            }
        }
    }
}
