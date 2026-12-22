using Reacao.Codes.Nbr;

namespace Reacao.Codes.Tests.Wind;

/// <summary>
/// Mudança de rugosidade do terreno (5.5 da ABNT NBR 6123:2023, p. 17–18, z0 da Tabela 5): perfil de S2 a x = 500 m
/// a sotavento da linha de mudança, entre as categorias I (z0 = 0,005 m) e IV (z0 = 1,0 m), classe B.
/// </summary>
public class WindRoughnessChangeTests
{
    private static readonly Nbr6123 Code = Nbr6123.Edition2023;

    private static double S2(TerrainCategory c, double z) => Code.S2(c, BuildingClass.B, z).Value;

    private static double Changed(TerrainCategory far, TerrainCategory local, double z) =>
        Code.S2AfterRoughnessChange(far, local, 500, BuildingClass.B, z).Value;

    /// <summary>
    /// De I para IV (5.5.1): A = 0,63 − 0,03·ln(1/0,005), zx = A·1·500^0,8 ≈ 68,0 m, zi = 0,36·500^0,75 ≈ 38,1 m.
    /// Acima de zx o perfil da I, abaixo de zi o da IV, entre os dois a reta.
    /// </summary>
    [Fact]
    public void TowardsRougherTerrain()
    {
        var a = 0.63 - 0.03 * Math.Log(1.0 / 0.005);
        var zx = a * Math.Pow(500, 0.8);
        var zi = 0.36 * Math.Pow(500, 0.75);
        Assert.InRange(zx, 67.9, 68.1);
        Assert.InRange(zi, 38.0, 38.2);
        Assert.Equal(S2(TerrainCategory.I, 100), Changed(TerrainCategory.I, TerrainCategory.IV, 100), 12);
        Assert.Equal(S2(TerrainCategory.IV, 20), Changed(TerrainCategory.I, TerrainCategory.IV, 20), 12);
        var mid = (zi + zx) / 2;
        Assert.Equal((S2(TerrainCategory.IV, zi) + S2(TerrainCategory.I, zx)) / 2, Changed(TerrainCategory.I, TerrainCategory.IV, mid), 12);
    }

    /// <summary>
    /// De IV para I (5.5.2): A = 0,73 − 0,03·ln(200), zx = A·0,005·(500/0,005)^0,8 ≈ 28,6 m. Abaixo de zx vale o da I,
    /// limitado ao S2 da IV em zx; acima, o da IV.
    /// </summary>
    [Fact]
    public void TowardsSmootherTerrain()
    {
        var zx = (0.73 - 0.03 * Math.Log(200)) * 0.005 * Math.Pow(500 / 0.005, 0.8);
        Assert.InRange(zx, 28.4, 28.7);
        Assert.Equal(Math.Min(S2(TerrainCategory.I, 10), S2(TerrainCategory.IV, zx)), Changed(TerrainCategory.IV, TerrainCategory.I, 10), 12);
        Assert.True(S2(TerrainCategory.I, 10) > S2(TerrainCategory.IV, zx)); // o limite age aqui
        Assert.Equal(S2(TerrainCategory.IV, 40), Changed(TerrainCategory.IV, TerrainCategory.I, 40), 12);
        Assert.Equal(S2(TerrainCategory.III, 15), Code.S2AfterRoughnessChange(TerrainCategory.III, TerrainCategory.III, 500, BuildingClass.B, 15).Value, 12);
    }
}
