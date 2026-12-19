using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;

namespace Reacao.Codes.Tests.Wind;

/// <summary>
/// Vento dinâmico, Seção 9 da ABNT NBR 6123:2023 (p. 61–65): velocidade de projeto (9.2), Tabelas 31 e 32, campo de
/// aplicação (9.1), modelos contínuo (9.3.2) e discreto (9.4.3), combinação dos modos (9.4.4) e transversal (9.5).
/// Valores esperados de conta à mão no comentário de cada teste.
/// </summary>
public class DynamicWindTests
{
    private static readonly DynamicWind Wind = new(Nbr6123.Edition2023);

    /// <summary>9.2: V̄p = 0,69·40·1·1 = 27,6 m/s; q̄0 = 0,613·27,6² = 466,96 N/m² = 0,46696 kN/m².</summary>
    [Fact]
    public void DesignSpeedAndReferencePressure()
    {
        var vp = Wind.DesignSpeed(40, 1, 1);
        Assert.Equal(27.6, vp, 9);
        Assert.Equal(0.46696, Wind.ReferencePressure(vp), 5);
    }

    /// <summary>
    /// Tabela 31: concreto aporticado h = 50 m → T1 = 0,05 + 0,015·50 = 0,80 s, γ = 1,2, ζ = 0,020; aço soldado
    /// h = 100 m → T1 = 0,29·√100 − 0,4 = 2,5 s. Tabela 32: categoria III → p = 0,185, bm = 0,86.
    /// </summary>
    [Fact]
    public void TablesThirtyOneAndThirtyTwo()
    {
        var concrete = Wind.BuildingTypes.Single(t => t.Id == "concreto-aporticado");
        Assert.Equal(0.80, concrete.Period!(50), 9);
        Assert.Equal(1.2, concrete.Gamma);
        Assert.Equal(0.020, concrete.Zeta);
        Assert.Equal(2.5, Wind.BuildingTypes.Single(t => t.Id == "edificio-aco-soldado").Period!(100), 9);
        Assert.Null(Wind.BuildingTypes.Single(t => t.Id == "madeira").Period);
        Assert.Equal((0.185, 0.86), Wind.Roughness(TerrainCategory.III));
    }

    /// <summary>9.1: T1 = 2,5 s pede o dinâmico; T1 = 0,8 s não; f1 &lt; 0,2 Hz ou altura &gt; 200 m ficam fora.</summary>
    [Fact]
    public void ApplicationField()
    {
        Assert.True(Wind.IsRequired(100, 0.4));
        Assert.False(Wind.IsRequired(50, 1.25));
        Assert.Throws<ArgumentOutOfRangeException>(() => Wind.IsRequired(100, 0.15));
        Assert.Throws<ArgumentOutOfRangeException>(() => Wind.IsRequired(210, 0.4));
    }

    /// <summary>
    /// 9.4.3, duas coordenadas (z = 10 e 20 m, A = 30 m², m = 1, Ca = 1,3, x = 0,5 e 1), categoria II (p = 0,15,
    /// bm = 1), q̄0 = 1, ξ = 1,5: X̄1 = 1,3·30 = 39; X̄2 = 39·2^0,3 = 48,0146; Σβx = 39·(0,5 + 2^0,15) = 62,7732;
    /// Σψx² = 1,25; FH = 62,7732/1,25·1,5 = 75,3279; X̂1 = 37,6639; X̂2 = 75,3279; Y = X/3.
    /// </summary>
    [Fact]
    public void DiscreteModelByHand()
    {
        var nodes = new[] { new DynamicWindNode(10, 30, 1, 1.3, 0.5), new DynamicWindNode(20, 30, 1, 1.3, 1) };
        var f = Wind.Discrete(nodes, 1, TerrainCategory.II, 1.5);
        Assert.Equal(39, f.Mean[0], 6);
        Assert.Equal(48.0146, f.Mean[1], 4);
        Assert.Equal(37.6639, f.Fluctuating[0], 4);
        Assert.Equal(75.3279, f.Fluctuating[1], 4);
        Assert.Equal((48.0146 + 75.3279) / 3, f.Transverse[1], 3);
        Assert.Equal(new[] { 5.0 }, DynamicWind.Srss([3.0], [4.0]));
    }

    /// <summary>
    /// O modelo contínuo de 9.3.2 é o limite do discreto com massa e largura uniformes e forma x = (z/h)^γ: com 400
    /// coordenadas, a força de cada uma dividida pela área bate com q(z)·Ca a menos de 1 %. Edifício de 120 m,
    /// categoria IV, γ = 1,2, ξ = 1,8.
    /// </summary>
    [Fact]
    public void DiscreteMatchesContinuousForUniformBuilding()
    {
        const double h = 120, width = 30, ca = 1.3, gamma = 1.2, xi = 1.8, q0 = 0.5;
        const int n = 400;
        var dz = h / n;
        var nodes = Enumerable.Range(1, n).Select(i => (i - 0.5) * dz)
            .Select(z => new DynamicWindNode(z, width * dz, 1, ca, Math.Pow(z / h, gamma))).ToList();
        var f = Wind.Discrete(nodes, q0, TerrainCategory.IV, xi);
        foreach (var i in new[] { 40, 200, 399 })
        {
            var expected = Wind.ContinuousPressure(nodes[i].Z, h, q0, TerrainCategory.IV, gamma, xi) * ca;
            Assert.Equal(1, f.Total[i] / nodes[i].Area / expected, 2);
        }
    }

    [Fact]
    public void EditionWithoutDynamicDataIsRefused() =>
        Assert.Throws<NotSupportedException>(() => new DynamicWind(Nbr6123.Edition1988));
}
