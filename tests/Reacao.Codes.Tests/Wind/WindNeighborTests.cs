using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Wind;

/// <summary>
/// Efeito de vizinhança (6.4.4 da ABNT NBR 6123:2023, p. 46–47) no gerador de casos. Galpão de 40 × 20 m (a = 40,
/// b = 20): d* = min(20; ½·√(40² + 20²) = 22,36) = 20 m.
/// </summary>
public class WindNeighborTests
{
    private static readonly Nbr6123 Code = Nbr6123.Edition2023;

    [Theory]
    [InlineData(false, 10, 1.3)]   // s/d* = 0,5 ≤ 1
    [InlineData(false, 20, 1.3)]   // s/d* = 1
    [InlineData(false, 40, 1.15)]  // s/d* = 2: meio caminho entre 1,3 e 1,0
    [InlineData(false, 80, 1.0)]
    [InlineData(true, 10, 1.3)]    // s/d* = 0,5
    [InlineData(true, 30, 1.18)]   // s/d* = 1,5: 1,3 − 0,3·1/2,5
    public void FactorFollows644(bool roof, double gap, double fv) =>
        Assert.Equal(fv, Code.NeighborFactor(roof, gap, 40, 20).Value, 1e-12);

    [Fact]
    public void Edition1988HasNoNeighborData() =>
        Assert.Throws<NotSupportedException>(() => Nbr6123.Edition1988.NeighborFactor(false, 10, 40, 20));

    private static StructuralModel Shed()
    {
        var model = new StructuralModel();
        Vector3 P(double x, double y, double z) => new(x, y, z);
        model.SetLoadPanel(new LoadPanel(1, [P(0, 0, 0), P(40, 0, 0), P(40, 0, 6), P(0, 0, 6)]));
        model.SetLoadPanel(new LoadPanel(2, [P(0, 20, 0), P(0, 20, 6), P(40, 20, 6), P(40, 20, 0)]));
        model.SetLoadPanel(new LoadPanel(3, [P(0, 0, 0), P(0, 0, 6), P(0, 10, 8), P(0, 20, 6), P(0, 20, 0)]));
        model.SetLoadPanel(new LoadPanel(4, [P(40, 0, 0), P(40, 20, 0), P(40, 20, 6), P(40, 10, 8), P(40, 0, 6)]));
        model.SetLoadPanel(new LoadPanel(5, [P(0, 0, 6), P(40, 0, 6), P(40, 10, 8), P(0, 10, 8)]));
        model.SetLoadPanel(new LoadPanel(6, [P(0, 10, 8), P(40, 10, 8), P(40, 20, 6), P(0, 20, 6)]));
        return model;
    }

    private static Dictionary<int, double> Loads(double direction, params WindNeighbor[] neighbors) =>
        WindCaseGenerator.Generate(Shed(), Code, 30, 1, TerrainCategory.III, null, 3, [0.0], [direction], neighbors: neighbors)
            .Cases.Single().Case.PanelLoads.ToDictionary(l => l.Panel, l => l.Value);

    /// <summary>
    /// Vizinho alto a +Y, s = 10 m: com vento em X, a parede y = 20 (voltada para ele), a do outro lado (y = 0, a favor da
    /// segurança pelo túnel virtual, ADR 0120 decisão 22) e as duas águas sobem 1,3 (Cpi = 0); os oitões não mudam. Com
    /// vento em Y o vão fica atravessado ao vento e nada muda.
    /// </summary>
    [Fact]
    public void ConfrontingWallAndRoofAreAmplified()
    {
        var neighbor = new WindNeighbor(new Vector3(0, 1, 0), 10, 20);
        var plain = Loads(0);
        var with = Loads(0, neighbor);
        Assert.Equal(1.3 * plain[2], with[2], 9);
        Assert.Equal(1.3 * plain[1], with[1], 9);
        Assert.Equal(plain[3], with[3], 9);
        Assert.Equal(1.3 * plain[5], with[5], 9);
        Assert.Equal(1.3 * plain[6], with[6], 9);
        Assert.Equal(Loads(90)[2], Loads(90, neighbor)[2], 9);
    }

    /// <summary>Vizinho de 3 m: só a metade de baixo da parede de 6 m sente o fator; o telhado (6 a 8 m) não.</summary>
    [Fact]
    public void FactorStopsAtNeighborTop()
    {
        var plain = Loads(0);
        var with = Loads(0, new WindNeighbor(new Vector3(0, 1, 0), 10, 3));
        Assert.InRange(with[2] / plain[2], 1.05, 1.25);
        Assert.Equal(plain[5], with[5], 9);
    }

    [Fact]
    public void DiagonalSideIsRefused() =>
        Assert.Throws<ArgumentException>(() => Loads(0, new WindNeighbor(new Vector3(1, 1, 0), 10, 20)));

    /// <summary>
    /// Pelo arquivo (formato 41): bloco de 40 × 15 m a 10 m da parede y = 20, 20 m de altura, vira o vizinho a +Y com
    /// s = 10 m e topo a 20 m, e dá as mesmas cargas da chamada direta. Bloco de canto (sem face confrontante) fica fora, com aviso.
    /// </summary>
    [Fact]
    public void NeighborBuildingsFromTheFileReachTheGenerator()
    {
        Vector3 P(double x, double y) => new(x, y, 0);
        var m = Shed();
        m.Wind = new WindSettings { V0 = 30, Category = "III", S3Group = 3, Cpi = [0.0], Directions = [0] };
        m.NeighborBuildings = [new NeighborBuilding([P(0, 30), P(40, 30), P(40, 45), P(0, 45)], 20), new NeighborBuilding([P(60, 40), P(70, 40), P(70, 50), P(60, 50)], 30)];
        var g = WindCaseGenerator.Generate(m);
        var direct = WindCaseGenerator.Generate(Shed(), Code, 30, 1, TerrainCategory.III, null, 3, [0.0], [0],
            neighbors: [new WindNeighbor(new Vector3(0, 1, 0), 10, 20)], friction: WindCaseGenerator.DefaultFriction).Cases.Single().Case.PanelLoads;
        Assert.Equal(direct, g.Cases.Single().Case.PanelLoads);
        Assert.Contains(g.Warnings, w => w.StartsWith("Edificação vizinha 2: sem face confrontante"));
    }
}
