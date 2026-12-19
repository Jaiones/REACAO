using Reacao.Codes.Nbr;

namespace Reacao.Codes.Tests.Wind;

/// <summary>
/// Anexos A e B da ABNT NBR 6123:2023 (p. 87–92): S2 para qualquer intervalo de tempo pela Tabela A.1, conferido contra
/// valores da Tabela A.2; intervalo t = 7,5·Lt/Vt(h) (A.2); S3 probabilístico conferido contra a Tabela B.1.
/// </summary>
public class WindAnnexesTests
{
    private static readonly Nbr6123 Code = Nbr6123.Edition2023;

    /// <summary>
    /// Tabela A.2: valores arredondados a 0,01, conferidos com a fórmula de A.1 e a Tabela A.1. Perto da altura gradiente a
    /// Tabela A.2 difere da fórmula em até 0,01 (V, 300 s, 500 m: fórmula 1,164, tabela 1,17).
    /// </summary>
    [Theory]
    [InlineData(TerrainCategory.I, 3, 10, 1.10)]
    [InlineData(TerrainCategory.I, 600, 100, 1.06)]
    [InlineData(TerrainCategory.II, 3600, 300, 1.12)]
    [InlineData(TerrainCategory.II, 30, 50, 1.05)]
    [InlineData(TerrainCategory.III, 120, 200, 1.11)]
    [InlineData(TerrainCategory.IV, 60, 420, 1.25)]
    [InlineData(TerrainCategory.IV, 3600, 3, 0.37)]
    [InlineData(TerrainCategory.V, 3600, 10, 0.29)]
    [InlineData(TerrainCategory.V, 300, 500, 1.17)]
    public void S2ForIntervalMatchesTableA2(TerrainCategory cat, double t, double z, double expected) =>
        Assert.Equal(expected, Code.S2ForInterval(cat, t, z).Value, 0.0101);

    /// <summary>Nos intervalos de 3, 5 e 10 s o Anexo A coincide com as classes A, B e C do 5.3.3.</summary>
    [Fact]
    public void MatchesBuildingClasses()
    {
        Assert.Equal(Code.S2(TerrainCategory.III, BuildingClass.B, 37).Value, Code.S2ForInterval(TerrainCategory.III, 5, 37).Value, 9);
        Assert.Equal(Code.S2(TerrainCategory.I, BuildingClass.C, 80).Value, Code.S2ForInterval(TerrainCategory.I, 10, 80).Value, 9);
    }

    /// <summary>A.2: o t devolvido satisfaz t = 7,5·Lt/(S1·S2(t, h)·V0) e cai entre 3 s e 1 h.</summary>
    [Fact]
    public void IntervalIsAFixedPoint()
    {
        var (t, s2) = Code.IntervalFor(TerrainCategory.II, 100, 150, 40, 1);
        Assert.Equal(7.5 * 150 / (s2.Value * 40), t, 4);
        Assert.InRange(t, 15, 30);
        Assert.Throws<ArgumentOutOfRangeException>(() => Code.S2ForInterval(TerrainCategory.II, 2, 10));
    }

    /// <summary>Tabela B.1 (valores a 0,01) e o piso do grupo: Pm = 0,63 em 50 anos dá 1,00; 0,10 em 200 anos dá 1,77.</summary>
    [Theory]
    [InlineData(0.63, 50, 1.00)]
    [InlineData(0.10, 200, 1.77)]
    [InlineData(0.20, 100, 1.41)]
    [InlineData(0.90, 25, 0.95)] // fórmula dá 0,79; o grupo 4 (0,95) é o piso
    public void S3ProbabilisticMatchesTableB1(double pm, double years, double expected) =>
        Assert.Equal(expected, Code.S3Probabilistic(pm, years, 4).Value, 0.006);
}
