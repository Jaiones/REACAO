using Reacao.Codes.Concrete.Detailing;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>Escolha de bitolas pela área e pelo espaçamento de 18.3.2.2 (ABNT NBR 6118:2023), em conta fechada.</summary>
public class BarChoiceTests
{
    [Fact]
    public void Fewer_bars_within_five_percent_of_the_smallest_area_in_one_layer()
    {
        // 5,0 cm² em viga de 20 cm (3 cm de cobrimento, estribo 5 mm): livre = 13 cm.
        // 4 φ 12,5 = 4,91 não cobre; 7 φ 10 = 5,50 não cabe numa camada (ah = 2,28 cm); 3 φ 16 = 6,03 cabe; 5 φ 12,5 = 6,14; 2 φ 20 = 6,28,
        // 4 % acima da menor, com uma barra a menos.
        var c = BarChoice.ForArea(5.0e-4, 0.20, 0.03);
        Assert.Equal((2, 0.020, 1), (c.Count, c.Diameter, c.Layers));
        Assert.Equal("2 φ 20", c.ToString());
    }

    [Fact]
    public void Five_thin_bars_give_way_but_a_ten_percent_jump_does_not()
    {
        // 3,0 cm²: 6 φ 8 = 3,02, 4 φ 10 = 3,14 (4 %), 3 φ 12,5 = 3,68 (22 %).
        Assert.Equal(new ChosenBars(4, 0.010, 1), BarChoice.ForArea(3.0e-4, 0.20, 0.03));
        // Araújo, Curso de concreto armado, v. 2, viga contínua da p. 235: As = 3,23 cm², 3 φ 12,5 = 3,68; 2 φ 16 = 4,02 custam 9 % a mais.
        Assert.Equal(new ChosenBars(3, 0.0125, 1), BarChoice.ForArea(3.23e-4, 0.20, 0.03));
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
