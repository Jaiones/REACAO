using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;

namespace Reacao.Codes.Tests.Wind;

/// <summary>
/// Desprendimento de vórtices (Seção 10 da ABNT NBR 6123:2023, p. 73–78). Chaminé de 40 m, d0 = 2 m, f1 = 0,8 Hz:
/// Vcr = 0,8·2/0,20 = 8 m/s, Re = 70 000·8·2 = 1,12·10⁶ &gt; 10⁶, então C = 0,0208 e Ka0 = 1,2 (Tabela 34, Vcr &lt; 11 m/s).
/// Valores de conferência calculados à parte com as fórmulas de 10.4.
/// </summary>
public class VortexSheddingTests
{
    private static readonly VortexShedding V = new(Nbr6123.Edition2023);

    [Fact]
    public void StrouhalTable33()
    {
        Assert.Equal(0.20, V.StrouhalCircle);
        Assert.Equal(0.16, V.StrouhalPlate(true));
        Assert.Equal(0.15, V.StrouhalPlate(false));
        Assert.Equal(0.12, V.StrouhalRectangle(0.3));
        Assert.Equal(0.075, V.StrouhalRectangle(1.75), 12);
        Assert.Equal(0.105, V.StrouhalRectangle(3.25), 12);
        Assert.Equal(0.09, V.StrouhalRectangle(12));
        // Perfis da Tabela 33 (NBR 6123:2023, PDF p. 87): pontos da tabela e interpolação linear entre eles.
        Assert.Equal(0.11, V.StrouhalSection(StrouhalSection.IWindAlongWeb, 1.5), 12);
        Assert.Equal(0.125, V.StrouhalSection(StrouhalSection.IWindAlongWeb, 1.75), 12);
        Assert.Equal(0.14, V.StrouhalSection(StrouhalSection.IWindAlongFlanges, 3), 12);
        Assert.Equal(0.14, V.StrouhalSection(StrouhalSection.ChannelWindAlongFlanges, 2), 12);
        Assert.Equal(0.14, V.StrouhalSection(StrouhalSection.TeeWindAlongStem, 0.75), 12);
        Assert.Equal(0.08, V.StrouhalSection(StrouhalSection.TeeWindAlongStem, 2), 12);
        Assert.Equal(0.13, V.StrouhalSection(StrouhalSection.EqualAngle, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => V.StrouhalSection(StrouhalSection.IWindAlongWeb, 3));
    }

    [Fact]
    public void CriterionAndExemption()
    {
        Assert.True(V.NeedsCheck(40, 2));
        Assert.False(V.NeedsCheck(10, 2));
        // V0 = 30, S1 = 1, S3 = 1, categoria II (bm = 1,0, p = 0,15) a 40 m: 30·0,69·4^0,15 = 25,1 m/s; 1,25 × isso ≈ 31,4.
        var mean = V.MeanSpeed(30, 1, 1, TerrainCategory.II, 40);
        Assert.Equal(30 * 0.69 * Math.Pow(4, 0.15), mean, 9);
        Assert.False(V.Exempt(8, 30, 1, 1, TerrainCategory.II, 40));
        Assert.True(V.Exempt(32, 30, 1, 1, TerrainCategory.II, 40));
    }

    /// <summary>
    /// mm = 2 000 kg/m, ζ = 0,01: K = 20/(1,226·4·1,2) = 3,3986; σy/d0 = 0,0033937 (a fórmula simplificada de K &gt; 1,05
    /// dá 0,0033938); gy = 1,4 + 1,6·arctan(0,75·K⁴) = 3,8973; ŷ = 0,026452 m; FL = (2π·0,8)²·2 000·ŷ = 1,3367 kN/m.
    /// </summary>
    [Fact]
    public void CircularChimney()
    {
        var r = V.CircularResponse(0.8, 2, 40, 2000, 0.01);
        Assert.Equal(1.12e6, r.Reynolds, 3);
        Assert.Equal((0.0208, 1.2), (r.C, r.Ka0));
        Assert.Equal(3.39859, r.K, 5);
        Assert.Equal(0.0033937, r.SigmaOverDiameter, 7);
        Assert.Equal(3.89728, r.PeakFactor, 5);
        Assert.Equal(0.026452, r.PeakDisplacement, 6);
        Assert.Equal(1.3367, r.EquivalentLoad, 4);

        // Pouco amortecida (mm = 300, ζ = 0,005): K = 0,2549 e σy/d0 = 0,34564, perto do limite √(αℓ²(1 − K)) = 0,34528.
        var weak = V.CircularResponse(0.8, 2, 40, 300, 0.005);
        Assert.Equal(0.34564, weak.SigmaOverDiameter, 5);
    }

    /// <summary>Scruton (10.5): massa constante, me = m; Sc = 4π·m·ζ/(ρ·ℓ1²).</summary>
    [Fact]
    public void ScrutonNumber()
    {
        var me = VortexShedding.EquivalentMass([(0, 50_000, 0), (50, 50_000, 0.5), (100, 50_000, 1)]);
        Assert.Equal(50_000, me, 6);
        var sc = V.Scruton(me, 0.01, 30);
        Assert.Equal(4 * Math.PI * 50_000 * 0.01 / (1.226 * 900), sc, 9);
        Assert.True(sc < V.ScrutonMinimum);
    }
}
