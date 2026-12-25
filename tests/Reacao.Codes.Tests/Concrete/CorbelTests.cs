using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Corbels;
using Reacao.Codes.Concrete.Foundations;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Consolo curto e dente Gerber pelo modelo de bielas e tirantes da ABNT NBR 6118:2023 (22.3 e 22.5): conferido pelas
/// equações de equilíbrio do próprio modelo (solução fechada), sem exemplo numérico de livro.
/// </summary>
public class CorbelTests
{
    private static readonly ConcreteDesignParameters C30 = new(30);

    [Fact]
    public void Short_corbel_tie_balances_the_moment_at_the_compressed_node()
    {
        // Fd = 300 kN a 0,25 m da face, Hd = 60 kN, consolo 30 × 50 com d = 0,45, apoio de 0,15 m.
        var r = Corbel.Design(300, 60, 0.25, 0.30, 0.50, 0.45, 0.15, C30);
        var fcd1 = StrutAndTie.StrutStrength(StrutNode.Ccc, C30);
        var x = r.Tie / (0.30 * fcd1);
        Assert.Equal(0.45 - x / 2, r.Lever, 9);
        Assert.Equal(300 * 0.25 + 60 * (r.Lever + 0.05), r.Tie * r.Lever, 6);
        Assert.Equal(r.Lever / 0.25, r.TanTheta, 12);
        var sin = Math.Sin(Math.Atan(r.TanTheta));
        var cos = Math.Cos(Math.Atan(r.TanTheta));
        Assert.Equal(300 / sin / (0.30 * (0.15 * sin + 0.10 * cos)), r.StrutStress, 6);
        Assert.Equal(StrutAndTie.StrutStrength(StrutNode.Cct, C30), r.StrutLimit, 9);
        Assert.Equal(Math.Max(r.Tie / (500_000 / 1.15), RectangularBeamFlexure.MinimumSteel(0.30, 0.50, 0.45, C30, 500_000 / 1.15)), r.TieSteel, 12);
        Assert.Equal(0.4 * r.TieSteel, r.Stitching, 12);
        Assert.Equal(0, r.Suspension);
        Assert.True(r.AngleOk && r.StrutOk && !r.VeryShort);
    }

    [Fact]
    public void Short_corbel_tie_matches_the_precast_code_formula()
    {
        // Comparação com um método publicado independente: a fórmula do tirante dos consolos curtos da ABNT NBR 9062:2017
        // (7.3, 0,5 < a/d ≤ 1), As = (0,1 + a/d)·Fd/fyd + Hd/fyd, como transcrita em V. C. Santos, TCC, UnB, 2022, eq. 27
        // e 28. Mesmo consolo do teste acima: as bielas e tirantes da NBR 6118 dão o tirante a menos de 10 % dela.
        var r = Corbel.Design(300, 60, 0.25, 0.30, 0.50, 0.45, 0.15, C30);
        var fyd = 500_000 / 1.15;
        var precast = (0.1 + 0.25 / 0.45) * 300 / fyd + 60 / fyd;
        Assert.InRange(r.TieSteel / precast, 0.90, 1.10);
    }

    [Fact]
    public void Gerber_suspends_the_whole_load_and_long_corbel_is_refused()
    {
        var g = Corbel.Gerber(200, 40, 0.15, 0.20, 0.35, 0.30, 0.10, C30);
        Assert.Equal(200 / (500_000 / 1.15), g.Suspension, 12);
        Assert.True(Corbel.Design(200, 0, 0.10, 0.20, 0.35, 0.30, 0.10, C30).VeryShort);
        Assert.Throws<ArgumentException>(() => Corbel.Design(200, 0, 0.40, 0.20, 0.35, 0.30, 0.10, C30));
    }
}
