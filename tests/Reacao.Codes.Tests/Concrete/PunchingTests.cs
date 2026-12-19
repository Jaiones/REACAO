using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Slabs;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Punção em pilar interno (ABNT NBR 6118:2023, 19.5), em conta fechada pelas expressões de 19.5.2 e 19.5.3, no roteiro
/// de R. C. Carvalho e L. M. Pinheiro, <i>Cálculo e Detalhamento de Estruturas Usuais de Concreto Armado</i>, vol. 2,
/// Pini, 2009 (lajes lisas e punção).
/// </summary>
public class PunchingTests
{
    private static readonly ConcreteDesignParameters C30 = new(30);

    [Fact]
    public void InteriorColumnWithoutMoment()
    {
        // Pilar 40 × 40, d = 15 cm, ρx = ρy = 1 %, FSd = 600 kN.
        // C: u0 = 1,6 m, τSd = 2500 kN/m²; τRd2 = 0,27·0,88·21 429 = 5091 kN/m².
        // C': u = 1,6 + 2π·0,30 = 3,485 m, τSd = 1147,8; ke = 1 + √(20/15) = 2,15 → 2; τRd1 = 0,13·2·30^(1/3) = 0,808 MPa.
        var r = Punching.Interior(0.40, 0.40, 0.15, 0.15, 0.01, 0.01, 600, C30);
        Assert.Equal(2500, r.TauSdC, 6);
        Assert.Equal(5091.4, r.TauRd2, 1);
        Assert.True(r.CrushingOk);
        Assert.Equal(1147.8, r.TauSdC1, 1);
        Assert.Equal(807.9, r.TauRd1, 1);
        Assert.True(r.NeedsReinforcement);

        // Asw com sr = 0,75·d e conectores a 300 MPa (laje até 15 cm): τRd3 volta a τSd. Asw = 4,586 cm² por contorno.
        var u = Punching.Perimeter(0.40, 0.40, 0.30);
        Assert.Equal(r.TauSdC1, Punching.TauRd3(0.15, 0.01, 0.01, C30, r.AswRequired, 0.1125, u, 300_000), 6);
        Assert.Equal(4.586e-4, r.AswRequired, 7);
    }

    [Fact]
    public void TransferredMomentAddsKTerm()
    {
        // Wp = 0,4²/2 + 0,16 + 4·0,4·0,15 + 16·0,15² + 2π·0,15·0,4 = 1,2170 m²; K = 0,60: +0,6·50/(1,2170·0,15) = 164,3.
        var plain = Punching.Interior(0.40, 0.40, 0.15, 0.15, 0.01, 0.01, 600, C30);
        var withM = Punching.Interior(0.40, 0.40, 0.15, 0.15, 0.01, 0.01, 600, C30, msd1: 50);
        Assert.Equal(1.21699, Punching.Wp(0.40, 0.40, 0.15), 5);
        Assert.Equal(164.3, withM.TauSdC1 - plain.TauSdC1, 1);
    }

    [Fact]
    public void TablesAndLimits()
    {
        Assert.Equal(0.45, Punching.K(0.3));
        Assert.Equal(0.65, Punching.K(1.5), 12);
        Assert.Equal(0.80, Punching.K(4));
        Assert.Equal(300_000, Punching.Fywd(0.12));
        Assert.Equal(250_000 + (434_782.6 - 250_000) / 2, Punching.Fywd(0.25, studs: false), 0);
        Assert.Equal(500_000 / 1.15, Punching.Fywd(0.40), 6);
        Assert.Equal(0, Punching.SigmaCp(800, 3000));
        Assert.Equal(3500, Punching.SigmaCp(4000, 5000));
        Assert.Equal(1.5 * 500 / 434_782.6, Punching.ProgressiveCollapseSteel(500), 9);
        Assert.Throws<ArgumentOutOfRangeException>(() => Punching.TauRd3(0.15, 0.01, 0.01, C30, 1e-4, 0.2, 3, 300_000));
    }
}
