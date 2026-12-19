using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;

namespace Reacao.Codes.Tests.Wind;

/// <summary>
/// Fator dinâmico ξ (Figuras 20 a 24) e coeficiente C2 (Figura 25) da ABNT NBR 6123:2023, 9.4.3, digitalizados das
/// figuras (curvas de ℓ1/h = 0). Os valores esperados são leituras diretas das figuras, com a tolerância da leitura.
/// </summary>
public class DynamicFactorTests
{
    private static readonly DynamicWind Wind = new(Nbr6123.Edition2023);
    private static readonly TerrainCategory[] Categories = Enum.GetValues<TerrainCategory>();
    private static readonly double[] Heights = [25, 50, 100, 200];

    /// <summary>Abscissa das figuras: V̄p/(f·L) com L = 1 800 m; 27,6/(0,5·1800) = 0,030667.</summary>
    [Fact]
    public void ReducedSpeedUsesL1800() => Assert.Equal(0.030667, Wind.ReducedSpeed(27.6, 0.5), 6);

    /// <summary>
    /// Pontas das curvas contínuas lidas nas figuras: Fig. 20a (Cat. I, ζ = 1 %) h = 25 m → 3,24 em 0,15 e 1,25 em 0,01;
    /// Fig. 24a (Cat. V, ζ = 1 %) h = 25 m → 12,75 em 0,15; Fig. 22b (Cat. III, ζ = 2 %) h = 200 m → 3,00 em 0,15.
    /// </summary>
    [Theory]
    [InlineData(TerrainCategory.I, 0.01, 25, 0.15, 3.24, 0.05)]
    [InlineData(TerrainCategory.I, 0.01, 25, 0.01, 1.25, 0.05)]
    [InlineData(TerrainCategory.V, 0.01, 25, 0.15, 12.75, 0.15)]
    [InlineData(TerrainCategory.III, 0.02, 200, 0.15, 3.00, 0.05)]
    public void MatchesFigureReadings(TerrainCategory cat, double zeta, double h, double x, double expected, double tol) =>
        Assert.InRange(Wind.DynamicFactor(cat, zeta, h, x), expected - tol, expected + tol);

    /// <summary>
    /// Forma das famílias de curvas: ξ cresce com V̄p/(fL), cai com h e com ζ, e cresce da Categoria I para a V
    /// (Figuras 20 a 24).
    /// </summary>
    [Fact]
    public void CurvesHaveTheFigureShape()
    {
        var xs = Enumerable.Range(0, 15).Select(k => 0.01 + 0.01 * k).ToArray();
        foreach (var cat in Categories)
            foreach (var zeta in new[] { 0.01, 0.02 })
                foreach (var h in Heights)
                {
                    var v = xs.Select(x => Wind.DynamicFactor(cat, zeta, h, x)).ToArray();
                    for (var i = 1; i < v.Length; i++) Assert.True(v[i] >= v[i - 1], $"{cat} ζ={zeta} h={h}: não cresce em {xs[i]}");
                    if (h > 25) Assert.True(v[^1] < Wind.DynamicFactor(cat, zeta, h / 2, 0.15), $"{cat} ζ={zeta}: ξ não cai com h");
                    if (zeta == 0.01) Assert.True(v[^1] > Wind.DynamicFactor(cat, 0.02, h, 0.15), $"{cat} h={h}: ξ não cai com ζ");
                }
        for (var c = 1; c < Categories.Length; c++)
            Assert.True(Wind.DynamicFactor(Categories[c], 0.01, 50, 0.05) > Wind.DynamicFactor(Categories[c - 1], 0.01, 50, 0.05));
    }

    /// <summary>Interpolação linear em h e em ζ (9.4.3 admite interpolar); ζ acima de 2 % usa a curva de 2 %.</summary>
    [Fact]
    public void InterpolatesInHeightAndDamping()
    {
        var a = Wind.DynamicFactor(TerrainCategory.II, 0.01, 50, 0.07);
        var b = Wind.DynamicFactor(TerrainCategory.II, 0.01, 100, 0.07);
        Assert.Equal((a + b) / 2, Wind.DynamicFactor(TerrainCategory.II, 0.01, 75, 0.07), 9);
        var c = Wind.DynamicFactor(TerrainCategory.II, 0.02, 50, 0.07);
        Assert.Equal((a + c) / 2, Wind.DynamicFactor(TerrainCategory.II, 0.015, 50, 0.07), 9);
        Assert.Equal(c, Wind.DynamicFactor(TerrainCategory.II, 0.03, 50, 0.07), 9);
    }

