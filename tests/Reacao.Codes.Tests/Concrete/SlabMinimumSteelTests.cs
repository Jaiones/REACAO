using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Slabs;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>Armaduras mínimas de laje (ABNT NBR 6118:2023, 19.3.3.2 e Tabela 19.1), em conta fechada.</summary>
public class SlabMinimumSteelTests
{
    [Fact]
    public void Table191ScalesTheMinimumOfTheMinimumMoment()
    {
        // C30, h = 10 cm, d = 7 cm, CA-50. fctm = 0,3·30^(2/3) = 2,896 MPa; Md,mín = 0,8·(1·0,1²/6)·1,3·2896 = 5,020 kN·m/m.
        // σ = 0,85·21 429 = 18 214; λx = 0,07 − √(0,07² − 2·5,020/18 214) = 0,00405 m.
        // As = 5,020/(434 783·(0,07 − 0,00203)) = 1,699 cm²/m (> 0,15 %·h = 1,5 cm²/m).
        var c = new ConcreteDesignParameters(30);
        var neg = SlabMinimumSteel.PerMeter(SlabSteelPosition.Negative, 0.10, 0.07, c);
        Assert.Equal(1.699e-4, neg, 7);
        Assert.Equal(neg, SlabMinimumSteel.PerMeter(SlabSteelPosition.PositiveOneWayMain, 0.10, 0.07, c), 12);
        Assert.Equal(0.67 * neg, SlabMinimumSteel.PerMeter(SlabSteelPosition.PositiveTwoWay, 0.10, 0.07, c), 12);
        Assert.Equal(0.67 * neg, SlabMinimumSteel.PerMeter(SlabSteelPosition.NegativeFreeEdge, 0.10, 0.07, c), 12);

        // Secundária: o maior entre 20 % da principal, 0,9 cm²/m e 0,5·ρmín·h.
        Assert.Equal(1.0e-4, SlabMinimumSteel.PerMeter(SlabSteelPosition.PositiveOneWaySecondary, 0.10, 0.07, c, mainSteel: 5e-4), 9);
        Assert.Equal(0.9e-4, SlabMinimumSteel.PerMeter(SlabSteelPosition.PositiveOneWaySecondary, 0.10, 0.07, c, mainSteel: 2e-4), 9);
    }

    [Fact]
    public void PrestressedColumnsOfTable19_1()
    {
        // ρmín·h e ρp·h por metro: bonded tira ρp e unbonded ρp/2, com os pisos de cada linha.
        var c = new ConcreteDesignParameters(30);
        var min = SlabMinimumSteel.PerMeter(SlabSteelPosition.Negative, 0.20, 0.17, c);
        double Of(SlabSteelPosition p, SlabPrestress k, double ap) => SlabMinimumSteel.PerMeter(p, 0.20, 0.17, c, prestress: k, activeSteel: ap);
        var ap = 0.2 * min;
        Assert.Equal(min - ap, Of(SlabSteelPosition.Negative, SlabPrestress.Bonded, ap), 12);
        Assert.Equal(min - 0.5 * ap, Of(SlabSteelPosition.Negative, SlabPrestress.Unbonded, ap), 12);
        Assert.Equal(0.67 * min, Of(SlabSteelPosition.Negative, SlabPrestress.Bonded, min), 12);
        Assert.Equal(0.67 * min, Of(SlabSteelPosition.NegativeFreeEdge, SlabPrestress.Unbonded, min), 12);
        Assert.Equal(0.5 * min, Of(SlabSteelPosition.PositiveTwoWay, SlabPrestress.Bonded, ap), 12);
        Assert.Equal(min - 0.5 * ap, Of(SlabSteelPosition.PositiveTwoWay, SlabPrestress.Unbonded, ap), 12);
        Assert.Equal(min - ap, Of(SlabSteelPosition.PositiveOneWayMain, SlabPrestress.Bonded, ap), 12);
        Assert.Equal(0.5 * min, Of(SlabSteelPosition.PositiveOneWayMain, SlabPrestress.Unbonded, 2 * min), 12);
        Assert.Equal(0, Of(SlabSteelPosition.PositiveOneWaySecondary, SlabPrestress.Unbonded, ap), 12);
        Assert.Throws<ArgumentException>(() => Of(SlabSteelPosition.Negative, SlabPrestress.None, ap));
    }
}
