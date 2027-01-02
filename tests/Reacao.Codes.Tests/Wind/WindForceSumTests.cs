using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Codes.Tests.Wind;

/// <summary>
/// Resultantes do gerador por direção, somadas sobre todos os panos e conferidas contra as contas de mão com os
/// coeficientes da ABNT NBR 6123:2023: equilíbrio na direção transversal ao vento e força no sentido do vento e vertical
/// igual a Σ q·(Ce − Cpi)·A. V0 = 30 m/s, S1 = 1, categoria III, S3 = 1.
/// </summary>
public class WindForceSumTests
{
    private static readonly Nbr6123 Code = Nbr6123.Edition2023;
    private static Vector3 P(double x, double y, double z) => new(x, y, z);

    /// <summary>Resultante (kN) dos panos de um caso: LocalZ pela normal do contorno, GlobalX/Y pelos eixos.</summary>
    private static Vector3 Resultant(StructuralModel m, WindCase c) => c.Case.PanelLoads.Aggregate(Vector3.Zero, (sum, l) =>
    {
        var outline = m.LoadPanels.Single(p => p.Id == l.Panel).Outline;
        var dir = l.Direction switch
        {
            LoadDirection.LocalZ => PlaneGeometry.Normal(outline),
            LoadDirection.GlobalX => new Vector3(1, 0, 0),
            LoadDirection.GlobalY => new Vector3(0, 1, 0),
            _ => throw new NotSupportedException(l.Direction.ToString()),
        };
        return sum + dir * (l.Value * PlaneGeometry.Area(outline));
    });

    private static double Q(double z, BuildingClass? cls) => Code.DynamicPressure(30 * Code.S2(TerrainCategory.III, cls ?? BuildingClass.A, z).Value);

    /// <summary>Média de q(z) de 0 a h (regra de Simpson com 600 trechos).</summary>
    private static double MeanQ(double h, BuildingClass cls)
    {
        const int n = 600;
        var s = Q(1e-6, cls) + Q(h, cls);
        for (var i = 1; i < n; i++) s += (i % 2 == 1 ? 4 : 2) * Q(h * i / n, cls);
        return s * (h / n) / 3 / h;
    }

    /// <summary>
    /// Prisma de 40 × 20 × 6 m, cobertura plana e platibanda de 1 m no contorno, vento a 90° (+Y), Cpi = −0,3.
    /// Y: fachadas de 40 × 6 m com a média de q(z) e Ce A (barlavento) e B (sotavento) da Tabela 6 a 90° (o Cpi se cancela),
    /// mais as duas platibandas de muro, Cf = 1,2 com q a 7 m. Z: cobertura em duas faixas de 10 m, EFI e GHJ da Tabela 7
    /// a 90° (θ = 0), com q no topo da platibanda (7 m) e Cpi. X: as laterais se cancelam.
    /// </summary>
    [Fact]
    public void Platibanda_soma_por_direcao()
    {
        var m = new StructuralModel();
        m.SetLoadPanel(new LoadPanel(1, [P(0, 0, 0), P(40, 0, 0), P(40, 0, 6), P(0, 0, 6)]));
        m.SetLoadPanel(new LoadPanel(2, [P(0, 20, 0), P(0, 20, 6), P(40, 20, 6), P(40, 20, 0)]));
        m.SetLoadPanel(new LoadPanel(3, [P(0, 0, 0), P(0, 0, 6), P(0, 20, 6), P(0, 20, 0)]));
        m.SetLoadPanel(new LoadPanel(4, [P(40, 0, 0), P(40, 20, 0), P(40, 20, 6), P(40, 0, 6)]));
        m.SetLoadPanel(new LoadPanel(5, [P(0, 0, 6), P(40, 0, 6), P(40, 10, 6), P(0, 10, 6)]));
        m.SetLoadPanel(new LoadPanel(6, [P(0, 10, 6), P(40, 10, 6), P(40, 20, 6), P(0, 20, 6)]));
        m.SetLoadPanel(new LoadPanel(7, [P(0, 0, 6), P(40, 0, 6), P(40, 0, 7), P(0, 0, 7)]));
        m.SetLoadPanel(new LoadPanel(8, [P(0, 20, 6), P(0, 20, 7), P(40, 20, 7), P(40, 20, 6)]));
        var g = WindCaseGenerator.Generate(m, Code, 30, 1, TerrainCategory.III, BuildingClass.B, 3, [-0.3], directions: [90]);
        var r = Resultant(m, g.Cases.Single());

        var walls = Code.Coefficients.Walls(6, 20, 40);
        var roof = Code.Coefficients.TwoSlopeRoof(6, 20, 40, 0).Ce;
        var fy = (walls.A90 - walls.B90) * MeanQ(6, BuildingClass.B) * 40 * 6 + 2 * (2 * (0.3 * 3.4 + 1.7 * 2.1 + 2 * 1.7) + 32 * 1.2) * Q(7, BuildingClass.B);   // pontas livres: EN 1991-1-4:2005, Tabela 7.9
        // Pressão positiva empurra para baixo: Fz = −Σ (Ce − Cpi)·q·A. O q da cobertura é o do ponto mais alto (7 m, topo da
        // platibanda), a favor da segurança; as tabelas usam h = 6 m.
        var fz = -((roof["90:EFI"] + 0.3) + (roof["90:GHJ"] + 0.3)) * Q(7, BuildingClass.B) * 400;
        Assert.Equal(0, r.X, 6);
        Assert.Equal(fy, r.Y, 0.002 * fy);
        Assert.Equal(fz, r.Z, 0.002 * Math.Abs(fz));
    }

