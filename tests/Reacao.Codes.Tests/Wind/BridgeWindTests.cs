using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Wind;

/// <summary>
/// Vento em pontes, Seção 11 da ABNT NBR 6123:2023 (PDF p. 92–98). Solução fechada das expressões da norma, feita à mão:
/// tabuleiro de B = 12 m, Heq = 2,5 m, m = 9 000 kg/m, Lp = 60 m, fv = 2 Hz, a 30 m sobre a água, Cat. II, V0 = 40 m/s,
/// S1 = 1, S3 = 1,11 (Grupo 1, como pede 11.3.1).
/// </summary>
public class BridgeWindTests
{
    private static readonly BridgeWind B = new(Nbr6123.Edition2023);

    [Fact]
    public void Susceptibilidade_e_classe_11_2_2()
    {
        // V̄ae = 0,65·40·1,11·1,00·(30/10)^0,16 (Tabela 35, Cat. II).
        var v = B.MeanHourlySpeed(40, 1, 1.11, TerrainCategory.II, 30);
        Assert.Equal(34.4061, v, 3);
        // P_ae = (1,226·12²/9000)·(16·V̄ae²/(12·60·2²)).
        var pae = B.Susceptibility(12, 9000, 60, 2, v);
        Assert.Equal(0.12901, pae, 4);
        Assert.Equal(2, B.SusceptibilityClass(pae));
        Assert.Equal(1, B.SusceptibilityClass(0.039));
        Assert.Equal(3, B.SusceptibilityClass(1.01));
    }

    [Fact]
    public void Forcas_estaticas_no_tabuleiro_11_3()
    {
        // B/Heq = 4,8: Cx = 0,21 + 1,9304·4,8^−1,279; Cz = −0,0428·4,8 ± 0,7472; ½ρVk²B com Vk = 40 m/s.
        var l = B.DeckLoads(40, 12, 2.5);
        Assert.Equal(0.46962, l.Cx, 4);
        Assert.Equal(0.54176, l.CzUp, 5);
        Assert.Equal(-0.95264, l.CzDown, 5);
        Assert.Equal(5.5273, l.Fx, 3);
        Assert.Equal(-11.2122, l.FzDown, 3);
        Assert.Equal(33.6366, l.Torsion, 3);   // |Fz| máxima com e = B/4 = 3 m
        Assert.Equal(1.3818, l.Fy, 3);         // 25 % de Fx, faces sólidas
        Assert.Equal(0.5 * l.Fx, B.DeckLoads(40, 12, 2.5, trussGirders: true).Fy, 9);
        Assert.Equal(-1.0, B.DeckLoads(40, 12, 2.5, simplifiedLift: true).CzDown);
    }

    [Fact]
    public void Amortecimento_e_velocidades_criticas_11_5()
    {
        Assert.Equal(0.008, B.Damping(BridgeStructure.SteelWeldedAsphalt));
        Assert.Equal(0.025, B.Damping(BridgeStructure.ReinforcedConcrete));
        Assert.Equal(0.08, B.Damping(BridgeStructure.Timber));
        Assert.Equal(0.03, B.Damping(BridgeStructure.CableStayedConcrete));
        Assert.Equal(0.025, B.Damping(BridgeStructure.SuspensionSteel));

        var mean = new VortexShedding(Nbr6123.Edition2023).MeanSpeed(40, 1, 1.11, TerrainCategory.II, 30);
        Assert.Equal(2.0 * mean, B.RequiredCriticalSpeed(BridgeInstability.Flutter, 40, 1, 1.11, TerrainCategory.II, 30), 9);
        Assert.Equal(1.25 * mean, B.RequiredCriticalSpeed(BridgeInstability.Galloping, 40, 1, 1.11, TerrainCategory.II, 30), 9);
        Assert.True(B.VortexCheckPasses(5.0, 1, 40, 1, 1.11, TerrainCategory.II, 30));
        Assert.False(B.VortexCheckPasses(2.0, 1.25 * mean, 40, 1, 1.11, TerrainCategory.II, 30));
    }

    private static readonly Material Steel = new("aço", 200e6, 0, 77e6);
    private static readonly Section Girder = Section.Plane("longarina", 1e-2, 1e-4);

    private static Member Bar(int id, double x0, double y0, double x1, double y1) =>
        new(id, new Node(2 * id, x0, y0, 0), new Node(2 * id + 1, x1, y1, 0), Girder, Steel);

