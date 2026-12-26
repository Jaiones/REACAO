using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Wind;

/// <summary>
/// Excentricidade das forças de arrasto (6.1.4 da ABNT NBR 6123:2023, p. 29): edificação de 20 × 10 × 6 m, vento a 0° (+X)
/// batendo na face de 10 m: e = 0,075·10 = 0,75 m (0,15·10 = 1,5 m com vizinhos). As fachadas de barlavento e sotavento
/// estão em 10 faixas de 1 m. Com carga uniforme por faixa, a média da pressão linear daria e·(1 − 1/N²) = 0,99·e; o
/// gerador reescala a parcela da excentricidade em cada face para a resultante cair exatamente em e.
/// </summary>
public class WindEccentricityTests
{
    private static Vector3 P(double x, double y, double z) => new(x, y, z);

    private static StructuralModel Box(int strips)
    {
        var m = new StructuralModel();
        var id = 1;
        var w = 10.0 / strips;
        for (var i = 0; i < strips; i++)
        {
            var (y0, y1) = (i * w, (i + 1) * w);
            m.SetLoadPanel(new LoadPanel(id++, [P(0, y1, 0), P(0, y0, 0), P(0, y0, 6), P(0, y1, 6)]));
            m.SetLoadPanel(new LoadPanel(id++, [P(20, y0, 0), P(20, y1, 0), P(20, y1, 6), P(20, y0, 6)]));
        }
        m.SetLoadPanel(new LoadPanel(100, [P(0, 0, 0), P(20, 0, 0), P(20, 0, 6), P(0, 0, 6)]));
        m.SetLoadPanel(new LoadPanel(101, [P(20, 10, 0), P(0, 10, 0), P(0, 10, 6), P(20, 10, 6)]));
        m.SetLoadPanel(new LoadPanel(102, [P(0, 0, 6), P(20, 0, 6), P(20, 10, 6), P(0, 10, 6)]));
        return m;
    }

    private static WindGeneration Run(StructuralModel m, bool eccentric, IReadOnlyList<WindNeighbor>? neighbors = null) =>
        WindCaseGenerator.Generate(m, Nbr6123.Edition2023, 30, 1, TerrainCategory.III, null, 3, [0.0], [0], neighbors: neighbors, eccentric: eccentric);

    // Força em X das fachadas x = 0 e x = 20 e o deslocamento dela em Y a partir do centro (y = 5).
    private static (double Force, double Offset) Thrust(StructuralModel m, LoadCase load)
    {
        var (f, mz) = (0.0, 0.0);
        foreach (var l in load.PanelLoads.Where(l => l.Panel < 100))
        {
            var outline = m.FindLoadPanel(l.Panel)!.Outline;
            var fx = PlaneGeometry.Normal(outline).X * l.Value * PlaneGeometry.Area(outline);
            (f, mz) = (f + fx, mz + fx * (outline.Average(p => p.Y) - 5));
        }
        return (f, mz / f);
    }

    [Fact]
    public void ResultantShiftsBothWaysAndKeepsItsValue()
    {
        var m = Box(10);
        var centered = Thrust(m, Run(m, false).Cases.Single().Case);
        Assert.Equal(0, centered.Offset, 9);
        var g = Run(m, true);
        Assert.Equal(2, g.Cases.Count);
        var plus = Thrust(m, g.Cases[0].Case);
        var minus = Thrust(m, g.Cases[1].Case);
        Assert.Equal(centered.Force, plus.Force, 1e-4); // a média por pontos de integração deixa ~1e-7
        Assert.Equal(centered.Force, minus.Force, 1e-4);
        Assert.Equal(0.75, plus.Offset, 1e-5);
        Assert.Equal(-0.75, minus.Offset, 1e-5);
        Assert.DoesNotContain(g.Warnings, w => w.Contains("excentricidade obtida"));

        var near = Run(m, true, [new WindNeighbor(new Vector3(0, 1, 0), 8, 10)]);
        Assert.Equal(1.5, Thrust(m, near.Cases[0].Case).Offset, 1e-5);
    }

    [Fact]
    public void SinglePanelFacadeWarns()
    {
        var g = Run(Box(1), true);
        Assert.Contains(g.Warnings, w => w.Contains("excentricidade obtida é 0 m"));
    }
}
