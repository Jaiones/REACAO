using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Wind;

/// <summary>
/// Beirais (Nota 1 da Tabela 7 da ABNT NBR 6123:2023, p. 21): na face de baixo do beiral age o Ce da parede
/// correspondente. Galpão de 40 × 20 m, beiral a 6 m, cumeeira a 8 m, com beirais de 1 m nos lados maiores.
/// </summary>
public class WindEaveTests
{
    private static Vector3 P(double x, double y, double z) => new(x, y, z);

    private static StructuralModel Shed(bool eaves)
    {
        var model = new StructuralModel();
        model.SetLoadPanel(new LoadPanel(1, [P(0, 0, 0), P(40, 0, 0), P(40, 0, 6), P(0, 0, 6)]));
        model.SetLoadPanel(new LoadPanel(2, [P(0, 20, 0), P(0, 20, 6), P(40, 20, 6), P(40, 20, 0)]));
        model.SetLoadPanel(new LoadPanel(3, [P(0, 0, 0), P(0, 0, 6), P(0, 10, 8), P(0, 20, 6), P(0, 20, 0)]));
        model.SetLoadPanel(new LoadPanel(4, [P(40, 0, 0), P(40, 20, 0), P(40, 20, 6), P(40, 10, 8), P(40, 0, 6)]));
        model.SetLoadPanel(new LoadPanel(5, [P(0, 0, 6), P(40, 0, 6), P(40, 10, 8), P(0, 10, 8)]));
        model.SetLoadPanel(new LoadPanel(6, [P(0, 10, 8), P(40, 10, 8), P(40, 20, 6), P(0, 20, 6)]));
        if (eaves)
        {
            model.SetLoadPanel(new LoadPanel(7, [P(0, -1, 5.8), P(40, -1, 5.8), P(40, 0, 6), P(0, 0, 6)]));
            model.SetLoadPanel(new LoadPanel(8, [P(0, 20, 6), P(40, 20, 6), P(40, 21, 5.8), P(0, 21, 5.8)]));
        }
        return model;
    }

    private static WindGeneration Run(StructuralModel m) =>
        WindCaseGenerator.Generate(m, Nbr6123.Edition2023, 30, 1, TerrainCategory.III, null, 3, [-0.3], [90]);

    private static double Down(StructuralModel model, LoadCase load, int panel)
    {
        var n = PlaneGeometry.Normal(model.FindLoadPanel(panel)!.Outline);
        return -load.PanelLoads.Single(l => l.Panel == panel).Value * Vector3.Dot(n, n.Z >= 0 ? n : n * -1);
    }

    /// <summary>
    /// Vento a 90° (+Y): beiral de barlavento recebe em cima EFI = −1,1476 e embaixo A = +0,7 (Tabela 6):
    /// q·(−1,1476 − 0,7) para baixo. O de sotavento: GHJ = −0,4 em cima e B = −0,5 embaixo: q·(−0,4 + 0,5).
    /// As dimensões da planta saem das paredes, e os outros panos não mudam.
    /// </summary>
    [Fact]
    public void EaveUndersideTakesWallCoefficient()
    {
        var with = Shed(true);
        var g = Run(with);
        var load = g.Cases.Single().Case;
        var q = g.DynamicPressure;
        Assert.Equal((-1.1476 - 0.7) * q, Down(with, load, 7), 4);
        Assert.Equal((-0.4 + 0.5) * q, Down(with, load, 8), 4);
        var plain = Shed(false);
        var reference = Run(plain).Cases.Single().Case;
        foreach (var panel in new[] { 1, 2, 3, 5, 6 })
            Assert.Equal(reference.PanelLoads.Single(l => l.Panel == panel).Value, load.PanelLoads.Single(l => l.Panel == panel).Value, 9);
        Assert.Contains(g.Warnings, w => w.StartsWith("Beiral"));
    }
}
