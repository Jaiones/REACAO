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
        var load = g.Cases.First().Case;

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
        var roof = g.Cases.First().Case.PanelLoads.Single(l => l.Panel == 100).Value;
        var rect = Run(Building([(0, 0), (30, 0), (30, 20), (0, 20)])).Cases.Single().Case.PanelLoads.Single(l => l.Panel == 100).Value;
        Assert.Equal(-0.8 * g.DynamicPressure, -Math.Abs(roof), 6);
        Assert.True(Math.Abs(roof) > Math.Abs(rect) + 0.1 * g.DynamicPressure, $"{roof} x {rect}");
        Assert.Contains("planta não retangular", g.Memorial!.ToText());
    }

    /// <summary>
    /// Paredes do vão do U que não olham para o vento: o túnel virtual (Ponte OpenFOAM, entrada a 10H, malha grossa) deu
    /// −0,43 a −0,55 nas faces do pátio contra −0,30 da tabela no retângulo envolvente (malha média, no L: −0,14 a −0,57);
    /// elas levam −0,60 (decisão do João em 01/01/2027; antes, a maior sucção das paredes, −0,77 aqui), e a de barlavento
    /// do vão (fundo, painel 3) fica com C.
    /// </summary>
    [Fact]
    public void ReentrantWallsNotFacingTheWindGetTheTunnelSuction()
    {
        var g = Run(Building(U));
        var main = g.Memorial!.Panels.Where(t => !t.Kind.Contains("alternativo")).ToList();
        var ce = main.ToDictionary(t => t.Panel, t => t.Ce);
        var walls = Enumerable.Range(1, U.Length).ToList();
        Assert.Equal(WindCaseGenerator.ReentrantWallCe, ce[2], 9);
        Assert.Equal(WindCaseGenerator.ReentrantWallCe, ce[4], 9);
        Assert.Equal(-0.6, WindCaseGenerator.ReentrantWallCe);
        Assert.True(ce[3] > 0);
        Assert.Contains("canto reentrante", main.Single(t => t.Panel == 2).Zones);
    }

    /// <summary>
    /// U a 90°: o fundo do vão (painel 3) olha para o vento e as laterais do vão (2 e 4) são paralelas a ele. O caso
    /// alternativo "canto" troca o sinal só nelas, com o Ce de sotavento no fundo e o de barlavento nas laterais (Tabela 6),
    /// porque o túnel virtual deu sucção na face do vão voltada para o vento (U, −0,20) e pressão na paralela junto à
    /// ala (T, +0,16). O retângulo não ganha caso alternativo.
    /// </summary>
    [Fact]
    public void ReentrantCornerGetsAnAlternativeCaseWithTheOtherSign()
    {
        var model = Building(U);
        var g = Run(model);
        Assert.Equal(2, g.Cases.Count);
        var (main, alt) = (g.Cases[0].Case, g.Cases[1].Case);
        Assert.EndsWith(" canto", alt.Name);
        Assert.Equal(main.WindOrigin, alt.WindOrigin);
        double V(LoadCase c, int p) => c.PanelLoads.Single(l => l.Panel == p).Value;
        Assert.True(Force(model, main, 3).Y > 0 && Force(model, alt, 3).Y < 0, "fundo do vão: pressão no principal, sucção no alternativo");
        Assert.True(Force(model, main, 2).X > 0 && Force(model, alt, 2).X < 0, "lateral do vão: sucção no principal, pressão no alternativo");
        foreach (var p in new[] { 1, 5, 6, 7, 8, 100 }) Assert.Equal(V(main, p), V(alt, p), 12);
        var trace = g.Memorial!.Panels.Where(t => t.Kind.Contains("canto reentrante")).ToList();
        Assert.Equal([2, 3, 4], trace.Select(t => t.Panel).Order());
        Assert.All(trace, t => Assert.Contains("túnel virtual", t.Source));
        Assert.Single(Run(Building([(0, 0), (30, 0), (30, 20), (0, 20)])).Cases);
    }

    /// <summary>
    /// Galpão de 15 × 70 m (a/b = 4,67): a tabela das paredes só vai até a/b = 4. O gerador segue com a linha de a/b = 4,
    /// com aviso, e as paredes recebem os mesmos coeficientes do galpão de 15 × 60 m (a/b = 4), pelo mesmo q.
    /// </summary>
    [Fact]
    public void LongPlanUsesTheLastRowOfTheWallTable()
    {
        var g = Run(Building([(0, 0), (70, 0), (70, 15), (0, 15)]));
        Assert.Contains(g.Warnings, w => w.StartsWith("Planta alongada") && w.Contains("a/b = 4,67"));
        var at4 = Run(Building([(0, 0), (60, 0), (60, 15), (0, 15)]));
        var ce = g.Memorial!.Panels.Single(t => t.Panel == 1).Ce;   // barlavento a 90° (vento para +Y)
        Assert.Equal(at4.Memorial!.Panels.Single(t => t.Panel == 1).Ce, ce, 9);
        Assert.DoesNotContain(at4.Warnings, w => w.StartsWith("Planta alongada"));
    }

    [Fact]
    public void RectangleHasNoPlanWarning() =>
        Assert.DoesNotContain(Run(Building([(0, 0), (30, 0), (30, 20), (0, 20)])).Warnings, w => w.StartsWith("Planta não retangular"));
    /// <summary>Duas águas com a/b acima de 2 avisam da água de sotavento (túnel virtual); a/b até 2, não.</summary>
    [Fact]
    public void LongGableShedWarnsAboutTheLeewardSlope()
    {
        static StructuralModel Gable(double a, double theta = 10)
        {
            const double b = 15, h = 6;
            var top = h + b / 2 * Math.Tan(theta * Math.PI / 180);
            var m = new StructuralModel();
            Vector3 P(double x, double y, double z) => new(x, y, z);
            m.SetLoadPanel(new LoadPanel(1, [P(0, 0, 0), P(a, 0, 0), P(a, 0, h), P(0, 0, h)]));
            m.SetLoadPanel(new LoadPanel(2, [P(0, b, 0), P(0, b, h), P(a, b, h), P(a, b, 0)]));
            m.SetLoadPanel(new LoadPanel(3, [P(0, 0, 0), P(0, 0, h), P(0, b / 2, top), P(0, b, h), P(0, b, 0)]));
            m.SetLoadPanel(new LoadPanel(4, [P(a, 0, 0), P(a, b, 0), P(a, b, h), P(a, b / 2, top), P(a, 0, h)]));
            m.SetLoadPanel(new LoadPanel(5, [P(0, 0, h), P(a, 0, h), P(a, b / 2, top), P(0, b / 2, top)]));
            m.SetLoadPanel(new LoadPanel(6, [P(0, b / 2, top), P(a, b / 2, top), P(a, b, h), P(0, b, h)]));
            return m;
        }
        Assert.Contains(Run(Gable(40)).Warnings, w => w.StartsWith("Galpão comprido") && w.Contains("2,67"));
        Assert.DoesNotContain(Run(Gable(30)).Warnings, w => w.StartsWith("Galpão comprido"));

        // Com a/b ≥ 4 (15 × 70 m), vento perpendicular à cumeeira (túnel virtual, decisão do João em 26/12): sotavento −0,60
        // abaixo de 10° e −0,50 a partir de 10°; barlavento −0,50 a partir de 15°. Com a/b = 2,67 (15 × 40 m), a Tabela 7.
        double Ce(StructuralModel m, int panel) => Run(m).Memorial!.Panels.Single(t => t.Direction == 90 && t.Panel == panel).Ce;
        var table10 = Ce(Gable(40), 5);
        Assert.Contains(Run(Gable(70)).Warnings, w => w.StartsWith("Galpão comprido (a/b = 4,67)") && w.Contains("Ce = -0,5"));
        Assert.Equal(-0.50, Ce(Gable(70), 6), 6);
        Assert.Equal(table10, Ce(Gable(70), 5), 6); // barlavento a 10°: a tabela
        Assert.Equal(-0.60, Ce(Gable(70, 5), 6), 6);
        Assert.Equal(-0.50, Ce(Gable(70, 20), 6), 6);
        Assert.Equal(Math.Min(-0.50, Ce(Gable(40, 20), 5)), Ce(Gable(70, 20), 5), 6);
        Assert.True(Ce(Gable(40), 6) > -0.50);
        Assert.Contains("túnel virtual", Run(Gable(70)).Memorial!.Panels.Single(t => t.Direction == 90 && t.Panel == 6).Source);
    }
}
