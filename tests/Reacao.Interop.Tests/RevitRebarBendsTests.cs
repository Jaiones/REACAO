using Reacao.Interop.Revit;
using Xunit;

namespace Reacao.Interop.Tests;

public class RevitRebarBendsTests
{
    /// <summary>NBR 6118:2023, 9.4.2.3, Tabela 9.1.</summary>
    [Theory]
    [InlineData(0.025, "CA-50", 8)]
    [InlineData(0.020, "CA-50", 8)]
    [InlineData(0.016, "CA-50", 5)]
    [InlineData(0.025, "CA-25", 5)]
    [InlineData(0.010, "CA-25", 4)]
    [InlineData(0.005, "CA-60", 6)]
    public void Pin_follows_the_steel_and_the_diameter(double diameter, string steel, double expected) =>
        Assert.Equal(expected, RevitRebarBends.PinOf(diameter, steel));
}
