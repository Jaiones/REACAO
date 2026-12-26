using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Foundations;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Fundações de dois trabalhos da UFMG (repositorio.ufmg.br): sapata com flexão nos dois eixos de D. M. L. de Oliveira,
/// <i>Validação de programas computacionais para cálculo de tensões de contato em sapatas isoladas</i>, 2025, quadros 4 a 6;
/// e blocos de T. A. R. Costa, <i>Análise de blocos sobre duas e três estacas</i>, 2018, p. 34 a 43.
/// </summary>
public class OpenAccessFoundationsTests
{
    [Theory]
    [InlineData(5, 3, 1.888, 1.00)]
    [InlineData(10, 6, 2.787, 0.92)]
    [InlineData(16, 1, 3.07, 0.725)]
    [InlineData(1, 17, 3.292, 0.678)]
    [InlineData(16, 8, null, 0.658)] // a fonte só dá a área em contato, abaixo do limite de 67% dela
    public void Sapata_de_1_80_m_com_N_de_34_5_tf(double mx, double my, double? stress, double contact)
    {
        var r = SpreadFooting.SoilPressureBiaxial(34.5, mx, my, 1.80, 1.80)!.Value;
        if (stress is { } s)
            Assert.Equal(s, r.Max / 10, 0.004); // tf/m² para kgf/cm²
        Assert.Equal(contact, r.ContactRatio, 0.005);
    }

    private const double Kgf = 9.80665e-3;
    private static readonly ConcreteDesignParameters C30 = new(30);
    private static readonly double Pile = Math.PI * 0.15 * 0.15;

    [Fact]
    public void Bloco_sobre_duas_estacas()
    {
        // Ø 30 a cada 90 cm, pilar 60 × 60, d = 40 cm, N = 50 515 kgf.
        var r = PileCap.Design(2, 0.45, 0.15, 1.4 * 50_515 * Kgf, 0.40, 0.36, Pile, C30);
        Assert.Equal(53.13, Math.Atan(r.TanTheta) * 180 / Math.PI, 2);
        Assert.Equal(30.70, r.StressAtColumn / Kgf / 1e4, 0.02);
        Assert.Equal(78.16, r.StressAtPile / Kgf / 1e4, 0.02);

        // A fonte dá 5,0 cm² porque esquece o γf = 1,4 na armadura. Com ele, a força do tirante pede 6,1 cm² no aço dela
        // (5000 kgf/cm²) e 5,98 com 500 MPa; os 15% a mais de Blévot, que a NBR 6118 não pede, levariam a 7,0.
        Assert.Equal(5.98e-4, r.TieSteel, 0.01e-4);
        Assert.Equal(5.0, 1.15 * r.TieForce / 1.4 / Kgf / (5000 / 1.15), 0.02);
        Assert.True(r.StrutsOk);
    }

    [Fact]
    public void Bloco_sobre_tres_estacas()
    {
        // Mesmas estacas e pilar, d = 45 cm, N = 112 680 kgf; a biela começa a 0,3·ap do centro.
        var r = PileCap.Design(3, 0.90 / Math.Sqrt(3), 0.18, 1.4 * 112_680 * Kgf, 0.45, 0.36, Pile, C30);
        Assert.Equal(52.96, Math.Atan(r.TanTheta) * 180 / Math.PI, 2);
        Assert.Equal(68.78, r.StressAtColumn / Kgf / 1e4, 0.02);
        Assert.Equal(116.76, r.StressAtPile / Kgf / 1e4, 0.02);
        Assert.Equal(16_365.89, r.TieForce / 1.4 / Kgf, 1);
        Assert.Equal(5.27, r.TieForce / Kgf / (5000 / 1.15), 0.01);

        // Junto à estaca, 11,45 MPa passam da resistência do nó da NBR 6118 (22.3.2), 11,31 MPa: reprova por 1,2%. A fonte
        // aceita 337,5 kgf/cm² (33 MPa), o limite de ensaio de Blévot.
        Assert.Equal(11_314, r.LimitAtPile, 1.0);
        Assert.False(r.StrutsOk);
    }
}
