using Reacao.Core.Meshing;
using Reacao.Core.Model;

namespace Reacao.Solver.Tests;

/// <summary>
/// Laje em L de 4 x 4 m com recorte de 2 x 2 m e dois nós de viga a 1 mm ou 1 cm da borda (eixos do IFC quase sobre o
/// contorno): o Delaunay não fazia lado de triângulo o trecho de contorno que passa rente ao nó, e a malha parava com
/// "não conseguiu respeitar o contorno". O trecho que falta ganha um ponto no meio até aparecer (Delaunay conforme,
/// Ruppert, "A Delaunay refinement algorithm for quality 2-dimensional mesh generation", J. Algorithms 18, 1995).
/// Referência: área do L (12 m²) e equilíbrio da laje apoiada no contorno sob 5 kN/m² (60 kN).
/// </summary>
public class PolygonMeshBoundaryTests
{
    [Theory]
    [InlineData(0.001, 0.5)]
    [InlineData(0.01, 0.5)]
    [InlineData(0.001, 1.0)]
    public void No_rente_ao_contorno_nao_perde_o_lado(double gap, double size)
    {
        var c = new Material("C25", 25e6, 0, 25e6 / 2.4);
        var outline = new List<Vector3> { new(0, 0, 0), new(4, 0, 0), new(4, 2, 0), new(2, 2, 0), new(2, 4, 0), new(0, 4, 0) };
        var model = new StructuralModel();
        var mesh = PanelMesher.Polygon(model, outline, size, new PanelProperties(0.12, c), through: [new Vector3(1.3, gap, 0), new Vector3(3.1, 2 - gap, 0)]);

        var area = mesh.Shells.Sum(s => 0.5 * Math.Abs(Vector3.Cross(Point(s.Nodes[1]) - Point(s.Nodes[0]), Point(s.Nodes[2]) - Point(s.Nodes[0])).Z));
        Assert.Equal(12, area, 1e-9);
        Assert.Contains(mesh.Nodes, n => Math.Abs(n.X - 1.3) < 1e-9 && Math.Abs(n.Y - gap) < 1e-9);

        foreach (var n in mesh.BoundaryNodes)
        {
            model.AddSupport(new Support(n, [true, true, true, false, false, true]));
        }

        var load = new LoadCase("q");
        foreach (var s in mesh.Shells)
        {
            load.Add(new ShellPressure(s, -5, ShellLoadDirection.GlobalZ));
        }

        model.AddLoadCase(load);
        var result = LinearStaticAnalysis.Run(model, load);
        Assert.Equal(60, model.Supports.Sum(s => result.Reaction(s.Node.Id).Fz), 1e-6);
    }

    private static Vector3 Point(Node n) => new(n.X, n.Y, n.Z);
}
