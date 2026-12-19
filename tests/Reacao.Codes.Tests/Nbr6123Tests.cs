using Reacao.Codes.Nbr;

namespace Reacao.Codes.Tests;

/// <summary>
/// ABNT NBR 6123:1988 (Errata 1, 2013): fatores S1, S2, S3, pressão dinâmica e coeficientes de paredes e de pressão
/// interna. Os valores esperados vêm das tabelas da norma (Tabela 2, valores de S2 já tabelados; Tabela 3; Tabela 4)
/// ou da conta à mão com as expressões de 4.2, 5.2 e 5.3, mostrada no comentário.
/// </summary>
public class Nbr6123Tests
{
    private static readonly Nbr6123 Code = Nbr6123.Edition1988;

    /// <summary>A situação dos dados é travada: mudar para "conferida" tem de ser um ato consciente (ADR 0041).</summary>
    [Fact]
    public void DataArePendingReview()
    {
        Assert.Equal("NBR6123:1988", Code.Id);
        Assert.Equal(DataStatus.PendingReview, Code.Status);
        Assert.Contains("conferir", Code.DataSource);
    }

    /// <summary>
    /// NBR 6123:1988, Tabela 2 (S2 tabelado): categoria II, classe A, z = 10 m → 1,00; categoria IV, classe B,
    /// z = 10 m → 0,83; categoria V, classe C, z = 10 m → 0,67; categoria I, classe A, z = 100 m → 1,26; categoria III, classe B, z = 30 m → 1,03.
    /// </summary>
    [Theory]
    [InlineData(TerrainCategory.II, BuildingClass.A, 10, 1.00)]
    [InlineData(TerrainCategory.IV, BuildingClass.B, 10, 0.83)]
    [InlineData(TerrainCategory.V, BuildingClass.C, 10, 0.67)]
    [InlineData(TerrainCategory.I, BuildingClass.A, 100, 1.26)]
    [InlineData(TerrainCategory.III, BuildingClass.B, 30, 1.03)]
    public void S2MatchesTabulatedValues(TerrainCategory category, BuildingClass cls, double z, double expected)
    {
        var s2 = Code.S2(category, cls, z);
        Assert.Equal(expected, s2.Value, 2);
        Assert.Equal("5.3", s2.Source.Item);
    }

