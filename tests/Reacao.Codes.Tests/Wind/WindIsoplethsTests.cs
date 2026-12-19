using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;

namespace Reacao.Codes.Tests.Wind;

/// <summary>
/// Isopletas da Figura 1 da ABNT NBR 6123:2023 (p. 11) em graus WGS84. As cidades caem sobre as estações numeradas da
/// figura depois do georreferenciamento; o V0 esperado é o da faixa entre as isopletas vizinhas na figura.
/// </summary>
public class WindIsoplethsTests
{
    private static readonly Nbr6123 Code = Nbr6123.Edition2023;

    [Theory]
    [InlineData("Manaus", -60.02, -3.12, 30, 31)]
    [InlineData("Recife", -34.88, -8.05, 30, 30)]
    [InlineData("Fortaleza", -38.52, -3.73, 30, 30)]
    [InlineData("Belém (costa)", -48.50, -1.46, 30, 30)]
    [InlineData("Salvador (costa)", -38.50, -12.97, 30, 30)]
    [InlineData("Brasília (ilha de 35)", -47.88, -15.79, 35, 35)]
    [InlineData("Boa Vista (além da 35)", -60.67, 2.82, 35, 35)]
    [InlineData("São Paulo", -46.63, -23.55, 38, 42)]
    [InlineData("Curitiba", -49.27, -25.43, 39, 42)]
    [InlineData("Campo Grande", -54.62, -20.47, 41, 45)]
    [InlineData("Porto Alegre", -51.23, -30.03, 44, 47)]
    [InlineData("Uruguaiana", -57.08, -29.75, 45, 50)]
    public void CitiesFallBetweenTheirIsopleths(string city, double lon, double lat, double min, double max)
    {
        var v = Code.BasicSpeedAt(lon, lat);
        Assert.NotNull(v);
        Assert.InRange(v!.Value, min, max);
        Assert.False(string.IsNullOrEmpty(city));
    }

    [Theory]
    [InlineData(-9.1, 38.7)]   // Lisboa
    [InlineData(-30.0, -15.0)] // oceano
    [InlineData(-65.0, -17.0)] // Bolívia
    public void OutsideBrazilIsNull(double lon, double lat) => Assert.Null(Code.BasicSpeedAt(lon, lat));

    [Fact]
    public void EveryInsidePointIsWithinTheMapRange()
    {
        for (var lon = -73.0; lon <= -35; lon += 1)
            for (var lat = -33.0; lat <= 5; lat += 1)
                if (Code.BasicSpeedAt(lon, lat) is { } v)
                    Assert.InRange(v, 30, 50);
    }

    [Fact]
    public void DataIsComplete()
    {
        var iso = WindIsopleths.Edition2023;
        Assert.Equal(new double[] { 30, 35, 40, 45, 50 }, iso.Isopleths.Select(i => i.V0).Distinct().Order());
        Assert.Equal(3, iso.Isopleths.Count(i => i.Closed));
        Assert.NotEmpty(iso.Outline);
        Assert.Throws<NotSupportedException>(() => Nbr6123.Edition1988.BasicSpeedAt(-47, -15));
    }
}
