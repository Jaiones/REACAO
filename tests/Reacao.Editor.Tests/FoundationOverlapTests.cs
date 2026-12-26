using Reacao.Core.Model;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

// Sobreposição em planta das fundações gravadas (achado do teste do "Gerar sapatas", 26/12).
public sealed class FoundationOverlapTests
{
    private static StructuralModel Two(double distance, double rotation = 0)
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, distance, 0, 0);
        m.Foundations =
        [
            new Foundation(1, FoundationKind.Footing, [new FoundationColumn(1, 0.3, 0.3)], 2.0, 1.5, 0.5, 0.05, 25_000),
            new Foundation(2, FoundationKind.Footing, [new FoundationColumn(2, 0.3, 0.3)], 2.0, 1.5, 0.5, 0.05, 25_000) { Rotation = rotation },
        ];
        return m;
    }

    [Theory]
    [InlineData(1.93, 0, 0.07)]           // lados a (2,0 m) alinhados: 2,0 − 1,93 = 7 cm
    [InlineData(2.0, 0, 0)]               // encostadas: não conta
    [InlineData(1.70, Math.PI / 2, 0.05)] // a segunda girada 90°: meia largura 0,75 + meia a 1,0 = 1,75 − 1,70
    public void Footings_that_invade_each_other_in_plan_are_reported(double distance, double rotation, double depth)
    {
        var overlaps = FoundationChecks.Overlaps(Two(distance, rotation));
        if (depth == 0)
        {
            Assert.Empty(overlaps);
            return;
        }

        var o = Assert.Single(overlaps);
        Assert.Equal((1, 2), (o.A, o.B));
        Assert.Equal(depth, o.Depth, 9);
    }
}
