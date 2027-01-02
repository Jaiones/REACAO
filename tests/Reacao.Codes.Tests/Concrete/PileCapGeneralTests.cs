using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Core.Model;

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

    [Fact]
    public void Strut_at_the_pile_widens_up_to_the_reinforcement()
    {
        // Araújo, Projeto Estrutural de Edifícios de Concreto Armado, 4ª ed., 2021, item 9.4, bloco do P3 (p. 225 a 228): pilar
        // 50 × 20, quatro estacas φ20 a cada 60 cm, h 50, d 43, C25. k = (1 + 2·7/20)² = 2,89; com 471 kN na estaca, σ = 0,89
        // contra 0,60·αv·fcd = 0,964 kN/cm²: 0,93 (0,95 no livro, em serviço e com o coeficiente arredondado).
        var (c25, area) = (new ConcreteDesignParameters(25), Math.PI * 0.01);
        (double, double)[] piles = [(0.3, 0.3), (-0.3, 0.3), (-0.3, -0.3), (0.3, -0.3)];
        var g = PileCapGeneral.Design(piles, [471, 471, 471, 471], 0.5, 0.2, 0.43, area, c25, 0.07);
        Assert.Equal(0.93, g.StressAtPile[0] / g.LimitAtPile, 0.02); // o livro arredonda z de 36,6 para 36 cm
        var plain = PileCapGeneral.Design(piles, [471, 471, 471, 471], 0.5, 0.2, 0.43, area, c25);
        Assert.True(plain.StressAtPile[0] > 2 * plain.LimitAtPile);
        // Junto ao pilar e nos tirantes nada muda; o alargamento para em quatro vezes a área; Blévot usa a mesma conta.
        Assert.Equal((plain.StressAtColumn, plain.TieX, plain.TieY), (g.StressAtColumn, g.TieX, g.TieY));
        Assert.Equal(500 / (4 * area), PileCap.StressAtPile(500, 0, 0.43, area, 0.20), 6);
        var four = PileCap.Design(4, 0.6 * Math.Sqrt(2), 0.4 * Math.Sqrt(2) / 4, 1884, 0.43, 0.16, area, c25, spread: 0.07);
        var same = PileCapGeneral.Design([(0.6, 0.6), (-0.6, 0.6), (-0.6, -0.6), (0.6, -0.6)], [471, 471, 471, 471], 0.4, 0.4, 0.43, area, c25, 0.07);
        Assert.Equal(same.StressAtPile[0], four.StressAtPile, 6);
        Assert.False(ConcreteCriteria.Default.PileStrutSpread);
        Assert.True(ConcreteCriteria.FromOptions(new Dictionary<string, string> { [ConcreteCriteriaKeys.PileStrutSpread] = "true" }).PileStrutSpread);
    }

    [Fact]
    public void Strut_spread_at_the_pile_stops_at_the_cap_face()
    {
        // Quatro estacas φ 30 a cada 90 cm, d' = 5 + 1 = 6 cm. Com 10 cm da estaca à face, alarga os 6; com 2 cm, só 2:
        // a tensão cresce ((30 + 12)/(30 + 4))² = 1,526.
        double Use(double side)
        {
            var f = new Foundation(1, FoundationKind.PileCap, [new FoundationColumn(1, 0.3, 0.3)], side, side, 0.6, 0.05, 25_000)
            {
                Piles = [new(0.45, 0.45), new(-0.45, 0.45), new(-0.45, -0.45), new(0.45, -0.45)], PileDiameter = 0.3, PileCapacity = 1000,
            };
            return FoundationDesigner.Check(f, _ => [new("ELU", true, 1600)], _ => (0, 0), ConcreteCriteria.Default with { PileStrutSpread = true }).Checks.Single(c => c.Id == "BIELA_ESTACA")
                .Trail.Symbols.Single(s => s.Name == "σ").Value;
        }

        Assert.Equal(Math.Pow(42 / 34.0, 2), Use(1.24) / Use(1.40), 1e-6);
    }

    [Fact]
    public void ARectangularColumnOnFourPilesUsesEachOfItsSides()
    {
        // Pilar 20 × 80 em quatro estacas a 1,20 m, d = 0,64 m: por fila, T = (Nd/4)·(0,6 − lado/4)/d; duas filas em cada direção.
        // Em a (80 cm) o braço é 0,40 m, e em b (20 cm), 0,55 m; pelo menor lado eram 0,55 m nas duas.
        var f = new Foundation(1, FoundationKind.PileCap, [new(1, 0.8, 0.2)], 1.8, 1.8, 0.7, 0.05, 30_000)
        { Piles = [new(0.6, 0.6), new(-0.6, 0.6), new(-0.6, -0.6), new(0.6, -0.6)], PileDiameter = 0.4, PileCapacity = 600, FillHeight = 0 };
        var r = FoundationDesigner.Check(f, _ => [new("ELS", false, 1000), new("ELU", true, 1400)], _ => (0, 0));
        double As(string name) => r.Checks.Single(c => c.Id == "BIELA_PILAR").Trail.Symbols.Single(x => x.Name == name).Value;
        Assert.Equal(2 * 350 * 0.40 / 0.64 / (50 / 1.15), As("As,x"), 9);
        Assert.Equal(2 * 350 * 0.55 / 0.64 / (50 / 1.15), As("As,y"), 9);
        // Com barras gravadas nos lados, segue o anel, que as confere.
        var sides = FoundationDesigner.Check(f with { Bars = [new(CapBars.Sides, 0.02, 20)] }, _ => [new("ELS", false, 1000), new("ELU", true, 1400)], _ => (0, 0));
        Assert.Contains(sides.Checks, c => c.Id == "ARMADURA_ADOTADA");
        Assert.DoesNotContain(sides.Notes, n => n.Id == "MALHA_NAO_VERIFICADA");
    }
}
