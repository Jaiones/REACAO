using Reacao.Codes.Concrete;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>Coeficiente de fluência pela Tabela 8.1 da ABNT NBR 6118:2023 (8.2.11).</summary>
public class ConcreteCreepTests
{
    [Theory]
    [InlineData(30, 40, 20, 5, 4.6)]
    [InlineData(30, 75, 60, 30, 2.0)]
    [InlineData(45, 90, 60, 60, 1.4)]
    [InlineData(50, 55, 20, 30, 1.7)]
    [InlineData(90, 40, 60, 5, 2.4)]
    public void TablePoints(double fck, double humidity, double thickness, double age, double phi) =>
        Assert.Equal(phi, ConcreteCreep.Coefficient(fck, humidity, thickness, age), 9);

    [Fact]
    public void InterpolatesAndKeepsTheSafeEdgeOutsideTheTable()
    {
        // U = 70 %, 2Ac/u = 30 cm, t0 = 30 d, C30: entre 55 % (2,9; 2,6) e 75 % (2,2; 2,0) a 1/4 de 20 a 60 cm.
        var at55 = 2.9 + (2.6 - 2.9) * 0.25;
        var at75 = 2.2 + (2.0 - 2.2) * 0.25;
        Assert.Equal(at55 + (at75 - at55) * 0.75, ConcreteCreep.Coefficient(30, 70, 30, 30), 9);
        Assert.Equal(ConcreteCreep.Coefficient(30, 40, 20, 5), ConcreteCreep.Coefficient(30, 30, 10, 3), 9);
        Assert.Equal(15, ConcreteCreep.RectangleNotionalThicknessCm(0.30, 0.30), 9);
    }
}
