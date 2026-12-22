using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Wind;

/// <summary>
/// Força de atrito (6.1.5 da ABNT NBR 6123:2023, p. 30): galpão de 40 × 10 m e 6 m de altura, cobertura plana. Vento a 0°:
/// ℓ2 = 40, ℓ1 = 10, ℓ2/h = 6,7 &gt; 4, então Ft = Cf·q·ℓ1·(ℓ2 − 4h) na cobertura, além de 4h = 24 m do barlavento.
/// Cobertura e paredes laterais divididas em x = 24 m.
/// </summary>
public class WindFrictionTests
{
    private static Vector3 P(double x, double y, double z) => new(x, y, z);

    private static StructuralModel Long()
    {
        var m = new StructuralModel();
        m.SetLoadPanel(new LoadPanel(1, [P(0, 0, 0), P(24, 0, 0), P(24, 0, 6), P(0, 0, 6)]));
        m.SetLoadPanel(new LoadPanel(2, [P(24, 0, 0), P(40, 0, 0), P(40, 0, 6), P(24, 0, 6)]));
        m.SetLoadPanel(new LoadPanel(3, [P(40, 10, 0), P(24, 10, 0), P(24, 10, 6), P(40, 10, 6)]));
        m.SetLoadPanel(new LoadPanel(4, [P(24, 10, 0), P(0, 10, 0), P(0, 10, 6), P(24, 10, 6)]));
        m.SetLoadPanel(new LoadPanel(5, [P(0, 10, 0), P(0, 0, 0), P(0, 0, 6), P(0, 10, 6)]));
        m.SetLoadPanel(new LoadPanel(6, [P(40, 0, 0), P(40, 10, 0), P(40, 10, 6), P(40, 0, 6)]));
        m.SetLoadPanel(new LoadPanel(7, [P(0, 0, 6), P(24, 0, 6), P(24, 10, 6), P(0, 10, 6)]));
        m.SetLoadPanel(new LoadPanel(8, [P(24, 0, 6), P(40, 0, 6), P(40, 10, 6), P(24, 10, 6)]));
        return m;
    }

    private static WindGeneration Run(double direction, double friction) =>
        WindCaseGenerator.Generate(Long(), Nbr6123.Edition2023, 30, 1, TerrainCategory.III, null, 3, [0.0], [direction], friction: friction);

    private static PanelLoad? Drag(WindGeneration g, int panel) =>
        g.Cases.Single().Case.PanelLoads.SingleOrDefault(l => l.Panel == panel && l.Direction != LoadDirection.LocalZ);

    [Fact]
    public void FrictionBeyondFourHeightsAlongTheWind()
    {
        var g = Run(0, 0.02);
        var roof = Drag(g, 8)!;
        Assert.Equal(LoadDirection.GlobalX, roof.Direction);
        Assert.Equal(0.02 * g.DynamicPressure, roof.Value, 9); // Cf·q no topo, sobre ℓ1·(ℓ2 − 4h)
        Assert.True(Drag(g, 2)!.Value > 0 && Drag(g, 3)!.Value > 0);
        Assert.True(Drag(g, 2)!.Value < roof.Value); // q(z) na parede fica abaixo do q do topo
        foreach (var none in new[] { 1, 4, 5, 6, 7 }) Assert.Null(Drag(g, none));
        Assert.Contains(g.Warnings, w => w.Contains("atrito (6.1.5)"));

        // Vento a 180°: o barlavento é x = 40; do pano de x = 0 a 24 só os 16 m até x = 16 ficam além de 24 m, no sentido −X.
        // A média na área é por pontos de integração: o degrau dá erro de alguns por cento.
        var back = Run(180, 0.02);
        Assert.Equal(-0.02 * back.DynamicPressure * 16 / 24, Drag(back, 7)!.Value, 0.03 * 0.02 * back.DynamicPressure);
        Assert.Null(Drag(back, 8));
    }

    [Fact]
    public void ShortDepthAndZeroCoefficientHaveNoFriction()
    {
        Assert.All(Enumerable.Range(1, 8), p => Assert.Null(Drag(Run(90, 0.04), p)));
        Assert.All(Enumerable.Range(1, 8), p => Assert.Null(Drag(Run(0, 0), p)));
    }
}
