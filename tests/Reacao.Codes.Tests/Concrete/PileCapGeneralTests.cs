using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Foundations;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>Bloco com estacas em qualquer arranjo: no polígono regular volta ao modelo de Blévot já testado.</summary>
public class PileCapGeneralTests
{
    private static readonly ConcreteDesignParameters C = new(30);

    [Fact]
    public void FourPilesInSquareMatchBlevot()
    {
        // Quatro estacas a ±0,6 m, pilar 40 × 40, Nd = 2000 kN, d = 0,75 m. No Blévot, r = 0,6·√2 e c = ap·√2/4; cada lado
        // tem um tirante e a tração total numa direção é a de dois lados.
        (double, double)[] piles = [(0.6, 0.6), (-0.6, 0.6), (-0.6, -0.6), (0.6, -0.6)];
        var area = Math.PI * 0.4 * 0.4 / 4;
        var g = PileCapGeneral.Design(piles, [500, 500, 500, 500], 0.4, 0.4, 0.75, area, C);
        var b = PileCap.Design(4, 0.6 * Math.Sqrt(2), 0.4 * Math.Sqrt(2) / 4, 2000, 0.75, 0.16, area, C);
        Assert.All(g.TanTheta, t => Assert.Equal(b.TanTheta, t, 9));
        Assert.All(g.StressAtPile, s => Assert.Equal(b.StressAtPile, s, 6));
        Assert.Equal(b.StressAtColumn, g.StressAtColumn, 6);
        Assert.Equal(2 * b.TieForce, g.TieX, 9);
        Assert.Equal(2 * b.TieForce, g.TieY, 9);
    }

    [Fact]
    public void IrregularLayoutTakesTheWorseSide()
    {
        // Três estacas: duas à direita (x = 0,8) e uma à esquerda (x = −0,9), reações 400, 400 e 700 kN; d = 0,8, pilar 40 × 40.
        (double, double)[] piles = [(0.8, 0.5), (0.8, -0.5), (-0.9, 0)];
        var g = PileCapGeneral.Design(piles, [400, 400, 700], 0.4, 0.4, 0.8, 0.1, C);
        // Filas em x: y = 0,5 e y = −0,5 (350 kN cada) e y = 0 (só a da esquerda, 700 kN); três filas vezes a pior.
        var right = 400 * (0.8 - 0.1) / 0.8;
        var left = 700 * (0.9 - 0.1) / 0.8;
        Assert.Equal(3 * Math.Max(right, left), g.TieX, 9);
        // Filas em y: x = 0,8 (as duas da direita, 200 kN) e x = −0,9 (a da esquerda, sem tirante em y).
        Assert.Equal(2 * 400 * (0.5 - 0.1) / 0.8, g.TieY, 9);
        // Biela da estaca 1 parte de (0,1; 0,1): braço √(0,7² + 0,4²); a da estaca 3 de (−0,1; 0): braço 0,8.
        Assert.Equal(0.8 / Math.Sqrt(0.7 * 0.7 + 0.4 * 0.4), g.TanTheta[0], 9);
        Assert.Equal(1.0, g.TanTheta[2], 9);
        Assert.Throws<ArgumentException>(() => PileCapGeneral.Design(piles, [400, 400, -10], 0.4, 0.4, 0.8, 0.1, C));
    }

    [Fact]
    public void PileUnderTheColumnCarriesItsLoadStraightDown()
    {
        // Achado com o prédio do livro do Araújo (Projeto Estrutural de Edifícios de Concreto Armado, 4ª ed., 2021, cap. 9):
        // bloco de 5 estacas (quadrado ±0,45 m mais uma no centro) reprovava com aproveitamento infinito. Pilar 30 × 30,
        // d = 0,44 m, estacas φ20, Nd = 1623 kN igual nas cinco (R = 324,6 kN). Conta fechada do modelo do arquivo:
        // a do centro desce direto (biela vertical, R/Ae, sem tirante); as quatro de canto, Blévot com braço √2·(0,45 − 0,075).
        (double, double)[] piles = [(0.45, 0.45), (-0.45, 0.45), (-0.45, -0.45), (0.45, -0.45), (0, 0)];
        var area = Math.PI * 0.2 * 0.2 / 4;
        const double r = 1623.0 / 5;
        var g = PileCapGeneral.Design(piles, [r, r, r, r, r], 0.30, 0.30, 0.44, area, C);
        var tan = 0.44 / (Math.Sqrt(2) * 0.375);
        var sin2 = tan * tan / (1 + tan * tan);
        Assert.True(double.IsPositiveInfinity(g.TanTheta[4]));
        Assert.Equal(r / area, g.StressAtPile[4], 6);
        Assert.Equal(r / (area * sin2), g.StressAtPile[0], 6);
        Assert.Equal((4 * r / sin2 + r) / 0.09, g.StressAtColumn, 6);
        // Tirante em x: cada fila de canto, T·d = R·(0,45 − 0,075); três filas (a do centro também recebe barras).
        Assert.Equal(3 * r * 0.375 / 0.44, g.TieX, 9);
        Assert.Equal(g.TieX, g.TieY, 9);
        Assert.True(g.AnglesOk);
    }

    [Fact]
    public void WithMomentEachRowOfPilesGetsTheTieOfTheWorstRow()
    {
        // Conta fechada: quatro estacas em retângulo (±0,6; ±0,4), pilar 40 × 40, d = 0,5 m, reações de bloco rígido
        // 350 + 100·x/0,6 + 50·y/0,4 (momentos nos dois eixos): 500, 300, 400 e 200 kN. A soma do lado direito dá
        // (500 + 400)·0,5/0,5 = 900 kN, mas as barras saem divididas por igual entre as duas filas, e a fila de cima pede
        // 500·0,5/0,5 = 500 kN sozinha: Tx = 2 × 500. Em y: fila x = 0,6 pede 500·0,3/0,5 = 300 kN, Ty = 2 × 300.
        (double, double)[] piles = [(0.6, 0.4), (-0.6, 0.4), (0.6, -0.4), (-0.6, -0.4)];
        var g = PileCapGeneral.Design(piles, [500, 300, 400, 200], 0.4, 0.4, 0.5, 0.1, C);
        Assert.Equal(1000, g.TieX, 9);
        Assert.Equal(600, g.TieY, 9);
    }
}
