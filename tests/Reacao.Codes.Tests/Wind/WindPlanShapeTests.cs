using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Wind;

/// <summary>
/// Planta em U (contorno ortogonal): a NBR 6123:2023 só traz a planta retangular (Tabela 6), e o gerador aplica os
/// coeficientes do retângulo envolvente (30 × 20 m) a cada parede pelo lado para onde ela olha. A face externa sai do
/// contorno da planta, não do centro: as paredes do vão do U olham para dentro do vão.
/// </summary>
public class WindPlanShapeTests
{
    private static Vector3 P(double x, double y, double z) => new(x, y, z);

    // U de 30 × 20 m, 6 m de altura, vão de 10 × 12 m aberto para −Y; paredes no sentido anti-horário visto de cima.
    private static readonly (double X, double Y)[] U = [(0, 0), (10, 0), (10, 12), (20, 12), (20, 0), (30, 0), (30, 20), (0, 20)];

    private static StructuralModel Building((double X, double Y)[] plan)
    {
        var model = new StructuralModel();
        for (var i = 0; i < plan.Length; i++)
        {
            var (p, q) = (plan[i], plan[(i + 1) % plan.Length]);
            model.SetLoadPanel(new LoadPanel(i + 1, [P(p.X, p.Y, 0), P(q.X, q.Y, 0), P(q.X, q.Y, 6), P(p.X, p.Y, 6)]));
        }
        model.SetLoadPanel(new LoadPanel(100, plan.Select(p => P(p.X, p.Y, 6)).ToList()));
        return model;
    }

    private static WindGeneration Run(StructuralModel m) =>
        WindCaseGenerator.Generate(m, Nbr6123.Edition2023, 30, 1, TerrainCategory.III, null, 3, [0.0], [90]);

    private static Vector3 Force(StructuralModel model, LoadCase load, int panel) =>
        PlaneGeometry.Normal(model.FindLoadPanel(panel)!.Outline) * load.PanelLoads.Single(l => l.Panel == panel).Value;

    [Fact]
    public void ReentrantWallsFaceIntoTheSlot()
    {
        var model = Building(U);
        var g = Run(model);
        var load = g.Cases.Single().Case;

        // Vento para +Y: o fundo do vão (painel 3, y = 12) é de barlavento como a fachada (painel 1): mesma pressão C0.
        Assert.True(Force(model, load, 3).Y > 0);
        Assert.Equal(Force(model, load, 1).Y, Force(model, load, 3).Y, 9);
        // Laterais do vão (x = 10 e x = 20): sucção puxa cada uma para dentro do vão, com a mesma intensidade.
        var (left, right) = (Force(model, load, 2), Force(model, load, 4));
        Assert.True(left.X > 0 && right.X < 0);
        Assert.Equal(left.X, -right.X, 9);
        Assert.Contains(g.Warnings, w => w.StartsWith("Planta não retangular") && w.Contains("túnel virtual"));
    }

    /// <summary>
    /// Cobertura plana do U a 90°: o retângulo envolvente dá −0,8 na metade de barlavento (EFI) e −0,4 na de sotavento
    /// (GHJ), média −0,6 (h/b = 0,3, Tabela 7); o túnel virtual deu −0,82 na cobertura do U. Toda a cobertura leva −0,8.
    /// </summary>
    [Fact]
    public void NonRectangularRoofGetsTheWorstSuction()
    {
        var model = Building(U);
        var g = Run(model);
        var roof = g.Cases.Single().Case.PanelLoads.Single(l => l.Panel == 100).Value;
        var rect = Run(Building([(0, 0), (30, 0), (30, 20), (0, 20)])).Cases.Single().Case.PanelLoads.Single(l => l.Panel == 100).Value;
        Assert.Equal(-0.8 * g.DynamicPressure, -Math.Abs(roof), 6);
        Assert.True(Math.Abs(roof) > Math.Abs(rect) + 0.1 * g.DynamicPressure, $"{roof} x {rect}");
        Assert.Contains("planta não retangular", g.Memorial!.ToText());
    }

    /// <summary>
    /// Paredes do vão do U que não olham para o vento: o túnel virtual (Ponte OpenFOAM, entrada a 10H, malha grossa) deu
    /// −0,43 a −0,55 nas faces do pátio contra −0,30 da tabela no retângulo envolvente; elas levam a maior sucção das
    /// paredes da Tabela 6 nessa direção, e a de barlavento do vão (fundo, painel 3) fica com C.
    /// </summary>
    [Fact]
    public void ReentrantWallsNotFacingTheWindGetTheWorstWallSuction()
    {
        var g = Run(Building(U));
        var ce = g.Memorial!.Panels.ToDictionary(t => t.Panel, t => t.Ce);
        var walls = Enumerable.Range(1, U.Length).ToList();
        var worst = walls.Min(i => ce[i]);
        Assert.Equal(worst, ce[2], 9);
        Assert.Equal(worst, ce[4], 9);
        Assert.True(ce[8] > worst + 0.05, $"lateral externa {ce[8]} x {worst}"); // x = 0, fora do vão: zonas da tabela
        Assert.True(ce[3] > 0);
        Assert.Contains("canto reentrante", g.Memorial!.Panels.Single(t => t.Panel == 2).Zones);
    }

    [Fact]
    public void RectangleHasNoPlanWarning() =>
        Assert.DoesNotContain(Run(Building([(0, 0), (30, 0), (30, 20), (0, 20)])).Warnings, w => w.StartsWith("Planta não retangular"));
}
