using Reacao.Codes.Nbr;
using Xunit;

namespace Reacao.Codes.Tests.Wind;

/// <summary>
/// Galpão de duas águas resolvido: SOUZA, L. A. F. Determinação de pressão de vento em galpões não isolados.
/// Monografia (Engenharia Civil), PUC Goiás, 2022, Tabelas 3.4 e 3.5 (p. 29–30), pela edição de 1988.
/// a = 30 m, b = 20 m, h = 8 m (h/b = 0,4; a/b = 1,5), inclinações de 10 %, 15 % e 20 %. Os Cpe de paredes e telhado
/// coincidem nas edições de 1988 e 2023 nesta faixa; o telhado sai da Tabela 7 da de 2023 (o Reação não traz os telhados
/// de 1988), e a interpolação em θ é a do livro.
/// </summary>
public class WindShedPucTests
{
    [Fact]
    public void Paredes_com_a_sobre_b_de_1_5()
    {
        foreach (var w in new[] { Nbr6123.Edition1988.Coefficients.Walls(8, 20, 30), Nbr6123.Edition2023.Coefficients.Walls(8, 20, 30) })
        {
            Assert.Equal(-0.8, w.A1B1, 3);
            Assert.Equal(-0.5, w.A2B2, 3);
            Assert.Equal(0.7, w.A90, 3);
            Assert.Equal(-0.4, w.B90, 3);
            Assert.Equal(0.7, w.C0, 3);
            Assert.Equal(-0.4, w.D0, 3);
        }
        Assert.Equal(-0.35, Nbr6123.Edition2023.Coefficients.Walls(8, 20, 30).A3B3!.Value, 3);
    }

    [Theory]
    [InlineData(5.71, -0.94, -0.40, -0.80, -0.43)]
    [InlineData(8.53, -1.11, -0.40, -0.80, -0.54)]
    [InlineData(11.31, -1.15, -0.40, -0.80, -0.60)]
    public void Telhado_interpolado_em_theta(double theta, double ef, double gh, double eg, double fh)
    {
        var ce = Nbr6123.Edition2023.Coefficients.TwoSlopeRoof(8, 20, 30, theta).Ce;
        Assert.Equal(ef, ce["90:EFI"], 2);
        Assert.Equal(gh, ce["90:GHJ"], 2);
        Assert.Equal(eg, ce["0:EG"], 2);
        Assert.Equal(fh, ce["0:FH"], 2);
    }
}
