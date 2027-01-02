using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Wind;

/// <summary>
/// Coberturas isoladas (7.2 da ABNT NBR 6123:2023, Tabelas 24 e 25, p. 49–51) no gerador de casos: panos de cobertura
/// sem paredes, 20 m em X por 10 m em Y, sobre pilares que nascem em z = 0. Coeficiente positivo empurra a face de cima
/// para baixo; o pano recebe a média do coeficiente na sua área.
/// </summary>
public class IsolatedRoofTests
{
    private static Vector3 P(double x, double y, double z) => new(x, y, z);

    private static StructuralModel Canopy(params LoadPanel[] panels)
    {
        var model = new StructuralModel();
        model.AddNode(1, 0, 0, 0);
        model.AddNode(2, 20, 10, 0);
        foreach (var p in panels) model.SetLoadPanel(p);
        return model;
    }

    private static WindGeneration Run(StructuralModel model, params double[] directions) =>
        WindCaseGenerator.Generate(model, Nbr6123.Edition2023, 30, 1, TerrainCategory.III, null, 3, [0.0], directions);

    // Componente para baixo da pressão no pano, em kN/m².
    private static double Down(StructuralModel model, LoadCase load, int panel)
    {
        var n = PlaneGeometry.Normal(model.FindLoadPanel(panel)!.Outline);
        var up = n.Z >= 0 ? n : n * -1;
        return -load.PanelLoads.Single(l => l.Panel == panel).Value * Vector3.Dot(n, up);
    }

    /// <summary>
    /// Uma água de z = 5 (y = 0) a 6 m (y = 10), tg θ = 0,1, em dois panos. Vento a 90° vem do lado baixo: carregamento 1
    /// empurra de 2,0 (barlavento) a tg θ = 0,1 (sotavento); médias 2,0 − 1,9·0,25 = 1,525 e 2,0 − 1,9·0,75 = 0,575.
    /// O carregamento 2 é o mesmo para cima. Vento a 0° é paralelo à geratriz: só o atrito de 7.2.2, Ft = 0,5·q·a·b
    /// (valor impresso na de 2023), que por área do pano inclinado é 0,5·q·cos θ em +X.
    /// </summary>
    [Fact]
    public void OneSlopeFollowsTable24()
    {
        var model = Canopy(
            new LoadPanel(1, [P(0, 0, 5), P(20, 0, 5), P(20, 5, 5.5), P(0, 5, 5.5)]),
            new LoadPanel(2, [P(0, 5, 5.5), P(20, 5, 5.5), P(20, 10, 6), P(0, 10, 6)]));
        var g = Run(model, 0, 90);
        var q = g.DynamicPressure;
        var s2 = Nbr6123.Edition2023.S2(TerrainCategory.III, BuildingClass.A, 6).Value;
        Assert.Equal(0.613 * Math.Pow(30 * s2, 2) / 1000, q, 9);
        Assert.Equal(3, g.Cases.Count);
        var friction = g.Cases[0];
        Assert.Equal(0, friction.Direction);
        var cos = 1 / Math.Sqrt(1 + 0.1 * 0.1);
        Assert.All(friction.Case.PanelLoads, l => Assert.Equal((LoadDirection.GlobalX, Math.Round(0.5 * q * cos, 12)), (l.Direction, Math.Round(l.Value, 12))));
        var total = friction.Case.PanelLoads.Sum(l => l.Value * PlaneGeometry.Area(model.FindLoadPanel(l.Panel)!.Outline));
        Assert.Equal(0.5 * q * 20 * 10, total, 6); // Ft = 0,5·q·a·b sobre a planta
        var l1 = g.Cases[1].Case;
        var l2 = g.Cases[2].Case;
        Assert.Equal(1.525 * q, Down(model, l1, 1), 6);
        Assert.Equal(0.575 * q, Down(model, l1, 2), 6);
        Assert.Equal(-1.525 * q, Down(model, l2, 1), 6);
        // Variação linear da Tabela 24 em oito faixas de 1,25 m ao longo do vento (formato 65): a primeira faixa do beiral de
        // barlavento leva a média dela, 2,0 − 1,9·0,625/10 = 1,88125, e não a do pano.
        var edge = l1.PanelLoads.Single(l => l.Panel == 1);
        var n1 = PlaneGeometry.Normal(model.FindLoadPanel(1)!.Outline);
        Assert.Equal(1.88125 * q, -edge.At(0.5) * Vector3.Dot(n1, n1.Z >= 0 ? n1 : n1 * -1), 6);
        Assert.Equal(4, edge.Bands!.Steps.Count);
        Assert.Contains(g.Warnings, w => w.StartsWith("Vento a 0°: paralelo à geratriz, atrito"));
        Assert.Contains(g.Warnings, w => w.StartsWith("Atrito da cobertura isolada com coeficiente"));
        // O memorial mostra o coeficiente adotado.
        Assert.Contains("7.2.2, atrito Ft = 0,5·q·a·b (valor da edição)", g.Memorial!.ToText());

        // Coeficiente informado (0,05, o da de 1988): Ft = 0,05·q·a·b e sem o aviso do valor alto.
        var low = WindCaseGenerator.Generate(model, Nbr6123.Edition2023, 30, 1, TerrainCategory.III, null, 3, [0.0], [0.0], isolatedFriction: 0.05);
        var lowTotal = low.Cases[0].Case.PanelLoads.Sum(l => l.Value * PlaneGeometry.Area(model.FindLoadPanel(l.Panel)!.Outline));
        Assert.Equal(0.05 * q * 20 * 10, lowTotal, 6);
        Assert.DoesNotContain(low.Warnings, w => w.StartsWith("Atrito da cobertura isolada com coeficiente"));
        Assert.Contains("Ft = 0,05·q·a·b (coeficiente informado)", low.Memorial!.ToText());

        // Pelo arquivo (formato 46): Generate(model) lê WindSettings.IsolatedFriction.
        model.Wind = new WindSettings { V0 = 30, Category = "III", S3Group = 3, Cpi = [0.0], Directions = [0.0], IsolatedFriction = 0.05 };
        var fromFile = WindCaseGenerator.Generate(model);
        Assert.Equal(lowTotal, fromFile.Cases[0].Case.PanelLoads.Sum(l => l.Value * PlaneGeometry.Area(model.FindLoadPanel(l.Panel)!.Outline)), 6);
    }

