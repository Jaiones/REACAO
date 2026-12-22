using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Columns;
using Reacao.Codes.Concrete.Foundations;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Exemplos resolvidos das notas de aula do prof. Paulo S. Bastos (UNESP Bauru), todas já pela ABNT NBR 6118:2023:
/// "Flexão normal simples – vigas" (out/2023), "Dimensionamento de vigas de concreto armado à força cortante"
/// (mar/2025), "Sapatas de fundação" (out/2023) e "Pilares de concreto armado" (mai/2017, ainda pela edição de 2014, com
/// as mesmas expressões do pilar-padrão na de 2023), públicas em wwwp.feb.unesp.br/pbastos. As notas não entram no
/// repositório. Diferenças e causas em docs/benchmarks.md ("Concreto: exemplos resolvidos de Bastos").
/// </summary>
public class BastosExamplesTests
{
    [Theory]
    // Flexão simples, 1º exemplo (p. 18–23): 20 × 50, d = 47, C20, Mk = 100 kN·m: x = 18,1 cm, As = 8,10 cm², As,mín = 1,50.
    [InlineData(0.20, 0.50, 0.47, 20, 140.0, 0.181, 8.10, 1.50)]
    // 3º exemplo (p. 28–30): 22 × 60, d = 55, C25, Mk = −150 kN·m: x = 16,2 cm, As = 9,95 cm², As,mín = 1,98.
    [InlineData(0.22, 0.60, 0.55, 25, 210.0, 0.162, 9.95, 1.98)]
    public void Flexao_simples_confere_com_os_exemplos_de_Bastos(double bw, double h, double d, double fck, double md, double x,
        double asCm2, double asMinCm2)
    {
        var r = RectangularBeamFlexure.Design(bw, h, d, 0.04, md, new ConcreteDesignParameters(fck));

        Assert.Equal(x, r.X, 0.001);
        Assert.Equal(asCm2, r.AsRequired * 1e4, 0.02);
        Assert.Equal(asMinCm2, r.AsMin * 1e4, 0.01);
        Assert.Equal(StrainDomain.Three, r.Domain);
        Assert.False(r.DoubleReinforced);
    }

    [Fact]
    public void Cortante_confere_com_o_exemplo_1_de_Bastos_nos_modelos_I_e_II()
    {
        // Exemplo 1 (força cortante): 14 × 50, d = 46, C25, VSd = 1,4·109,3 = 153 kN. Modelo I: VRd2 = 279,5, Vc0 = 49,6,
        // Asw/s = 5,73 cm²/m, mínima 1,44. Modelo II com θ = 30°: VRd2 = 242,0, Vc1 = 22,9, Asw/s = 4,17.
        var c25 = new ConcreteDesignParameters(25);
        var i = BeamShear.ModelI(0.14, 0.46, 153, c25);
        Assert.Equal(279.5, i.VRd2, 0.2);
        Assert.Equal(49.6, i.Vc, 0.1);
        Assert.Equal(5.73, i.AswPerS * 1e4, 0.02);
        Assert.Equal(1.44, i.AswPerSMin * 1e4, 0.01);

        var ii = BeamShear.ModelII(0.14, 0.46, 153, c25, 30);
        Assert.Equal(242.0, ii.VRd2, 0.2);
        Assert.Equal(22.9, ii.Vc, 0.1);
        Assert.Equal(4.17, ii.AswPerS * 1e4, 0.02);
    }

    [Fact]
    public void Sapata_rigida_confere_com_os_exemplos_1_e_2_de_Bastos()
    {
        // Exemplos 1 e 2 (sapatas, p. 32–40): pilar 80 × 20, Nk = 1250 kN, sapata 265 × 205 × 70, d = 65, C25.
        // Rígida (h ≥ 61,7). Bielas: T = P·(A − ap)/(8d) = 444,7 kN nas duas direções. Compressão diagonal na face do
        // pilar com FSd = 1750 kN: τSd = 1,35 MPa contra τRd2 = 4,34 MPa. O Reação desconta a reação do solo sob o pilar
        // (22.6.2.2 com 19.5.3.1), o que dá τSd 3% menor.
        Assert.True(SpreadFooting.IsRigid(2.65, 2.05, 0.80, 0.20, 0.70));
        Assert.Equal(444.7, SpreadFooting.Tie(1250, 2.65, 0.80, 0.65)!.Value, 0.1);
        Assert.Equal(444.7, SpreadFooting.Tie(1250, 2.05, 0.20, 0.65)!.Value, 0.1);

        var (tauSd, tauRd2) = SpreadFooting.ColumnFaceShear(1750, 2.65, 2.05, 0.80, 0.20, 0.65, new ConcreteDesignParameters(25));
        Assert.Equal(4340, tauRd2, 1.0);
        Assert.InRange(tauSd, 0.96 * 1346, 1346);
    }