    /// <summary>Fora dos gráficos o método recusa e o projetista informa ξ: h &lt; 25 m, ζ &lt; 1 %, V̄p/(fL) &gt; 0,15.</summary>
    [Fact]
    public void RefusesOutsideTheFigures()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Wind.DynamicFactor(TerrainCategory.II, 0.01, 20, 0.05));
        Assert.Throws<ArgumentOutOfRangeException>(() => Wind.DynamicFactor(TerrainCategory.II, 0.008, 50, 0.05));
        Assert.Throws<ArgumentOutOfRangeException>(() => Wind.DynamicFactor(TerrainCategory.II, 0.01, 50, 0.2));
        Assert.Throws<ArgumentOutOfRangeException>(() => Wind.SecondModeCorrection(250, 0.05));
    }

    /// <summary>
    /// Figura 25: as quatro curvas partem juntas de C2 ≈ 1,54 em 0,01; h = 200 m tem máximo ≈ 1,90 perto de 0,09 e
    /// termina ≈ 1,87; h = 25 m termina ≈ 1,29 em 0,15 (eixo de 0,25 em 0,25, os rótulos 1,8 e 1,3 são 1,75 e 1,25).
    /// </summary>
    [Fact]
    public void SecondModeCorrectionMatchesFigure25()
    {
        foreach (var h in Heights) Assert.InRange(Wind.SecondModeCorrection(h, 0.01), 1.51, 1.57);
        Assert.InRange(Wind.SecondModeCorrection(200, 0.09), 1.87, 1.93);
        Assert.InRange(Wind.SecondModeCorrection(200, 0.15), 1.84, 1.90);
        Assert.InRange(Wind.SecondModeCorrection(25, 0.15), 1.26, 1.32);
        Assert.True(Wind.SecondModeCorrection(25, 0.10) < Wind.SecondModeCorrection(50, 0.10));
    }

    /// <summary>
    /// Curvas de ℓ1/h &gt; 0 (tracejada e pontilhada), lidas nas figuras: Fig. 20a h = 25 m em 0,15 → 3,15 (ℓ1/h = 0,5) e
    /// 3,02 (ℓ1/h ≥ 1); Fig. 22a h = 200 m em 0,15 → 3,94 (0,1) e 3,45 (≥ 0,4). Entre os nós interpola em ℓ1/h.
    /// </summary>
    [Fact]
    public void ReducedCurvesMatchFigureReadings()
    {
        Assert.InRange(Wind.DynamicFactor(TerrainCategory.I, 0.01, 25, 0.15, 0.5), 3.10, 3.20);
        Assert.InRange(Wind.DynamicFactor(TerrainCategory.I, 0.01, 25, 0.15, 1.0), 2.97, 3.07);
        Assert.Equal(Wind.DynamicFactor(TerrainCategory.I, 0.01, 25, 0.15, 1.0), Wind.DynamicFactor(TerrainCategory.I, 0.01, 25, 0.15, 3.0), 9);
        Assert.InRange(Wind.DynamicFactor(TerrainCategory.III, 0.01, 200, 0.15, 0.1), 3.89, 3.99);
        Assert.InRange(Wind.DynamicFactor(TerrainCategory.III, 0.01, 200, 0.15, 0.4), 3.40, 3.50);
        var a = Wind.DynamicFactor(TerrainCategory.I, 0.01, 25, 0.10, 0.5);
        var b = Wind.DynamicFactor(TerrainCategory.I, 0.01, 25, 0.10, 1.0);
        Assert.Equal((a + b) / 2, Wind.DynamicFactor(TerrainCategory.I, 0.01, 25, 0.10, 0.75), 9);
    }

    /// <summary>
    /// ξ nunca cresce com ℓ1/h (Categorias I a IV, de 0,06 a 0,15); abaixo de 0,06 e na Categoria V vale a curva de
    /// ℓ1/h = 0, a favor da segurança.
    /// </summary>
    [Fact]
    public void ReducedCurvesNeverExceedTheSolidOne()
    {
        foreach (var cat in Categories.Take(4))
            foreach (var zeta in new[] { 0.01, 0.02 })
                foreach (var h in Heights)
                    for (var x = 0.06; x <= 0.15 + 1e-9; x += 0.01)
                    {
                        var prev = Wind.DynamicFactor(cat, zeta, h, x);
                        foreach (var l in new[] { 0.1, 0.2, 0.4, 0.6, 1.0 })
                        {
                            var v = Wind.DynamicFactor(cat, zeta, h, x, l);
                            Assert.True(v <= prev + 1e-9, $"{cat} ζ={zeta} h={h} x={x:0.00} ℓ1/h={l}");
                            prev = v;
                        }
                    }
        Assert.Equal(Wind.DynamicFactor(TerrainCategory.II, 0.01, 50, 0.05), Wind.DynamicFactor(TerrainCategory.II, 0.01, 50, 0.05, 0.8), 9);
        Assert.Equal(Wind.DynamicFactor(TerrainCategory.V, 0.01, 50, 0.10), Wind.DynamicFactor(TerrainCategory.V, 0.01, 50, 0.10, 0.8), 9);
    }
}
