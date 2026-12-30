using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Beams;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Flexão simples de viga T (ABNT NBR 6118:2023, 17.2.2), conferida pelo equilíbrio de forças e de momentos e pela
/// equivalência com a retangular de largura bf quando o retângulo de tensões cabe na mesa, no roteiro de
/// R. C. Carvalho e J. R. Figueiredo Filho, <i>Cálculo e Detalhamento de Estruturas Usuais de Concreto Armado</i>,
/// 4ª ed., EdUFSCar, 2014, cap. 3 (seções T).
/// </summary>
public class TeeBeamFlexureTests
{
    private static readonly ConcreteDesignParameters C25 = new(25);

    [Fact]
    public void StressBlockInsideFlangeIsRectangleOfWidthBf()
    {
        // bf = 80, hf = 10, bw = 20, h = 50, d = 45 cm; Md = 100 kN·m: λx = 1,87 cm < hf.
        var t = TeeBeamFlexure.Design(0.80, 0.10, 0.20, 0.50, 0.45, 0.04, 100, C25);
        var r = RectangularBeamFlexure.Design(0.80, 0.50, 0.45, 0.04, 100, C25);
        Assert.Equal(r.AsRequired, t.AsRequired, 12);
        // As = 100/(434 783·(0,45 − 0,00934)) = 5,22 cm².
        Assert.Equal(5.219e-4, t.AsRequired, 6);
    }

    [Fact]
    public void StressBlockInWebKeepsEquilibrium()
    {
        // Md = 500 kN·m: λx com bf seria 10,3 cm > hf → abas + alma.
        var t = TeeBeamFlexure.Design(0.80, 0.10, 0.20, 0.50, 0.45, 0.04, 500, C25);
        Assert.False(t.DoubleReinforced);
        var fyd = Nbr6118.Fyd(500_000);
        var sigma = C25.RectangleStress();
        var y = C25.Lambda * t.X;
        Assert.True(y > 0.10);
        var flange = sigma * 0.60 * 0.10;
        var web = sigma * 0.20 * y;
        Assert.Equal(t.AsRequired * fyd, flange + web, 3);
        Assert.Equal(500, flange * (0.45 - 0.05) + web * (0.45 - y / 2), 6);
        // Resolvido à mão: As = 910,7/434 783 + 135,7/(434 783·0,3931) = 28,89 cm².
        Assert.Equal(2.8886e-3, t.AsRequired, 6);
    }

    [Fact]
    public void MinimumSteelUsesTeeSection()
    {
        var t = TeeBeamFlexure.Design(0.80, 0.10, 0.20, 0.50, 0.45, 0.04, 1, C25);
        // 0,15 % de Ac = 0,15 % de (0,20·0,50 + 0,60·0,10) = 2,4 cm² governa sobre o momento mínimo.
        Assert.Equal(2.4e-4, t.AsMin, 7);
        Assert.Equal(t.AsMin, t.As);
    }

    [Fact]
    public void FlangeInTensionTakesTheMinimumFromTheGrossTeeSection()
    {
        // T 20 × 60, mesa 80 × 12, C25, à mão: A = 1920 cm², yt = 21,0 cm, I = 627 840 cm⁴, W0 de cima = 29 897 cm³;
        // Md,mín = 0,8·W0·1,3·fct,m = 79,75 kN·m e As,mín = 3,46 cm², contra 1,80 da alma sozinha.
        var t = TeeBeamFlexure.DesignFlangeInTension(0.80, 0.12, 0.20, 0.60, 0.555, 0.045, 10, C25);
        Assert.Equal(3.4595e-4, t.AsMin, 8);
        Assert.Equal(t.AsMin, t.As);
        Assert.Equal(1.8e-4, RectangularBeamFlexure.Design(0.20, 0.60, 0.555, 0.045, 10, C25).AsMin, 8);
        // Acima da mínima, a alma resiste sozinha.
        Assert.Equal(RectangularBeamFlexure.Design(0.20, 0.60, 0.555, 0.045, 200, C25).As, TeeBeamFlexure.DesignFlangeInTension(0.80, 0.12, 0.20, 0.60, 0.555, 0.045, 200, C25).As, 12);
        // Com bf = bw é a retangular.
        Assert.Equal(RectangularBeamFlexure.Design(0.20, 0.60, 0.555, 0.045, 10, C25).AsMin, TeeBeamFlexure.DesignFlangeInTension(0.20, 0.12, 0.20, 0.60, 0.555, 0.045, 10, C25).AsMin, 12);
    }

    [Fact]
    public void RejectsFlangeNarrowerThanWeb() =>
        Assert.Throws<ArgumentException>(() => TeeBeamFlexure.Design(0.15, 0.10, 0.20, 0.50, 0.45, 0.04, 100, C25));
}
