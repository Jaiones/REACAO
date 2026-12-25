using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;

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
}