    /// <summary>
    /// tg θ = 0,25 (z de 5 a 7,5 m) e vento a 270° vindo do lado alto: carregamento 1 levanta (2,0 + 0,25)/2 = 1,125;
    /// carregamento 2 empurra de 6 − 20·0,25 = 1,0 a 0,6 − 2·0,25 = 0,1, média 0,55.
    /// </summary>
    [Fact]
    public void SteeperOneSlopeUsesSecondRange()
    {
        var model = Canopy(new LoadPanel(1, [P(0, 0, 5), P(20, 0, 5), P(20, 10, 7.5), P(0, 10, 7.5)]));
        var g = Run(model, 270);
        var q = g.DynamicPressure;
        Assert.Equal(-1.125 * q, Down(model, g.Cases[0].Case, 1), 6);
        Assert.Equal(0.55 * q, Down(model, g.Cases[1].Case, 1), 6);
    }

    /// <summary>Acima de tg θ = 0,3 só há o carregamento 1.</summary>
    [Fact]
    public void SecondLoadingEndsAtTangent03()
    {
        var model = Canopy(new LoadPanel(1, [P(0, 0, 5), P(20, 0, 5), P(20, 10, 9), P(0, 10, 9)]));
        Assert.Single(Run(model, 90).Cases);
    }

    /// <summary>
    /// Duas águas, beirais a 5 m e cumeeira a 6,5 m em y = 5: tg θ = 0,3. Tabela 25: carregamento 1 cpb = 2,4·0,3 + 0,6 =
    /// 1,32 e cps = 3·0,3 − 0,5 = 0,4; carregamento 2 cpb = 0,6·0,3 − 0,74 = −0,56 e cps = −1,0.
    /// </summary>
    [Fact]
    public void TwoSlopesFollowTable25()
    {
        var model = Canopy(
            new LoadPanel(1, [P(0, 0, 5), P(20, 0, 5), P(20, 5, 6.5), P(0, 5, 6.5)]),
            new LoadPanel(2, [P(0, 5, 6.5), P(20, 5, 6.5), P(20, 10, 5), P(0, 10, 5)]));
        var g = Run(model, 90, 0);
        var q = g.DynamicPressure;
        Assert.Equal(3, g.Cases.Count); // os dois carregamentos a 90° e o atrito a 0° (7.2.2)
        Assert.Equal(0, g.Cases[2].Direction);
        Assert.Equal(1.32 * q, Down(model, g.Cases[0].Case, 1), 6);
        Assert.Equal(0.4 * q, Down(model, g.Cases[0].Case, 2), 6);
        Assert.Equal(-0.56 * q, Down(model, g.Cases[1].Case, 1), 6);
        Assert.Equal(-1.0 * q, Down(model, g.Cases[1].Case, 2), 6);
    }

    /// <summary>
    /// Altura livre de 4 m &lt; 0,5·ℓ2 = 5 m: fora da Tabela 24 (7.2.1). Sem caso, a cobertura ficaria sem levantamento
    /// (contra a segurança), então entram os mesmos coeficientes da tabela que a cobertura 1 m mais alta recebe, com aviso.
    /// </summary>
    [Fact]
    public void LowCanopyUsesTheTableWithAWarning()
    {
        var low = Run(Canopy(new LoadPanel(1, [P(0, 0, 4), P(20, 0, 4), P(20, 10, 5), P(0, 10, 5)])), 90);
        var high = Run(Canopy(new LoadPanel(1, [P(0, 0, 5), P(20, 0, 5), P(20, 10, 6), P(0, 10, 6)])), 90);
        Assert.NotEmpty(low.Cases);
        Assert.Contains(low.Warnings, w => w.Contains("altura livre") && w.Contains("túnel"));
        Assert.Equal(high.Memorial!.Panels.Count, low.Memorial!.Panels.Count);
        foreach (var (h, l) in high.Memorial.Panels.Zip(low.Memorial.Panels))
            Assert.Equal(h.Ce, l.Ce, 1e-9);
    }

    /// <summary>Águas em V (cumeeira embaixo) ficam sem vento, com aviso.</summary>
    [Fact]
    public void ValleyRoofIsRefused()
    {
        var model = Canopy(
            new LoadPanel(1, [P(0, 0, 6.5), P(20, 0, 6.5), P(20, 5, 5), P(0, 5, 5)]),
            new LoadPanel(2, [P(0, 5, 5), P(20, 5, 5), P(20, 10, 6.5), P(0, 10, 6.5)]));
        var g = Run(model, 90);
        Assert.Empty(g.Cases);
        Assert.Contains(g.Warnings, w => w.StartsWith("Cobertura isolada sem vento"));
    }
}