    /// <summary>
    /// Galpão de 40 × 20 m com lanternim (o mesmo de WindEdgeCaseTests), vento a 90° (+Y), Cpi = 0. Z: as águas e o
    /// telhado do lanternim com EFI −1,1476 a barlavento e GHJ −0,4 a sotavento (Tabela 7, θ = 11,31°), q no topo; a
    /// componente vertical de cada água é Ce·q·(área em planta). X: os oitões se cancelam.
    /// </summary>
    [Fact]
    public void Lanternim_soma_por_direcao()
    {
        var m = new StructuralModel();
        var id = 1;
        void S(params Vector3[] v) => m.SetLoadPanel(new LoadPanel(id++, v));
        S(P(0, 0, 0), P(40, 0, 0), P(40, 0, 6), P(0, 0, 6));
        S(P(0, 20, 0), P(0, 20, 6), P(40, 20, 6), P(40, 20, 0));
        S(P(0, 0, 0), P(0, 0, 6), P(0, 8, 7.6), P(0, 8, 8.2), P(0, 10, 8.6), P(0, 12, 8.2), P(0, 12, 7.6), P(0, 20, 6), P(0, 20, 0));
        S(P(40, 0, 0), P(40, 20, 0), P(40, 20, 6), P(40, 12, 7.6), P(40, 12, 8.2), P(40, 10, 8.6), P(40, 8, 8.2), P(40, 8, 7.6), P(40, 0, 6));
        S(P(0, 0, 6), P(40, 0, 6), P(40, 8, 7.6), P(0, 8, 7.6));
        S(P(0, 12, 7.6), P(40, 12, 7.6), P(40, 20, 6), P(0, 20, 6));
        S(P(0, 8, 7.6), P(40, 8, 7.6), P(40, 8, 8.2), P(0, 8, 8.2));
        S(P(0, 12, 7.6), P(0, 12, 8.2), P(40, 12, 8.2), P(40, 12, 7.6));
        S(P(0, 8, 8.2), P(40, 8, 8.2), P(40, 10, 8.6), P(0, 10, 8.6));
        S(P(0, 10, 8.6), P(40, 10, 8.6), P(40, 12, 8.2), P(0, 12, 8.2));
        var g = WindCaseGenerator.Generate(m, Code, 30, 1, TerrainCategory.III, BuildingClass.B, 3, [0], directions: [90]);
        var r = Resultant(m, g.Cases.Single());
        var q = Q(8.6, BuildingClass.B);
        // Em planta: barlavento 8 + 2 m, sotavento 8 + 2 m, por 40 m.
        var fz = (1.1476 + 0.4) * q * 10 * 40;   // sucção levanta: Fz = −Σ Ce·q·A em planta
        // Os dois oitões são cortados nas faixas da Tabela 6 com os vértices em ordem inversa: os pontos de integração de q(z)
        // não coincidem, e sobra uma diferença numérica (1e-4 kN em ~300 kN).
        Assert.Equal(0, r.X, 1e-6 * Math.Abs(fz));
        Assert.Equal(fz, r.Z, 0.002 * Math.Abs(fz));
    }

    /// <summary>
    /// Cobertura isolada de duas águas de 20 × 10 m a 5 m, θ = 10° (Tabela 25), classe A e q no topo. Vertical:
    /// carregamento 1 = −(2,4·tg θ + 0,6 + 3,0·tg θ − 0,5)·q·100 m² (para baixo); carregamento 2 = −(0,6·tg θ − 0,74 − 1,0)·q·100
    /// (para cima). Vento ao longo da cumeeira: só o atrito, Ft = 0,5·q·a·b em X (7.2.2 como impresso), nada em Y e Z.
    /// </summary>
    [Fact]
    public void Cobertura_isolada_soma_por_direcao()
    {
        var t = Math.Tan(10 * Math.PI / 180);
        var m = new StructuralModel();
        m.SetLoadPanel(new LoadPanel(1, [P(0, 0, 5), P(20, 0, 5), P(20, 5, 5 + 5 * t), P(0, 5, 5 + 5 * t)]));
        m.SetLoadPanel(new LoadPanel(2, [P(0, 5, 5 + 5 * t), P(20, 5, 5 + 5 * t), P(20, 10, 5), P(0, 10, 5)]));
        m.AddNode(1, 0, 0, 0);
        var g = WindCaseGenerator.Generate(m, Code, 30, 1, TerrainCategory.III, null, 3, [0], directions: [90, 0]);
        var q = Q(5 + 5 * t, null);
        var across = g.Cases.Where(c => c.Direction == 90).Select(c => Resultant(m, c)).ToList();
        Assert.Equal(2, across.Count);
        Assert.Equal(-(2.4 * t + 0.6 + 3.0 * t - 0.5) * q * 100, across[0].Z, 4);
        Assert.Equal(-(0.6 * t - 0.74 - 1.0) * q * 100, across[1].Z, 4);
        foreach (var r in across) Assert.Equal(0, r.X, 6);
        var along = Resultant(m, g.Cases.Single(c => c.Direction == 0));
        Assert.Equal(0.5 * q * 20 * 10, along.X, 3);
        Assert.Equal(0, along.Y, 6);
        Assert.Equal(0, along.Z, 6);
    }
}
