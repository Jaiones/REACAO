using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Beams;

namespace Reacao.Codes.Tests.Concrete;

public class DeepBeamTests
{
    [Fact]
    public void Tirante_e_banzo_conferem_com_o_exemplo_de_Silva()
    {
        // Silva, Vigas-parede: uma abordagem sobre métodos de análise e critérios de definição (monografia de
        // especialização, UFMG, 2024), seção 6.1.2, p. 48–49: h = 80 cm, ℓ = 2 m, C30, reação de cálculo 500 kN e
        // a = 0,25·ℓ = 50 cm (Md = 500·0,50 = 250 kN·m); u = 0,15·h = 12 cm, d = 74 cm. A conta da Eq. 1 usa b = 20 cm:
        // y = 11,42 cm, z = 68,29 cm, tg θ = 1,366 e tirante X = 366,08 kN.
        var r = DeepBeam.SimplySupported(2.0, 0.80, 0.20, 250, 500, 0.30, new ConcreteDesignParameters(30));
        Assert.Equal(0.12, r.TieZone, 9);
        Assert.Equal(0.50, r.Lever, 9);
        Assert.Equal(0.1142, r.Compression, 4);
        Assert.Equal(0.6829, r.Arm, 4);
        Assert.Equal(1.366, r.TanTheta, 3);
        Assert.Equal(366.08, r.Tie, 1);
        Assert.Equal(366.08 / (500_000 / 1.15), r.As, 6); // As = FSd/fyd (22.3.3)
        // Nó do apoio (CCT): R/(b·c) = 500/(0,20·0,30) contra fcd3 = 0,72·(1 − 30/250)·30/1,4 MPa = 13,58 MPa.
        Assert.Equal(500 / (0.20 * 0.30), r.NodeStress, 6);
        Assert.Equal(0.72 * 0.88 * 30_000 / 1.4, r.Fcd3, 6);
        var theta = Math.Atan(r.TanTheta);
        Assert.Equal(500 / Math.Sin(theta) / (0.20 * (0.30 * Math.Sin(theta) + 0.12 * Math.Cos(theta))), r.StrutStress, 6);
        Assert.True(r.Ok);
    }

    [Fact]
    public void Biela_mais_inclinada_que_2_fica_no_limite_e_altura_passa_do_vao_nao_conta()
    {
        // ℓ = 2 m e h = 3 m: altura considerada = ℓ = 2 m (u = 0,30 m). Carga pequena: z sairia acima de 2a e fica em 2a
        // (22.3.1), com o tirante Md/(2a) = R/2.
        var r = DeepBeam.SimplySupported(2.0, 3.0, 0.20, 50, 100, 0.30, new ConcreteDesignParameters(30));
        Assert.Equal(2.0, r.EffectiveHeight, 9);
        Assert.Equal(0.30, r.TieZone, 9);
        Assert.Equal(2.0, r.TanTheta, 9);
        Assert.Equal(50.0, r.Tie, 9);
        // Banzo que não cabe: reprova.
        Assert.False(DeepBeam.SimplySupported(2.0, 0.80, 0.20, 5000, 10000, 0.30, new ConcreteDesignParameters(30)).Ok);
        Assert.Equal(2.25e-4, DeepBeam.MeshMinimumPerFace(0.30), 9); // 2,25 cm²/m por face em 30 cm (22.4.4.1)
    }
}
