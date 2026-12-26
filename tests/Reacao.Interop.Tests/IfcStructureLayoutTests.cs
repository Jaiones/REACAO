using Reacao.Interop.Ifc;
using Xunit;

namespace Reacao.Interop.Tests;

/// <summary>
/// Lançamento inicial de pilares e vigas pelos eixos das paredes (pedido do coordenador, 25/12). Geometria pura, conferida
/// à mão: não há fonte de livro, porque não é cálculo de engenharia (nada é dimensionado).
/// </summary>
public class IfcStructureLayoutTests
{
    [Fact]
    public void Sample_walls_give_their_axes_without_the_door()
    {
        var plan = IfcPlanCut.Read(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Amostras", "arquitetura-2-pavimentos.ifc")));
        Assert.NotEmpty(plan.Walls);
        Assert.All(plan.Walls, w => Assert.Equal(0.2, w.Thickness, 6));
        // A parede do térreo tem 4 m de perfil; a porta não encurta o eixo.
        Assert.Contains(plan.Walls, w => Math.Abs(w.Length - 4.0) < 1e-6);
        Assert.All(plan.Walls, w => Assert.Contains(plan.Lines, l => l.Layer == IfcPlan.Layer(w.Storey, IfcPlan.AxesLayer)));
    }

    /// <summary>
    /// Sala 6 × 4 m com parede no meio (paredes de 20 cm que param na face das outras) no térreo, e uma parede reta de 12 m
    /// no último pavimento: pilares nos cantos e no encontro em T, vão de 12 m dividido em três, topo no pavimento de cima
    /// ou 3 m acima do último.
    /// </summary>
    [Fact]
    public void Columns_go_on_corners_junctions_and_long_spans()
    {
        var ground = new[] { (0.0, 0.0, 6.0, 0.0), (0, 4, 6, 4), (0, 0.1, 0, 3.9), (6, 0.1, 6, 3.9), (3, 0.1, 3, 3.9) }
            .Select(w => new IfcPlanWall("Térreo", null, w.Item1, w.Item2, w.Item3, w.Item4, 0.2));
        var plan = new IfcPlan([new IfcPlanStorey("Térreo", 0), new IfcPlanStorey("Pavimento 1", 3)], [], [])
        {
            Walls = [.. ground, new IfcPlanWall("Pavimento 1", null, 0, 0, 12, 0, 0.15)],
        };

        var layout = IfcStructureLayout.Propose(plan);

        var below = layout.Columns.Where(c => c.Storey == "Térreo").Select(c => (Math.Round(c.X, 6), Math.Round(c.Y, 6))).Order().ToList();
        Assert.Equal([(0, 0), (0, 4), (3, 0), (3, 4), (6, 0), (6, 4)], below);
        Assert.All(layout.Columns.Where(c => c.Storey == "Térreo"), c => Assert.Equal((0.0, 3.0), (c.Bottom, c.Top)));
        Assert.Equal(7, layout.Beams.Count(b => b.Storey == "Térreo"));
        Assert.All(layout.Beams.Where(b => b.Storey == "Térreo"), b => Assert.InRange(double.Hypot(b.X2 - b.X1, b.Y2 - b.Y1), 3.0 - 1e-9, 4.0 + 1e-9));

        var top = layout.Columns.Where(c => c.Storey == "Pavimento 1").OrderBy(c => c.X).ToList();
        Assert.Equal([0, 4, 8, 12], top.Select(c => Math.Round(c.X, 6)));
        Assert.All(top, c => Assert.Equal((3.0, 6.0), (c.Bottom, c.Top)));
        Assert.Equal(3, layout.Beams.Count(b => b.Storey == "Pavimento 1"));

        Assert.Empty(IfcStructureLayout.Propose(plan, storeys: ["Outro"]).Columns);
    }
}
