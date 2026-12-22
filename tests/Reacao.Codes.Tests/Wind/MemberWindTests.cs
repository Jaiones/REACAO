using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;

namespace Reacao.Codes.Tests.Wind;

/// <summary>
/// Seção 8 da ABNT NBR 6123:2023 (p. 52–58): Tabelas 26 a 28 e Figuras 12, 14 e 15. Os valores esperados são os da
/// norma (tabelas) ou pontos das figuras que caem em linhas da grade.
/// </summary>
public class MemberWindTests
{
    private static readonly MemberWind Bars = new(Nbr6123.Edition2023);

    [Fact]
    public void Edition1988HasNoBarData() =>
        Assert.Throws<NotSupportedException>(() => new MemberWind(Nbr6123.Edition1988));

    [Theory]
    [InlineData(FlatBarShape.Angle, 0, 1.9, 0.95)]
    [InlineData(FlatBarShape.Angle, 135, -1.8, -0.1)]
    [InlineData(FlatBarShape.AngleApex, 90, -1.9, -1.0)]
    [InlineData(FlatBarShape.Cross, 45, 0.85, 0.85)]
    [InlineData(FlatBarShape.Tee, 90, -1.6, 2.15)]
    [InlineData(FlatBarShape.Channel, 0, 2.05, 0)]
    [InlineData(FlatBarShape.DoubleI, 90, 0, 2.2)]
    [InlineData(FlatBarShape.NarrowI, 90, 0.5, 0.9)]
    [InlineData(FlatBarShape.WideI, 45, 1.5, 1.5)]
    [InlineData(FlatBarShape.Plate, 0, 2.0, 0)]
    [InlineData(FlatBarShape.Rectangle, 90, 0, 0.75)]
    [InlineData(FlatBarShape.Square, 45, 1.55, 1.55)]
    public void FlatBarMatchesTable26(FlatBarShape shape, double alpha, double cx, double cy)
    {
        var (x, y, src) = Bars.FlatBar(shape, alpha);
        Assert.Equal(cx, x, 1e-12);
        Assert.Equal(cy, y, 1e-12);
        Assert.Equal("Tabela 26", src.Table);
    }

    [Fact]
    public void FlatBarInterpolatesAndRefusesMissingAngles()
    {
        Assert.Equal(1.85, Bars.FlatBar(FlatBarShape.Angle, 22.5).Cx, 1e-12);
        Assert.Throws<ArgumentOutOfRangeException>(() => Bars.FlatBar(FlatBarShape.Square, 135));
    }

    /// <summary>Tabela 27: Re = 70 000·Vk·d; tubo de 0,1 m a 40 m/s dá Re = 2,8·10⁵ (subcrítico).</summary>
    [Theory]
    [InlineData(40, 0.1, 1.2)]
    [InlineData(40, 0.2, 0.6)]
    [InlineData(40, 0.5, 0.7)]
    [InlineData(40, 1.0, 0.8)]
    public void CircularBarMatchesTable27(double vk, double d, double ca)
    {
        Assert.Equal(ca, Bars.CircularBar(vk, d));
        Assert.Equal(70000 * vk * d, Bars.Reynolds(vk, d), 1e-6);
    }

    [Fact]
    public void CircularRegimeSwitchesAtFirstLimit()
    {
        Assert.Equal(BarSection.CircularSubcritical, Bars.CircularRegime(40, 0.1));
        Assert.Equal(BarSection.CircularSupercritical, Bars.CircularRegime(40, 0.15));
    }

    [Theory]
    [InlineData(BarSection.FlatFaces, 20, 0.81)]
    [InlineData(BarSection.FlatFaces, 1, 0.62)]
    [InlineData(BarSection.CircularSubcritical, 50, 0.87)]
    [InlineData(BarSection.CircularSupercritical, 5, 0.80)]
    [InlineData(BarSection.FlatFaces, 30, 0.84)]
    [InlineData(BarSection.FlatFaces, 200, 0.975)]
    public void ReductionMatchesTable28(BarSection section, double ratio, double k) =>
        Assert.Equal(k, Bars.Reduction(section, ratio), 1e-12);

    /// <summary>8.1.3: um extremo obstruído dobra ℓ/c; dois extremos dão ℓ/c infinito.</summary>
    [Fact]
    public void ObstructedEnds()
    {
        Assert.Equal(0.81, Bars.Reduction(BarSection.FlatFaces, 10, obstructedEnds: 1), 1e-12);
        Assert.Equal(1.0, Bars.Reduction(BarSection.FlatFaces, 10, obstructedEnds: 2));
        Assert.Equal(1.0, Bars.Reduction(BarSection.FlatFaces, double.PositiveInfinity));
    }

    [Theory]
    [InlineData(0, 2.0)]
    [InlineData(0.2, 1.8)]
    [InlineData(0.6, 1.6)]
    [InlineData(0.9, 1.8)]
    [InlineData(1.0, 2.0)]
    public void PlaneLatticeMatchesFigure12(double phi, double ca) => Assert.Equal(ca, Bars.PlaneLattice(phi), 1e-12);

    [Theory]
    [InlineData(0.8, 6, 0.8)]
    [InlineData(0.6, 0.5, 0.2)]
    [InlineData(0.6, 0.2, 0.2)]
    [InlineData(0.7, 10, 1.0)]
    [InlineData(0.3, 3, 0.8)]
    [InlineData(0.05, 3, 1.0)]
    [InlineData(0.6, 2.5, 0.45)]
    public void ShieldingMatchesFigure14(double phi, double eOverH, double eta) =>
        Assert.Equal(eta, Bars.Shielding(phi, eOverH), 1e-12);

