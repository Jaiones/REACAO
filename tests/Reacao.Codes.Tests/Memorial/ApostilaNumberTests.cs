using Reacao.Codes.Memorial;

namespace Reacao.Codes.Tests.Memorial;

/// <summary>Números da apostila em pt-BR, sem notação científica nas grandezas usuais (achado da revisão do memorial).</summary>
public class ApostilaNumberTests
{
    [Theory]
    [InlineData(255320.4, "255.320")]
    [InlineData(2e8, "200.000.000")]
    [InlineData(0.814064, "0,81406")]
    [InlineData(470.9412, "470,94")]
    [InlineData(-3610, "-3.610")]
    [InlineData(0, "0")]
    [InlineData(3.2e-6, "0,0000032")]
    [InlineData(9.9962e-5, "0,0001")]
    [InlineData(7.3392e-16, "0")]
    public void Formata_com_virgula_e_milhar(double value, string expected) => Assert.Equal(expected, ApostilaDocument.N(value));
}
