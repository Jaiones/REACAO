using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Foundations;
using Xunit;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Cálice de fundação (NBR 9062:2017, 7.7) contra o caso CFS-1 de Martins e Bahniuk (Revista de Engenharia e Tecnologia, v. 8,
/// n. 1, 2016, p. 243-246): pilar do manual do PCI de 30,48 cm, interface rugosa, colarinho de 20,32 cm de parede e 45,72 cm
/// de altura, aço de 413,69 MPa, fck de 27,38 MPa, sem γn.
/// </summary>
public sealed class SocketFoundationTests
{
    private const double N = 622.75, M = 86.77, V = 115.2, H = 0.3048, L = 0.4816, Fyk = 413_690, Fyd = Fyk / 1.15;
    private static readonly ConcreteDesignParameters Concrete = new(27.38);

    private static SocketResult Design(SocketInterface kind, double n = N, double m = M, double v = V, double gammaN = 1, double embedment = L, double collar = 0.4572) =>
        SocketFoundation.Design(n, m, v, H, H, embedment, 0.2032, 0.05, kind, Concrete, Fyk, gammaN, collar);

    [Fact]
    public void Column_equilibrium_matches_the_published_case_and_the_equation_of_the_standard()
    {
        var large = SocketFoundation.Embedded(N, M, V, H, L, 0.6, H / 4, L / 10);
        Assert.Equal(223.17, large.Front, 0.05);
        Assert.Equal(407.08, large.Base, 0.01);
        // A pequena excentricidade publicada é 323,09: 0,5 % acima, pelo arredondamento do embutimento dele.
        var small = SocketFoundation.Embedded(N, M, V, H, L, 0.3, 0, L / 6);
        Assert.Equal(323.09, small.Front, 2.0);
        Assert.Equal(539.62, small.Base, 0.01);
        // A equação de 7.7.3.1, escrita como na norma.
        foreach (var mu in new[] { 0, 0.3, 0.6 })
        {
            var x = (0.1 * L - 0.75 * mu * H) / (1 + mu * mu);
            Assert.Equal((M - N * (0.25 * H + mu * x) + V * (L - x)) / (0.8 * L + mu * H), SocketFoundation.Embedded(N, M, V, H, L, mu, H / 4, L / 10).Front, 9);
        }
    }

    [Fact]
    public void Rough_collar_gives_the_published_steel()
    {
        var r = Design(SocketInterface.Rough);
        Assert.Equal(0.457, r.Eccentricity, 0.001);
        Assert.Equal(0.4816, r.MinimumEmbedment, 0.001); // interpolado entre 1,5·h e 2,0·h
        // Publicado, já interpolado: 4,26 cm² na horizontal em cada parede e 2,76 cm² na vertical de cada canto; 1,10 e 0,69 nos estribos.
        Assert.Equal(Least, r.HorizontalSteel, 9); // a mínima da parede governa
        Assert.Equal(2.76e-4, r.VerticalSteel, 0.02e-4);
        Assert.Equal(1.10e-4, r.VerticalStirrups, 0.01e-4);
        Assert.Equal(0.69e-4, r.HorizontalStirrups, 0.01e-4);
        Assert.Equal(4.26e-4, r.Front / (2 * Fyd), 0.03e-4);
        Assert.True(r.StrutOk && r.AngleOk); // "consolo curto, biela ok"
        Assert.Equal(L / 2, r.Anchorage, 9); // 7.7.5.4
        // 7.7.3.6, na área de 0,2·Lemb × b contra 0,4·fcd: 10,3 contra 7,8 MPa, que o artigo não confere.
        Assert.Equal(r.Front / (0.2 * L * H), r.WallStress, 9);
        Assert.False(r.WallOk);
        // γn multiplica o que vai ao colarinho, e não a força na base (7.7.1.2).
        var more = Design(SocketInterface.Rough, gammaN: 1.2);
        Assert.Equal(1.2 * r.Front, more.Front, 9);
        Assert.Equal(r.Base, more.Base, 9);
    }

    private const double Least = 0.25e-2 * 0.2032; // 7.7.5.7: 0,25 cm² por cm de parede, 5,08 cm²

    [Fact]
    public void Smooth_collar_has_no_friction_on_small_eccentricity()
    {
        // Md/(Nd·h) = 0,10: μ = 0, enb = 0 e a = L/6, então Hsf = (M + 5/6·V·L)/(2/3·L), e a base recebe a normal toda.
        var (n, m, v) = (600.0, 0.10 * 600 * H, 20.0);
        var r = Design(SocketInterface.Smooth, n, m, v);
        Assert.Equal((m + 5.0 / 6 * v * L) / (2.0 / 3 * L), r.Front, 9);
        Assert.Equal(n, r.Base, 9);
        Assert.Equal(1.5 * H, r.MinimumEmbedment, 9);
        Assert.Equal(2 * H, SocketFoundation.MinimumEmbedment(3, H, SocketInterface.Rough), 9);
        Assert.Equal(0.40, SocketFoundation.MinimumEmbedment(0.1, 0.25, SocketInterface.Smooth), 9); // 7.7.2.4
    }

    [Fact]
    public void Keyed_collar_works_as_a_hollow_section()
    {
        // À mão: dc = 0,8112 − 0,2032 = 0,608 m e Mbd = 300 + 50·0,55 = 327,5 kN·m, com Nd = 400 kN.
        var r = Design(SocketInterface.Keyed, 400, 300, 50, embedment: 0.55, collar: 0.55);
        Assert.Equal((327.5 + 400 * 0.5 * 0.608) / (2.60 * 0.608), r.Front, 1e-6); // 284,1 kN
        Assert.Equal((327.5 - 400 * 0.4 * 0.608) / (0.63 * 0.608), r.Rear, 1e-6); // 601,0 kN: governa as longitudinais (7.7.4.4)
        Assert.Equal(r.Rear / (2 * Fyd), r.HorizontalSteel, 9);
        Assert.Equal((327.5 / 0.608 - 200) / Fyd, r.VerticalSteel, 9);
        Assert.Equal(1.6 * H, r.MinimumEmbedment, 9); // Md/(Nd·h) = 2,46
        Assert.True(r.WallOk);
    }

    [Fact]
    public void Refuses_what_the_model_does_not_cover()
    {
        Assert.Contains("tracionado", Assert.Throws<ArgumentException>(() => Design(SocketInterface.Rough, -10)).Message);
        Assert.Throws<ArgumentException>(() => SocketFoundation.Design(N, M, V, H, H, L, 0.12, 0.05, SocketInterface.Rough, Concrete));
        Assert.Throws<ArgumentException>(() => Design(SocketInterface.Rough, collar: 0.05));
    }
}