    [Fact]
    public void MultipleLatticesFormula() => Assert.Equal(1.6 * (1 + 2 * 0.5), MemberWind.MultipleLattices(1.6, 3, 0.5), 1e-12);

    [Theory]
    [InlineData(TowerSection.Square, 0, 3.6)]
    [InlineData(TowerSection.Square, 0.3, 2.5)]
    [InlineData(TowerSection.Square, 0.75, 1.8)]
    [InlineData(TowerSection.Triangle, 0.2, 2.6)]
    [InlineData(TowerSection.Triangle, 0.7, 1.7)]
    [InlineData(TowerSection.Triangle, 1.0, 2.0)]
    public void TowerMatchesFigure15(TowerSection section, double phi, double ca) =>
        Assert.Equal(ca, Bars.Tower(section, phi), 1e-12);

    [Fact]
    public void TowerAngleFactor()
    {
        Assert.Equal(1.08, Bars.TowerAngleFactor(TowerSection.Square, 10), 1e-12);
        Assert.Equal(1.16, Bars.TowerAngleFactor(TowerSection.Square, 30), 1e-12);
        Assert.Equal(1.08, Bars.TowerAngleFactor(TowerSection.Square, 80), 1e-12);
        Assert.Equal(1.0, Bars.TowerAngleFactor(TowerSection.Triangle, 30));
    }

    [Fact]
    public void PhiOutsideZeroToOneIsRefused() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Bars.PlaneLattice(1.2));

    /// <summary>
    /// Figura 13 (p. 56), reticulado plano de barras circulares, lida na escala log: 1,1 no subcrítico (até 2·10⁵ pela
    /// tracejada), 0,855 em 2,22·10⁵, e no supercrítico retas de 2,5·10⁵ a 2·10⁶ (φ ≤ 0,1: 0,50 → 0,66; φ = 0,6: 0,63 → 0,71).
    /// Em Re = 9·10⁵ a leitura direta da curva de φ ≤ 0,1 deu 0,599; a reta dá 0,50 + 0,16·log(3,6)/log(8) = 0,599.
    /// </summary>
    [Fact]
    public void Reticulado_de_barras_circulares_segue_a_Figura_13()
    {
        Assert.Equal(1.1, Bars.CircularPlaneLattice(0.3, 5e4), 9);
        Assert.Equal(1.1, Bars.CircularPlaneLattice(0.3, 2e5), 9);
        Assert.Equal(0.565, Bars.CircularPlaneLattice(0.35, 2.6e5 / 1.04), 3);
        Assert.Equal(0.599, Bars.CircularPlaneLattice(0.05, 9e5), 3);
        Assert.Equal(0.71, Bars.CircularPlaneLattice(0.6, 2e6), 9);
        Assert.Throws<ArgumentOutOfRangeException>(() => Bars.CircularPlaneLattice(0.7, 1e5));
        Assert.Throws<ArgumentOutOfRangeException>(() => Bars.CircularPlaneLattice(0.3, 3e6));
    }

    /// <summary>
    /// Torres de barras circulares, Figuras 16 e 17 (p. 59) e 18 (p. 60). Quadrada, vento na face: subcrítico 2,3 (φ ≤ 0,05)
    /// a 1,40 (φ = 0,6) até 1,2·10⁵; em 2·10⁶, 1,255 com φ = 0,6. Diagonal: subcrítico 2,4 a 1,85, cortado pela reta
    /// de (1,5·10⁵; 2,4) a (2,5·10⁵; 1,2): em 2·10⁵ vale 2,4 − 1,2·log(4/3)/log(5/3) = 1,724 para todo φ. Triangular:
    /// 1,5 até 1,5·10⁵ (tracejada), 1,2 em 2·10⁵, e em 2·10⁶ 1,155 com φ = 0,6.
    /// </summary>
    [Fact]
    public void Torres_de_barras_circulares_seguem_as_Figuras_16_a_18()
    {
        Assert.Equal(2.3, Bars.CircularTower(TowerWind.SquareFace, 0.03, 5e4), 9);
        Assert.Equal(1.75, Bars.CircularTower(TowerWind.SquareFace, 0.25, 1e5), 9);
        Assert.Equal(1.255, Bars.CircularTower(TowerWind.SquareFace, 0.6, 2e6), 9);
        Assert.Equal(2.05, Bars.CircularTower(TowerWind.SquareDiagonal, 0.2, 1e5), 9);
        Assert.Equal(1.724, Bars.CircularTower(TowerWind.SquareDiagonal, 0.2, 2e5), 3);
        Assert.Equal(1.724, Bars.CircularTower(TowerWind.SquareDiagonal, 0.6, 2e5), 3);
        Assert.Equal(1.70, Bars.CircularTower(TowerWind.SquareDiagonal, 0.6, 2e6), 9);
        Assert.Equal(1.5, Bars.CircularTower(TowerWind.TriangleVertex, 0.4, 1.5e5), 9);
        Assert.Equal(1.2, Bars.CircularTower(TowerWind.TriangleFace, 0.4, 2e5), 9);
        Assert.Equal(1.155, Bars.CircularTower(TowerWind.TriangleAlongFace, 0.6, 2e6), 9);
    }
}
