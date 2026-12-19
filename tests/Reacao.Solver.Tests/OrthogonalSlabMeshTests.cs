using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Laje-objeto de contorno ortogonal e com aberturas retangulares malhada com quadriláteros no modelo de análise
/// (roteiro v0.7, item 7.1a; ADR 00195). Antes saía em triângulos.
/// </summary>
public class OrthogonalSlabMeshTests
{
    private const double T = 0.1, Ev = 30e6, Nu = 0.3, Q = 10;
    private static readonly Material Isotropic = new("isotrópico", Ev, 0, Ev / (2 * (1 + Nu)));

    private static double Area(ShellElement s)
    {
        var p = s.Nodes.Select(n => new Vector3(n.X, n.Y, n.Z)).ToArray();
        var area = 0.0;
        for (var i = 1; i + 1 < p.Length; i++)
        {
            area += Vector3.Cross(p[i] - p[0], p[i + 1] - p[0]).Length / 2;
        }

        return area;
    }

    /// <summary>
    /// Laje quadrada de 4 m simplesmente apoiada lançada com oito vértices (os pontos médios dos lados também): sai em
    /// quadriláteros e a flecha no centro confere com w = 0,00406·q·a⁴/D (ν = 0,3; Timoshenko e Woinowsky-Krieger,
    /// Theory of Plates and Shells, 2ª ed., art. 30, tabela 8) em 1%.
    /// </summary>
    [Fact]
    public void Quadrado_com_vertices_nos_lados_sai_em_quadrilateros_e_confere_com_Navier()
    {
        const double a = 4;
        var model = new StructuralModel();
        var outline = new[]
        {
            new Vector3(0, 0, 0), new Vector3(a / 2, 0, 0), new Vector3(a, 0, 0), new Vector3(a, a / 2, 0),
            new Vector3(a, a, 0), new Vector3(a / 2, a, 0), new Vector3(0, a, 0), new Vector3(0, a / 2, 0),
        };
        model.SetPlate(new Plate(1, outline, T, Isotropic, 0.25));
        model.AddLoadCase(new LoadCase("q")).Add(new PlatePressure(1, -Q, ShellLoadDirection.GlobalZ));

        var analysis = AnalysisModel.Build(model).Model;
        Assert.Equal(256, analysis.Shells.Count);
        Assert.All(analysis.Shells, s => Assert.Equal(4, s.Nodes.Count));
        foreach (var n in analysis.Nodes.Where(n => n.X < 1e-9 || n.Y < 1e-9 || n.X > a - 1e-9 || n.Y > a - 1e-9))
        {
            var origin = n.X < 1e-9 && n.Y < 1e-9;
            bool alongX = n.Y < 1e-9 || n.Y > a - 1e-9, alongY = n.X < 1e-9 || n.X > a - 1e-9;
            analysis.AddSupport(new Support(n, new[] { origin, origin || (n.X > a - 1e-9 && n.Y < 1e-9), true, alongY, alongX, origin }));
        }

        var r = LinearStaticAnalysis.Run(analysis, analysis.LoadCases[0]);
        var centre = analysis.Nodes.Single(n => Math.Abs(n.X - a / 2) < 1e-9 && Math.Abs(n.Y - a / 2) < 1e-9);
        var expected = 0.00406 * Q * Math.Pow(a, 4) / (Ev * T * T * T / (12 * (1 - Nu * Nu)));
        Near(expected, -r.Displacement(centre.Id).Uz, relative: 0.01);
    }

    /// <summary>
    /// Laje em L (6 × 6 m sem o canto de 3 × 3 m) com abertura de 1 × 1,5 m: só quadriláteros, a área da malha é a da
    /// laje menos a abertura (25,5 m²) e, engastada no contorno, a soma das reações verticais é q·área (equilíbrio).
    /// </summary>
    [Fact]
    public void Laje_em_L_com_abertura_sai_em_quadrilateros_e_fecha_o_equilibrio()
    {
        var model = new StructuralModel();
        var outline = new[]
        {
            new Vector3(0, 0, 0), new Vector3(6, 0, 0), new Vector3(6, 3, 0),
            new Vector3(3, 3, 0), new Vector3(3, 6, 0), new Vector3(0, 6, 0),
        };
        var opening = new[] { new Vector3(1, 1, 0), new Vector3(2, 1, 0), new Vector3(2, 2.5, 0), new Vector3(1, 2.5, 0) };
        model.SetPlate(new Plate(1, outline, T, Isotropic, 0.5) { Openings = new[] { opening } });
        model.AddLoadCase(new LoadCase("q")).Add(new PlatePressure(1, -Q, ShellLoadDirection.GlobalZ));

        var analysis = AnalysisModel.Build(model).Model;
        Assert.All(analysis.Shells, s => Assert.Equal(4, s.Nodes.Count));
        const double area = 36 - 9 - 1.5;
        Near(area, analysis.Shells.Sum(Area), relative: 1e-12);

        bool OnOutline(Node n) =>
            n.Y < 1e-9 || n.X < 1e-9 || (n.X > 6 - 1e-9 && n.Y <= 3) || (n.Y > 6 - 1e-9 && n.X <= 3)
            || (Math.Abs(n.Y - 3) < 1e-9 && n.X >= 3) || (Math.Abs(n.X - 3) < 1e-9 && n.Y >= 3);
        foreach (var n in analysis.Nodes.Where(OnOutline))
        {
            analysis.AddSupport(Support.Fixed(n));
        }

        var r = LinearStaticAnalysis.Run(analysis, analysis.LoadCases[0]);
        Near(Q * area, analysis.Supports.Sum(s => r.Reaction(s.Node.Id).Fz), relative: 1e-9);
        Assert.True(r.Equilibrium.IsSatisfied());
    }
}
