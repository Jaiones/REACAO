using Reacao.Connections.Design;
using Xunit;

namespace Reacao.Connections.Tests;

// Placa de base da perna de cantoneira (torre treliçada), conferida à mão em forma fechada com a L 101,6 × 9,53 (b = 101,6 mm,
// t = 9,53 mm; centroide a 28,915 mm do dorso pela soma das áreas das abas).
public class AngleBaseDesignTests
{
    private static readonly BraceSection Leg = new(BraceShape.Angle, 0.00185, 0.1016, 0.00953, 0.028915, 0.1016);

    [Fact]
    public void Area_efetiva_em_volta_das_abas_pela_equacao_do_segundo_grau()
    {
        // (t + 2c)·(2b − t + 2c) − c² = A → 3c² + 2·(2b)·c + t·(2b − t) − A = 0; com A = 0,004 m²: c = 5,108 mm.
        Assert.Equal(0.005108, AngleBaseDesign.Outstand(Leg, 0.004), 6);
        Assert.Equal(0, AngleBaseDesign.Outstand(Leg, 0.001));
        // Da ponta das abas ao centroide: 101,6 − 28,915 = 72,685 mm.
        Assert.Equal(0.072685, AngleBaseDesign.Reach(Leg), 6);
    }

    [Fact]
    public void Arrancamento_pelo_chumbador_mais_longe_da_cantoneira()
    {
        // Placa de 300 mm, chumbadores a 50 mm das bordas (a = 100 mm do centroide). O do canto aberto, em (100, 100), fica a
        // √(27,315² + 119,385²) = 122,47 mm da aba mais perto; com T/4 = 10 kN, M = 1,2247 kN·m na largura de 150 mm (2·e passa
        // de metade da placa): t = √(4·1,2247·1,10/(0,150·250 000)) = 11,99 mm.
        var l = new TubeBaseLayout(0.30, 0.30, 0.0125, 0.016, 0.05, 0.005, 25e3);
        Assert.Equal(0.011987, AngleBaseDesign.UpliftThickness(Leg, l, 40, 250e3, 1.10), 5);

        var step = AngleBaseDesign.Check(Leg, l, new BaseForces("ELU", 0, 40, 5));
        Assert.True(step.Verdict!.Ok);
        Assert.Equal(0.011987 / 0.0125, step.All().Single(s => s.Id == "ligacao.base-cantoneira.espessura-arrancamento").Verdict!.Utilization, 4);
        // Com 60 kN a placa de 12,5 mm não basta; a escada sobe até atender.
        Assert.False(AngleBaseDesign.Check(Leg, l, new BaseForces("ELU", 0, 60, 5)).Verdict!.Ok);
        var sized = AngleBaseDesign.Size(Leg, new BaseForces("ELU", 0, 60, 5));
        Assert.True(sized.Plate > 0.0125);
        Assert.True(AngleBaseDesign.Check(Leg, sized, new BaseForces("ELU", 0, 60, 5)).Verdict!.Ok);
    }
}