    /// <summary>
    /// Casos no tabuleiro por estática: duas longarinas ao longo de X em y = ±3 m e uma transversina (fica de fora), forças
    /// por metro Fx 2, Fz +1 / −3, torção 4, Fy 0,5. Vento para +Y com sustentação para cima: cada longarina leva Fy = 2/2
    /// em Y e 0,5/2 em X; a torção (−4, sustentação a barlavento em y = −3) vira binário f = T·e/Σe² = −4·(±3)/18, então
    /// Fz = 0,5 ∓ 0,667: soma 1, momento Σ y·Fz = −4. Uma longarina só: momento distribuído no eixo.
    /// </summary>
    [Fact]
    public void Casos_no_tabuleiro_pelas_longarinas()
    {
        var loads = new BridgeDeckLoads(0, 0, 0, 2, 1, -3, 4, 0.5);
        var bars = new[] { Bar(1, 0, 3, 10, 3), Bar(2, 0, -3, 10, -3), Bar(3, 5, -3, 5, 3) };
        var cases = BridgeWind.DeckCases("Ponte", bars, loads);
        Assert.Equal(4, cases.Count);
        Assert.Contains(cases[0].Warnings, w => w.StartsWith("1 barra"));
        var c = cases[0].Case;
        double L(int id, LoadDirection d) => c.UniformLoads.Where(l => l.Member.Id == id && l.Direction == d).Sum(l => l.Value);
        Assert.Equal(1, L(1, LoadDirection.GlobalY), 9);
        Assert.Equal(0.25, L(2, LoadDirection.GlobalX), 9);
        Assert.Equal(0.5 - 4.0 * 3 / 18, L(1, LoadDirection.GlobalZ), 9);
        Assert.Equal(0.5 + 4.0 * 3 / 18, L(2, LoadDirection.GlobalZ), 9);
        Assert.Empty(c.UniformLoads.Where(l => l.Member.Id == 3));
        // vento para −Y com sustentação para baixo a barlavento (y = +3): Fx em −Y; torção = −lado·sinal(Fz)·T = −(−1)(−1)·4 = −4.
        var d = cases[3].Case;
        Assert.Equal(-1, d.UniformLoads.Where(l => l.Member.Id == 1 && l.Direction == LoadDirection.GlobalY).Sum(l => l.Value), 9);
        var fz = d.UniformLoads.Where(l => l.Direction == LoadDirection.GlobalZ).ToDictionary(l => l.Member.Id, l => l.Value);
        Assert.Equal(-3, fz[1] + fz[2], 9);
        Assert.Equal(-4, 3 * fz[1] - 3 * fz[2], 9);

        var single = BridgeWind.DeckCases("Ponte", [Bar(1, 0, 0, 10, 0)], loads)[0].Case;
        Assert.Equal(-4, Assert.Single(single.DistributedMoments).StartValue, 9);
    }

    /// <summary>
    /// Repartição pela rigidez (tabuleiro rígido na seção, método de Courbon; estática fechada): três longarinas em
    /// y = −3, 0 e +3 m com Iy 1, 1 e 2. Centro de rigidez em 0,75 m; Fz = 1 no meio (y = 0) e torção −4 levadas a ele
    /// dão −4,75. Com Σk·e² = 24,75: fz = k/Σk + (−4,75)·k·e/24,75 = 0,9697; 0,3939; −0,3636. Soma 1, momento em y = 0 −4.
    /// Por igual daria 1,0; 0,333; −0,333.
    /// </summary>
    [Fact]
    public void Casos_no_tabuleiro_pela_rigidez_das_longarinas()
    {
        Member Girder(int id, double y, double iy) =>
            new(id, new Node(2 * id, 0, y, 0), new Node(2 * id + 1, 10, y, 0), new Section("v", 1e-2, iy, 1e-4, 1e-6), Steel);
        var bars = new[] { Girder(1, -3, 1e-4), Girder(2, 0, 1e-4), Girder(3, 3, 2e-4) };
        var c = BridgeWind.DeckCases("Ponte", bars, new BridgeDeckLoads(0, 0, 0, 3, 1, -3, 4, 0)).First().Case;
        var fz = c.UniformLoads.Where(l => l.Direction == LoadDirection.GlobalZ).ToDictionary(l => l.Member.Id, l => l.Value);
        Assert.Equal(0.25 + 4.75 * 3.75 / 24.75, fz[1], 9);
        Assert.Equal(0.25 + 4.75 * 0.75 / 24.75, fz[2], 9);
        Assert.Equal(0.5 - 4.75 * 2 * 2.25 / 24.75, fz[3], 9);
        Assert.Equal(1, fz.Values.Sum(), 9);
        Assert.Equal(-4, -3 * fz[1] + 3 * fz[3], 9);
        // Fx 3 pela inércia lateral (iguais): 1 em cada.
        Assert.All(c.UniformLoads.Where(l => l.Direction == LoadDirection.GlobalY), l => Assert.Equal(1, l.Value, 9));
    }
}
