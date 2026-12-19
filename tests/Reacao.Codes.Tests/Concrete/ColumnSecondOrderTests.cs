using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Columns;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Efeitos locais de 2ª ordem em pilares (ABNT NBR 6118:2023, 11.3.3.4.3, 13.2.3, 15.8.2 e 15.8.3.3), em conta fechada
/// e pela equivalência entre a fórmula direta do κ aproximado e a sua forma iterativa (15.8.3.3.3). Roteiro de
/// R. C. Carvalho e L. M. Pinheiro, <i>Cálculo e Detalhamento de Estruturas Usuais de Concreto Armado</i>, vol. 2,
/// Pini, 2009 (pilares).
/// </summary>
public class ColumnSecondOrderTests
{
    private static readonly ConcreteDesignParameters C25 = new(25);

    [Fact]
    public void CurvatureMethodWithMinimumMoment()
    {
        // 40 × 20 cm, ℓe = 3 m, Nd = 1000 kN, sem momentos: M1d,mín = 1000·(0,015 + 0,006) = 21 kN·m, αb = 1.
        // λ = 3·√12/0,2 = 51,96 > λ1 = 35; ν = 1000/(0,08·17 857) = 0,70; 1/r = 0,005/(0,2·1,2) = 0,02083.
        // Md,tot = 21 + 1000·9/10·0,02083 = 39,75 kN·m.
        var r = ColumnSecondOrder.Design(0.40, 0.20, 3.0, 1000, 0, 0, C25);
        Assert.Equal(51.96, r.Lambda, 2);
        Assert.Equal(35, r.Lambda1);
        Assert.Equal(21, r.M1dA, 9);
        Assert.True(r.SecondOrderConsidered);
        Assert.Equal(39.75, r.MdTotal, 9);
    }

    [Fact]
    public void KappaDirectFormulaSolvesTheIterativeOne()
    {
        var r = ColumnSecondOrder.Design(0.40, 0.20, 3.0, 1000, 0, 0, C25, SecondOrderMethod.Kappa);
        // Msd = αb·M1d,A/(1 − λ²/(120·κ/ν)), κ = 32·(1 + 5·Msd/(h·Nd))·ν.
        var nu = 0.7;
        var kappa = 32 * (1 + 5 * r.MdTotal / (0.2 * 1000)) * nu;
        Assert.Equal(21 / (1 - r.Lambda * r.Lambda / (120 * kappa / nu)), r.MdTotal, 9);
        Assert.Equal(33.902, r.MdTotal, 3);
    }

    [Fact]
    public void ShortColumnSkipsSecondOrder()
    {
        // ℓe = 1 m: λ = 17,3 < 35; o momento total é o de 1ª ordem.
        var r = ColumnSecondOrder.Design(0.40, 0.20, 1.0, 1000, 30, -10, C25);
        Assert.False(r.SecondOrderConsidered);
        Assert.Equal(30, r.MdTotal);
        Assert.Equal(0.6 + 0.4 * (-10.0 / 30), r.AlphaB, 12);
    }

    [Fact]
    public void AlphaBLambda1AndGammaNFollowTheNorm()
    {
        Assert.Equal(1.0, ColumnSecondOrder.AlphaB(20, 20));
        Assert.Equal(0.4, ColumnSecondOrder.AlphaB(20, -20));
        Assert.Equal(0.8, ColumnSecondOrder.AlphaB(10, 20), 12); // MA é o maior: 0,6 + 0,4·10/20
        Assert.Equal(90, ColumnSecondOrder.Lambda1(1.0, 0.4));
        Assert.Equal(1.0, ColumnSecondOrder.GammaN(0.25));
        Assert.Equal(1.15, ColumnSecondOrder.GammaN(0.16), 12);
        Assert.Throws<ArgumentOutOfRangeException>(() => ColumnSecondOrder.GammaN(0.12));
        Assert.Throws<ArgumentOutOfRangeException>(() => ColumnSecondOrder.Design(0.40, 0.20, 6.0, 1000, 0, 0, C25));
    }
}
