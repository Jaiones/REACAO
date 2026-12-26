using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Beams;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Flexão simples de viga retangular (C2). Armadura simples conferida com o método do KMD de R. C. Carvalho e
/// J. R. Figueiredo Filho, <i>Cálculo e Detalhamento de Estruturas Usuais de Concreto Armado</i>, 4ª ed., EdUFSCar,
/// 2014, cap. 3 (KMD = 0,138 → KX ≈ 0,223, KZ ≈ 0,911). Armadura mínima conferida com a Tabela 17.3 da
/// ABNT NBR 6118:2023, que a norma monta com CA-50, d/h = 0,8, γc = 1,4 e γs = 1,15. Armadura dupla pela solução
/// fechada do equilíbrio.
/// </summary>
public class RectangularBeamFlexureTests
{
    [Fact]
    public void SingleReinforcementMatchesKmdMethod()
    {
        // Viga 20 × 50, d = 45 cm, C25, CA-50, Md = 100 kN·m.
        var r = RectangularBeamFlexure.Design(0.20, 0.50, 0.45, 0.05, 100, new ConcreteDesignParameters(25));
        Assert.False(r.DoubleReinforced);
        Assert.Equal(0.2233, r.X / 0.45, 3);
        // As = Md/(KZ·d·fyd) = 100/(0,9107·0,45·434 783) = 5,61 cm².
        Assert.Equal(5.61e-4, r.As, 6);
        // x/d = 0,223 < 0,259: o aço chega a 10 ‰ antes do concreto a 3,5 ‰ (domínio 2).
        Assert.Equal(StrainDomain.Two, r.Domain);
        Assert.False(r.ExceedsMaximum);
    }

    [Theory]
    [InlineData(20, 0.150)]
    [InlineData(25, 0.150)]
    [InlineData(30, 0.150)]
    [InlineData(35, 0.164)]
    [InlineData(40, 0.179)]
    [InlineData(45, 0.194)]
    [InlineData(50, 0.208)]
    public void MinimumSteelMatchesTable173(double fck, double rhoPercent)
    {
        var c = new ConcreteDesignParameters(fck);
        var asMin = RectangularBeamFlexure.MinimumSteel(1.0, 1.0, 0.8, c, Nbr6118.Fyd(500_000));
        Assert.Equal(rhoPercent, asMin * 100, 2);
    }

    [Fact]
    public void SmallMomentGetsMinimumSteel()
    {
        // 20 × 50, C25: ρmín = 0,15 % → 1,5 cm².
        var r = RectangularBeamFlexure.Design(0.20, 0.50, 0.45, 0.05, 10, new ConcreteDesignParameters(25));
        Assert.Equal(1.5e-4, r.As, 7);
        Assert.True(r.AsRequired < r.AsMin);
        Assert.Equal(StrainDomain.Two, r.Domain);
    }

    [Fact]
    public void DoubleReinforcementKeepsEquilibrium()
    {
        // 20 × 50, d = 45, d' = 4 cm, C25, Md = 250 kN·m: passa de x = 0,45·d.
        var c = new ConcreteDesignParameters(25);
        var r = RectangularBeamFlexure.Design(0.20, 0.50, 0.45, 0.04, 250, c);
        Assert.True(r.DoubleReinforced);
        Assert.Equal(0.45 * 0.45, r.X, 9);
        Assert.Equal(StrainDomain.Three, r.Domain);

        var fyd = Nbr6118.Fyd(500_000);
        var y = c.Lambda * r.X;
        var fc = c.RectangleStress() * 0.20 * y;
        // Aço comprimido escoa: εs' = 3,5‰·(x − d')/x = 2,77‰ > εyd = 2,07‰.
        var fsc = r.AsCompression * fyd;
        Assert.Equal(r.As * fyd, fc + fsc, 3);                        // forças
        Assert.Equal(250, fc * (0.45 - y / 2) + fsc * (0.45 - 0.04), 6); // momento em torno do aço tracionado
    }

    [Theory]
    [InlineData(0.12, 0.09)] // d' menor que a linha neutra limite: Design devolveria armadura dupla
    [InlineData(0.10, 0.06)] // d' maior: Design recusaria com a mensagem do d'
    public void SinglyReinforcedRefusesMomentBeyondTheDuctilityLimit(double h, double d)
    {
        var c = new ConcreteDesignParameters(25);
        var y = c.Lambda * 0.45 * d;
        var limit = c.RectangleStress() * y * (d - y / 2);
        Assert.Equal(limit / (Nbr6118.Fyd(500_000) * (d - y / 2)), RectangularBeamFlexure.DesignSingly(1, h, d, 0.999 * limit, c).AsRequired, 4e-6);
        Assert.Contains("aumente a espessura", Assert.Throws<ArgumentException>(() => RectangularBeamFlexure.DesignSingly(1, h, d, -1.001 * limit, c)).Message);
    }

    [Fact]
    public void HighStrengthUsesTighterDuctilityLimit()
    {
        var r = RectangularBeamFlexure.Design(0.20, 0.50, 0.45, 0.04, 400, new ConcreteDesignParameters(60));
        Assert.Equal(0.35 * 0.45, r.XLimit, 9);
        Assert.True(r.DoubleReinforced);
    }

    [Fact]
    public void FlagsMoreThanFourPercent() =>
        Assert.True(RectangularBeamFlexure.Design(0.15, 0.30, 0.26, 0.04, 200, new ConcreteDesignParameters(25)).ExceedsMaximum);
}