    [Fact]
    public void Pilar_intermediario_confere_com_o_exemplo_1_de_Bastos()
    {
        // Pilares, exemplo 1 (pilar intermediário, p. 33–36): 50 × 20, ℓe = 280 nas duas direções, Nd = 1100 kN, C20,
        // CA-50, d' = 4. Direção x (h = 50): λ = 19,4, sem 2ª ordem, M1d,mín = 33,00 kN·m. Direção y (h = 20): λ = 48,4,
        // λ1 = 35, M1d,mín = 23,10, 1/r = 1,9685e-4 cm⁻¹, Md,tot = 40,08 kN·m. Ábaco A-4 (ν = 0,77, μ = 0,14): ω = 0,38,
        // As = 12,49 cm² em duas camadas paralelas ao lado maior.
        var c20 = new ConcreteDesignParameters(20);
        var x = ColumnSecondOrder.Design(0.20, 0.50, 2.80, 1100, 0, 0, c20);
        Assert.Equal(19.4, x.Lambda, 0.05);
        Assert.False(x.SecondOrderConsidered);
        Assert.Equal(33.0, x.MdTotal, 0.01);

        var y = ColumnSecondOrder.Design(0.50, 0.20, 2.80, 1100, 0, 0, c20);
        Assert.Equal(48.5, y.Lambda, 0.1);
        Assert.Equal(35, y.Lambda1);
        Assert.Equal(23.1, y.M1dMin, 0.01);
        Assert.Equal(40.08, y.MdTotal, 0.01);

        // As do ábaco em cinco barras por camada: a seção por fibras resiste ao par (Nd, Md,tot) a menos da leitura do ábaco.
        var bars = new[] { -0.06, 0.06 }.SelectMany(yy => new[] { -0.21, -0.105, 0, 0.105, 0.21 }
            .Select(xx => new ReinforcingBar(xx, yy, 12.49e-4 / 10))).ToList();
        var section = new RectangularColumnSection(0.50, 0.20, bars, c20);
        Assert.InRange(section.Utilization(1100, y.MdTotal, 0), 0.95, 1.05);
    }

    [Fact]
    public void Pilar_de_extremidade_e_de_canto_conferem_com_os_exemplos_1_de_Bastos()
    {
        var c20 = new ConcreteDesignParameters(20);

        // Pilar de extremidade, exemplo 1 (p. 41–46): 20 × 70, ℓe = 280, Nd = 1554 kN, C20, d' = 4; na direção de h = 20,
        // M1d,A = −M1d,B = 21,70 kN·m, abaixo do mínimo 32,634: αb = 1, λ1 = 35, λ = 48,4, curvatura aproximada
        // 1/r = 1,953e-4 cm⁻¹, Md,tot = 56,428 kN·m. Na de h = 70: λ = 13,8 e o mínimo 55,944 governa. Ábaco A-4
        // (ν = 0,78, μ = 0,14): ω = 0,40, As = 18,40 cm².
        var ex = ColumnSecondOrder.Design(0.70, 0.20, 2.80, 1554, 21.70, -21.70, c20);
        Assert.Equal(35, ex.Lambda1);
        Assert.Equal(1.0, ex.AlphaB);
        Assert.Equal(32.634, ex.M1dMin, 0.001);
        Assert.Equal(56.428, ex.MdTotal, 0.1); // Bastos arredonda ν para 0,78 (0,777)
        var ey = ColumnSecondOrder.Design(0.20, 0.70, 2.80, 1554, 0, 0, c20);
        Assert.False(ey.SecondOrderConsidered);
        Assert.Equal(55.944, ey.MdTotal, 0.001);
        var bars = new[] { -0.06, 0.06 }.SelectMany(y => new[] { -0.31, -0.155, 0, 0.155, 0.31 }
            .Select(x => new ReinforcingBar(x, y, 18.40e-4 / 10))).ToList();
        Assert.InRange(new RectangularColumnSection(0.70, 0.20, bars, c20).Utilization(1554, ex.MdTotal, 0), 0.95, 1.05);

        // Pilar de canto, exemplo 1 (p. 59–61): 20 × 50, ℓe = 280, Nd = 1148 kN; M1d,A = −M1d,B = 20,41 (h = 20) e 17,26
        // (h = 50), ambos abaixo do mínimo: Md,tot = 41,416 e 34,44 kN·m. As do ábaco fora da cópia pública.
        var cx = ColumnSecondOrder.Design(0.50, 0.20, 2.80, 1148, 20.41, -20.41, c20);
        Assert.Equal(24.108, cx.M1dMin, 0.001);
        Assert.Equal(41.416, cx.MdTotal, 0.1);
        Assert.Equal(34.44, ColumnSecondOrder.Design(0.20, 0.50, 2.80, 1148, 17.26, -17.26, c20).MdTotal, 0.001);
    }
}
