using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>Tipos de laje no modelo de análise (ADR 0132, item 3; formato 19).</summary>
public class SlabTypeAnalysisTests
{
    private const double A = 8, Ev = 30e6, Nu = 0.3, Q = 10;
    private static readonly Material Concrete = new("concreto", Ev, 0, Ev / (2 * (1 + Nu)));

    private static readonly Vector3[] Square = { new(0, 0, 0), new(A, 0, 0), new(A, A, 0), new(0, A, 0) };

    private static void SimplySupport(StructuralModel analysis)
    {
        foreach (var n in analysis.Nodes.Where(n => n.X < 1e-9 || n.Y < 1e-9 || n.X > A - 1e-9 || n.Y > A - 1e-9))
        {
            var origin = n.X < 1e-9 && n.Y < 1e-9;
            bool alongX = n.Y < 1e-9 || n.Y > A - 1e-9, alongY = n.X < 1e-9 || n.X > A - 1e-9;
            analysis.AddSupport(new Support(n, new[] { origin, origin || (n.X > A - 1e-9 && n.Y < 1e-9), true, alongY, alongX, origin }));
        }
    }

    /// <summary>
    /// Nervurada bidirecional (entre-eixo 0,60, nervura 0,10, altura 0,30, mesa 0,05 m). Seção T de uma nervura, à mão:
    /// centro de gravidade a 0,09318 m do topo, I = 4,4328·10⁻⁴ m⁴, h_eq = ∛(12·I/0,60) = 0,20697 m. Concreto por área:
    /// 0,05 + 0,25·(2·0,10·0,60 − 0,10²)/0,60² = 0,12639 m. Simplesmente apoiada em quadrado de 8 m (h_eq/a ≈ 1/39, para o cortante transversal pesar pouco), a flecha no centro
    /// confere com w = 0,00406·q·a⁴/D, D pela h_eq (ν = 0,3; Timoshenko e Woinowsky-Krieger, Theory of Plates and
    /// Shells, 2ª ed., art. 30, tabela 8), em 1%.
    /// </summary>
    [Fact]
    public void Nervurada_bidirecional_vira_casca_com_espessura_equivalente()
    {
        var model = new StructuralModel();
        var system = new SlabSystem(SlabType.Ribbed) { TwoWay = true, RibSpacing = 0.60, RibWidth = 0.10, TotalHeight = 0.30, Topping = 0.05 };
        model.SetPlate(new Plate(1, Square, 0.30, Concrete, 0.5) { System = system });
        model.AddLoadCase(new LoadCase("q")).Add(new PlatePressure(1, -Q, ShellLoadDirection.GlobalZ));

        var analysis = AnalysisModel.Build(model).Model;
        Assert.All(analysis.Shells, s =>
        {
            Near(0.126389, s.Thickness, relative: 1e-5);
            Near(0.206967, s.BendingThickness!.Value, relative: 1e-5);
        });

        SimplySupport(analysis);
        var r = LinearStaticAnalysis.Run(analysis, analysis.LoadCases[0]);
        var centre = analysis.Nodes.Single(n => Math.Abs(n.X - A / 2) < 1e-9 && Math.Abs(n.Y - A / 2) < 1e-9);
        var h = 0.206967;
        var expected = 0.00406 * Q * Math.Pow(A, 4) / (Ev * h * h * h / (12 * (1 - Nu * Nu)));
        Near(expected, -r.Displacement(centre.Id).Uz, relative: 0.01);
    }

    /// <summary>
    /// Capitel de 2 × 2 m no meio de uma maciça de 0,12 m de 8 × 8 m, com malha de 0,5 m (região maciça de 4 × 4 m): os 16 elementos dentro dele ficam com
    /// 0,25 m, os demais com 0,12 m; o capitel ganha de uma região maciça que o cobre.
    /// </summary>
    [Fact]
    public void Capitel_e_regiao_macica_mudam_a_espessura_dos_elementos()
    {
        Vector3[] Box(double x0, double x1) => new[] { new Vector3(x0, x0, 0), new Vector3(x1, x0, 0), new Vector3(x1, x1, 0), new Vector3(x0, x1, 0) };
        var model = new StructuralModel();
        model.SetPlate(new Plate(1, Square, 0.12, Concrete, 0.5)
        {
            Regions = new[]
            {
                new SlabRegion(SlabRegionKind.Solid, Box(2, 6)) { Thickness = 0.18 },
                new SlabRegion(SlabRegionKind.Drop, Box(3, 5)) { Thickness = 0.25 },
            },
        });

        var built = AnalysisModel.Build(model);
        var shells = built.Model.Shells;
        Assert.Equal(256, shells.Count);
        Assert.Equal(16, shells.Count(s => s.Thickness == 0.25));
        Assert.Equal(64 - 16, shells.Count(s => s.Thickness == 0.18));
        Assert.Equal(256 - 64, shells.Count(s => s.Thickness == 0.12));
        Assert.All(shells, s => Assert.Null(s.BendingThickness));
        Assert.Contains(built.Notes, n => n.Contains("64 elementos"));
    }

    /// <summary>Tipo ainda sem modelo próprio (vigota) e rebaixo: calcula como maciça e avisa nas notas.</summary>
    [Fact]
    public void Tipo_unidirecional_e_rebaixo_ainda_avisam()
    {
        var model = new StructuralModel();
        model.SetPlate(new Plate(1, Square, 0.12, Concrete, 0.5)
        {
            System = new SlabSystem(SlabType.PrecastJoist) { Direction = new Vector3(1, 0, 0), Topping = 0.04, Product = "VT 12" },
            Regions = new[] { new SlabRegion(SlabRegionKind.Recess, Square) { Offset = -0.05 } },
        });

        var built = AnalysisModel.Build(model);
        Assert.All(built.Model.Shells, s => Assert.Equal(0.12, s.Thickness));
        Assert.Contains(built.Notes, n => n.Contains("PrecastJoist") && n.Contains("maciça"));
        Assert.Contains(built.Notes, n => n.Contains("rebaixo"));
    }
}
