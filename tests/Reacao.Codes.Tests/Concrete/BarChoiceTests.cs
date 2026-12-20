using Reacao.Codes.Concrete.Detailing;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>Escolha de bitolas pela área e pelo espaçamento de 18.3.2.2 (ABNT NBR 6118:2023), em conta fechada.</summary>
public class BarChoiceTests
{
    [Fact]
    public void SmallestAreaInOneLayer()
    {
        // 5,0 cm² em viga de 20 cm (3 cm de cobrimento, estribo 5 mm): livre = 13 cm.
        // 4 φ 12,5 = 4,91 não cobre; 7 φ 10 = 5,50 não cabe numa camada (ah = 2,28 cm); 3 φ 16 = 6,03 cabe; 5 φ 12,5 = 6,14.
        var c = BarChoice.ForArea(5.0e-4, 0.20, 0.03);
        Assert.Equal((3, 0.016, 1), (c.Count, c.Diameter, c.Layers));
        Assert.Equal("3 φ 16", c.ToString());
    }

    [Fact]
    public void AtLeastTwoBarsAndTwoLayersWhenNothingFits()
    {
        Assert.Equal(2, BarChoice.ForArea(0, 0.20, 0.03).Count);
        // 40 cm² em 20 cm: nenhuma bitola cabe numa camada; fica a menor área em mais camadas.
        var c = BarChoice.ForArea(40e-4, 0.20, 0.03);
        Assert.True(c.Layers > 1 && c.Area >= 40e-4);
    }
}