    [Fact]
    public void S2RejectsHeightAboveGradient() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Code.S2(TerrainCategory.I, BuildingClass.A, 251));

    /// <summary>Classe pela maior dimensão (5.3.2): 20 m é A, 20,1 m é B, 50 m é B, 51 m é C.</summary>
    [Fact]
    public void ClassByLargestDimension()
    {
        Assert.Equal(BuildingClass.A, Code.ClassFor(20));
        Assert.Equal(BuildingClass.B, Code.ClassFor(20.1));
        Assert.Equal(BuildingClass.B, Code.ClassFor(50));
        Assert.Equal(BuildingClass.C, Code.ClassFor(51));
    }

    /// <summary>
    /// S1 no topo do talude (5.2): z = 10 m, d = 20 m, θ = 10° →
    /// 1 + (2,5 − 0,5)·tg 7° = 1 + 2·0,12278 = 1,2456. θ = 45° → 1 + 2·0,31 = 1,62. θ ≤ 3° → 1.
    /// Entre 17° e 45°: θ = 31° fica no meio, (1 + 2·tg 14°) e 1,62 → (1,49867 + 1,62)/2 = 1,55934.
    /// </summary>
    [Fact]
    public void S1OnSlope()
    {
        Assert.Equal(1.2456, Code.S1Slope(10, 20, 10).Value, 4);
        Assert.Equal(1.62, Code.S1Slope(10, 20, 45).Value, 4);
        Assert.Equal(1.0, Code.S1Slope(10, 20, 2).Value);
        Assert.Equal(1.55934, Code.S1Slope(10, 20, 31).Value, 4);
        Assert.Equal(1.0, Code.S1Slope(60, 20, 30).Value);
        Assert.Equal(0.9, Code.S1ProtectedValley().Value);
    }

    /// <summary>Tabela 3: grupos 1 a 5 → 1,10; 1,00; 0,95; 0,88; 0,83.</summary>
    [Fact]
    public void S3Groups()
    {
        Assert.Equal(new[] { 1.10, 1.00, 0.95, 0.88, 0.83 }, Enumerable.Range(1, 5).Select(g => Code.S3(g).Value));
        Assert.Throws<ArgumentOutOfRangeException>(() => Code.S3(6));
    }

    /// <summary>
    /// 4.2: V0 = 30 m/s, S1 = 1, categoria IV, classe B, z = 10 m, grupo 2 →
    /// Vk = 30·1·0,833·1 = 24,99 m/s; q = 0,613·24,99² = 382,8 N/m² = 0,3828 kN/m².
    /// </summary>
    [Fact]
    public void CharacteristicSpeedAndDynamicPressure()
    {
        var vk = Code.CharacteristicSpeed(30, 1, Code.S2(TerrainCategory.IV, BuildingClass.B, 10).Value, Code.S3(2).Value);
        Assert.Equal(24.99, vk, 2);
        Assert.Equal(0.3828, Code.DynamicPressure(vk), 4);
        Assert.Throws<ArgumentOutOfRangeException>(() => Code.CharacteristicSpeed(55, 1, 1, 1));
    }

    /// <summary>
    /// Tabela 4: galpão 10 × 30 m com 6 m de altura (h/b = 0,6; a/b = 3) → linha 1/2 &lt; h/b ≤ 3/2, a/b de 2 a 4:
    /// α = 0°: −0,9 / −0,4 / +0,7 / −0,3; α = 90°: +0,7 / −0,6 / −0,9 / −0,5; Cpe médio −1,1.
    /// </summary>
    [Fact]
    public void WallsOfRectangularBuilding()
    {
        var c = Code.Coefficients.Walls(6, 10, 30);
        Assert.Equal(new[] { -0.9, -0.4, 0.7, -0.3, 0.7, -0.6, -0.9, -0.5 }, new[] { c.A1B1, c.A2B2, c.C0, c.D0, c.A90, c.B90, c.C1D1, c.C2D2 });
        Assert.Equal(-1.1, c.LocalMean);
        Assert.Equal("Tabela 4", c.Source.Table);
    }

    /// <summary>Tabela 4, a/b = 1,75 (entre 3/2 e 2) com h/b ≤ 1/2: D a 0° interpola −0,4 e −0,3 → −0,35.</summary>
    [Fact]
    public void WallsInterpolateBetweenAspectRatios()
    {
        var c = Code.Coefficients.Walls(4, 10, 17.5);
        Assert.Equal(-0.35, c.D0, 3);
        Assert.Equal(-0.95, c.LocalMean, 3);
        Assert.Throws<ArgumentOutOfRangeException>(() => Code.Coefficients.Walls(70, 10, 20));
    }

    /// <summary>
    /// 6.2: duas faces opostas permeáveis → +0,2 e −0,3; quatro faces → −0,3 e 0; abertura dominante a barlavento
    /// com razão 2 → +0,5 e razão 2,5 → (0,5 + 0,6)/2 = +0,55; razão 8 → +0,8; em zona de sucção, o Ce da zona.
    /// </summary>
    [Fact]
    public void InternalPressure()
    {
        var c = Code.Coefficients;
        Assert.Equal(new[] { 0.2, -0.3 }, c.InternalPressure(Permeability.TwoOppositeFaces));
        Assert.Equal(new[] { -0.3, 0.0 }, c.InternalPressure(Permeability.FourFaces));
        Assert.Equal(new[] { 0.5 }, c.InternalPressure(Permeability.DominantOpeningWindward, 2));
        Assert.Equal(new[] { 0.55 }, c.InternalPressure(Permeability.DominantOpeningWindward, 2.5));
        Assert.Equal(new[] { 0.8 }, c.InternalPressure(Permeability.DominantOpeningWindward, 8));
        Assert.Equal(new[] { -0.9 }, c.InternalPressure(Permeability.DominantOpeningSuction, zoneCe: -0.9));
    }
}
