using Reacao.Codes.Concrete.Foundations;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>Sapatas de divisa e associadas: equilíbrio em conta fechada (viga alavanca e viga invertida sobre pressão uniforme).</summary>
public class AssociatedFootingsTests
{
    [Fact]
    public void EdgeFootingWithLeverBeam()
    {
        // N1 = 1000 kN, ℓ = 5 m, a = 1,4 m, pilar de 20 cm na divisa: e = 0,7 − 0,1 = 0,6 m; R1 = 1000·5/4,4.
        var r = AssociatedFootings.Edge(1000, 5, 1.4, 0.20, 0, 300);
        Assert.Equal(0.6, r.Eccentricity, 12);
        Assert.Equal(1000 * 5 / 4.4, r.EdgeReaction, 9);
        Assert.Equal(1000 * 5 / 4.4 - 1000, r.Relief, 9);
        Assert.Equal(1000 * 5 / 4.4 / (300 * 1.4), r.Width, 9);
        Assert.Equal(600, r.BeamMoment, 9);
    }

    /// <summary>
    /// P. S. Bastos, "Sapatas de fundação", UNESP Bauru, 2023, Exemplo 8 (p. 76 a 87): N1 = 550 kN, B1 = 1,35 m, pilar de 30 cm na direção
    /// da viga, R1 = 628,6 kN. O livro despreza a folga de 2,5 cm no diagrama e a conta no braço (e = 0,50 m, z = 4,00 m); com folga
    /// zero, e = 0,525 e o vão de 4,20 m dá a mesma reação. V1L = 410,3 kN, V2L = 78,6 kN, x = 1,181 m e Mmáx = 242,34 kN·m.
    /// </summary>
    [Fact]
    public void LeverBeamDisplacementsMatchTheClosedForm()
    {
        // Pilar quase pontual (1 cm) na divisa, sapata a = 2 m, ℓ = 5 m. Integrais dos momentos (trabalho virtual), EI = 1, com
        // c = a/2, L' = ℓ − e, ΔN = R1 − N1 e q = R1/a: giro no centro θ = ΔN·L'²/3 − q·(c³/6 − c⁴/(24·L')) e, no balanço,
        // N1·e³/3 − q/2·(e⁴/4 + 2·x0·e³/3 + x0²·e²/2), com x0 do eixo do pilar à divisa.
        const double n = 100, span = 5, a = 2, side = 0.01, x0 = side / 2, c = a / 2, e = c - x0, l = span - e;
        var (dn, q) = (n * span / l - n, n * span / l / a);
        var turn = dn * l * l / 3 - q * (c * c * c / 6 - c * c * c * c / (24 * l));
        var tip = turn * e + n * e * e * e / 3 - q / 2 * (Math.Pow(e, 4) / 4 + 2 * x0 * e * e * e / 3 + x0 * x0 * e * e / 2);
        Assert.Equal(1, AssociatedFootings.LeverBending(n, 0, span, a, side, 0).Tip / tip, 4);

        // Só o momento num pilar no centro de uma sapata curta: viga biapoiada com M numa ponta, flecha M·ℓ²/(9·√3) a 0,42·ℓ.
        var r = AssociatedFootings.LeverBending(1e-9, 100, 10, 0.02, 0.02, 0);
        Assert.Equal(1, r.Rise / (100 * 100 / (9 * Math.Sqrt(3))), 2);
        Assert.Equal(0, r.Tip, 6);
    }

    [Fact]
    public void LeverBeamForcesAlongTheFooting()
    {
        var r = AssociatedFootings.LeverForces(550, 0, 4.2, 1.35, 0.30, 0);
        Assert.Equal(410.3, r.EdgeShear, 0.05);
        Assert.Equal(78.6, r.SpanShear, 0.05);
        Assert.Equal(1.181, r.X, 0.0005);
        Assert.Equal(242.34, r.Moment, 0.1);
        // O momento do pilar soma no da viga e alivia o solo embaixo do pilar.
        var m = AssociatedFootings.LeverForces(550, 40, 4.2, 1.35, 0.30, 0);
        Assert.True(m.Moment > r.Moment + 30 && m.EdgeShear > r.EdgeShear && m.SpanShear > r.SpanShear);
        Assert.Throws<ArgumentException>(() => AssociatedFootings.LeverForces(550, 0, 4.2, 0.25, 0.30, 0));
    }

    [Fact]
    public void CombinedFootingCentredOnTheResultant()
    {
        // 800 kN em x = 0 e 1200 kN em x = 4: resultante em 2,4; L = 6 → início −0,6, q = 333,3 kN/m.
        var r = AssociatedFootings.Combined(800, 0, 1200, 4, 6, 250);
        Assert.Equal(-0.6, r.Start, 12);
        Assert.Equal(2000 / 6.0, r.LineLoad, 9);
        Assert.Equal(2000 / (250 * 6.0), r.Width, 9);
        // Balanço de 1,4 m além do pilar 2 (a sapata vai até 5,4): q·1,4²/2; entre pilares a cortante zera a 2,4 m do início: q·2,4²/2 − 800·1,8 = −480.
        Assert.Equal(2000 / 6.0 * 1.4 * 1.4 / 2, r.MaxPositive, 9);
        Assert.Equal(-480, r.MaxNegative, 9);
        // Cortante: a maior é logo à esquerda do pilar 2, q·4,6 − 800.
        Assert.Equal(2000 / 6.0 * 4.6 - 800, r.MaxShear, 9);
    }
}
