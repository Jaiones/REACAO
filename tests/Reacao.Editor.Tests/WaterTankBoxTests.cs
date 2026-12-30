using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

public sealed class WaterTankBoxTests
{
    /// <summary>
    /// J. M. de Araújo, Curso de Concreto Armado, 3. ed., 2010, v. 4, exemplo do cap. 5 (tabelas 5.8.2 a 5.8.5): 2,78 × 4,78 × 2,50 m, com tampa,
    /// fundo com 29 kN/m² (4 além da água). O livro prende as arestas; aqui as paredes esticam, e o fundo cede um pouco mais. A parede do livro
    /// leva 24 kN/m² no pé, e a água sozinha dá 25.
    /// </summary>
    [Fact]
    public void Moments_follow_the_book()
    {
        var r = WaterTankBox.Design(2.78, 4.78, 2.50, true, 0.15, 0.15, 0.03, 0.010, 25, 4);
        void Near(string item, double book, TankSide side, double tolerance)
        {
            TestContext.Current.TestOutputHelper!.WriteLine($"{item}: livro {book:0.00}, M {side.Moment:0.00}, N {side.Tension:0.0}, As {side.As * 1e4:0.00}, wk {side.Wk * 1000:0.000}");
            Assert.True(Math.Abs(side.Moment - book) <= tolerance * book, $"{item}: livro {book}, Reação {side.Moment}");
        }

        Near("fundo, vão curto", 10.55, r.Floor.OuterX, 0.1);
        Near("fundo, vão longo", 4.43, r.Floor.OuterY, 0.15);
        Near("aresta do fundo com a parede menor", 9.88, r.WallA.InnerY, 0.1);
        Near("aresta do fundo com a parede maior", 13.69, r.WallB.InnerY, 0.1);
        Near("parede maior, vertical", 2.82, r.WallB.OuterY, 0.1);
        Near("parede menor, vertical", 1.86, r.WallA.OuterY, 0.1);
        Near("aresta das paredes A", 3.27, r.WallA.InnerX, 0.13);
        Near("aresta das paredes B", 3.27, r.WallB.InnerX, 0.13);
    }

    /// <summary>Caixa comprida e aberta: no meio do lado maior a parede é um balanço (γw·H³/6) e o fundo leva a força do pé dela, γw·H²/2 (Martha, Análise de Estruturas).</summary>
    [Fact]
    public void Long_open_tank_is_a_cantilever_that_pulls_the_floor()
    {
        var r = WaterTankBox.Design(2, 20, 2, false, 0.15, 0.15, 0.03, 0.010, 30, 4);
        TestContext.Current.TestOutputHelper!.WriteLine($"livro {r.WallB.InnerY} {r.Floor.OuterX}");
        Assert.Equal(10 * 8 / 6.0, r.WallB.InnerY.Moment, 0.05 * 13.33);
        Assert.Equal(10 * 4 / 2.0, r.Floor.OuterX.Tension, 0.05 * 20);
        Assert.Equal(0, r.LidForce);
    }
}
