using Reacao.Codes.Concrete;
using Xunit;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>Peça pré-moldada solta (NBR 9062:2017, 5.3.2), contra a estática da viga com balanços.</summary>
public class LoosePieceTests
{
    private const double L = 10, G = 4, Q = 1.3 * 1.3 * G;

    private static (double Positive, double Negative) Peak(double a, bool tilted)
    {
        var all = Enumerable.Range(0, 2001).Select(i => LoosePiece.Moments(L, G, a, L * i / 2000, tilted)).ToList();
        return (all.Max(m => m.Positive), all.Max(m => m.Negative));
    }

    [Fact]
    public void Two_points_give_the_cantilever_and_the_span_moments()
    {
        // a = 2 m: q·a²/2 no ponto; no meio, q·6²/8 menos o balanço com βa = 0,8.
        var (p, n) = Peak(2, tilted: false);
        Assert.Equal(Q * 2, n, 9);
        Assert.Equal(Q * 36 / 8 - 1.3 * 0.8 * G * 2, p, 9);
        // Alças nas pontas: viga biapoiada.
        Assert.Equal(Q * 100 / 8, Peak(0, tilted: false).Positive, 9);
    }

    [Fact]
    public void One_point_at_0_293_of_the_length_balances_the_two_moments()
    {
        // Ponto de momentos iguais, a = (1 − 1/√2)·L: M = q·a²/2 = 0,0429·q·L².
        var a = (1 - 1 / Math.Sqrt(2)) * L;
        var (p, n) = Peak(a, tilted: true);
        Assert.Equal(Q * a * a / 2, n, 0.02);
        Assert.Equal(n, p, 0.02);
        Assert.Equal(0.0429, n / (Q * L * L), 1e-4);
        // O melhor ponto da busca, em múltiplos de 5 cm, fica ao lado dele.
        Assert.Equal(a, LoosePiece.Best(L, x => Math.Max(Peak(x, true).Positive, Peak(x, true).Negative)), 0.05);
        // Carga do gancho pelo equilíbrio em torno do pé, com βa = 3.
        Assert.Equal(1.3 * 3 * G * L * (L / 2) / (L - a), LoosePiece.DeviceForce(L, G, a, tilted: true), 9);
    }

    [Fact]
    public void Resistance_is_the_rectangular_block_and_stops_at_the_ductility_limit()
    {
        // 2 φ 10 em 30 × 60, d = 0,55, fck,j = 15 MPa: x = As·fyd/(0,68·b·fcd).
        var (steel, fyd) = (1.5708e-4, 434_783.0);
        var x = steel * fyd / (0.68 * 0.30 * 15_000 / 1.4);
        Assert.Equal(steel * fyd * (0.55 - 0.4 * x), LoosePiece.Resistance(steel, 0.30, 0.55, 15, fyd), 1e-6);
        Assert.Equal(0.68 * 0.30 * 15_000 / 1.4 * 0.45 * 0.55 * 0.82 * 0.55, LoosePiece.Resistance(1, 0.30, 0.55, 15, fyd), 1e-6);
        Assert.Throws<ArgumentOutOfRangeException>(() => LoosePiece.Moments(L, G, 5, 1, false));
    }

    [Fact]
    public void Shear_follows_the_reactions_of_the_two_positions()
    {
        // Dois pontos a 2 m: 2q no balanço e 3q no vão. A 3,5 m: 3,5q no balanço e 1,5q no vão.
        Assert.Equal(3 * Q, LoosePiece.Shear(L, G, 2, tilted: false), 9);
        Assert.Equal(3.5 * Q, LoosePiece.Shear(L, G, 3.5, tilted: false), 9);
        // Um ponto a 2 m do topo: 10q·5/8 = 6,25q nele, 3,75q no pé e 4,25q logo abaixo dele.
        Assert.Equal(4.25 * Q, LoosePiece.Shear(L, G, 2, tilted: true), 9);
    }

    [Fact]
    public void Shear_strength_and_cracking_use_the_concrete_of_the_lift()
    {
        // 30 × 60, d = 0,55, fck,j = 15 MPa (fctm = 1,825 e fctd = 0,912 MPa), φ 5 c/ 20 de dois ramos: 90,3 + 42,3 kN.
        var hoops = 2 * Math.PI * 0.005 * 0.005 / 4 / 0.20;
        Assert.Equal(90.3 + 42.3, LoosePiece.ShearStrength(0.30, 0.55, hoops, 15), 0.1);
        // Estribo de sobra: VRd2 = 0,27·0,94·15/1,4·b·d = 448,7 kN.
        Assert.Equal(448.7, LoosePiece.ShearStrength(0.30, 0.55, 1, 15), 0.1);

        // Mr = 1,5·1,277·0,30·0,60²/6 = 34,48 kN·m.
        var steel = 2 * Math.PI * 0.010 * 0.010 / 4;
        var (mr, wk) = LoosePiece.Cracks(30, steel, 0.010, 0.30, 0.60, 0.55, 15);
        Assert.Equal(34.48, mr, 0.02);
        // Estádio II com αe = 15: x = 8,540 cm, III = 5,709e-4 m⁴, σs = 366 MPa; wk = 0,001/(12,5·2,25)·… pela menor das duas expressões.
        var x = (-15 * steel + Math.Sqrt(225 * steel * steel + 2 * 0.30 * 15 * steel * 0.55)) / 0.30;
        var sigma = 15 * 30 * (0.55 - x) / (0.30 * x * x * x / 3 + 15 * steel * (0.55 - x) * (0.55 - x));
        var k = 0.010 / (12.5 * 2.25) * sigma / 210e6;
        Assert.Equal(k * Math.Min(3 * sigma / 1824.7, 4 * 0.30 * 0.125 / steel + 45), wk, 1e-7);
        Assert.Equal(double.PositiveInfinity, LoosePiece.Cracks(30, 0, 0, 0.30, 0.60, 0.55, 15).Width);
    }

    [Fact]
    public void Lifting_loop_matches_the_anchorage_table_of_el_debs()
    {
        // El Debs, Concreto pré-moldado, 2000, Tabela 3.10 (p. 96): barra lisa de 250 MPa em concreto de 15 MPa, 59 φ sem gancho.
        // Aqui, com gancho (0,7) e a perna na resistência.
        var full = 250 / 1.15 * 1000 * Math.PI * 0.010 * 0.010 / 4; // 17,07 kN
        var loop = LoosePiece.Loop(2 * full - 1e-9, 90, 15)!;
        Assert.Equal(0.010, loop.Diameter);
        Assert.Equal(0.7 * 59 * 0.010, loop.Anchorage, 0.7 * 0.010);
        // 60 kN na vertical com o cabo a 45°: 42,4 kN por perna; φ 16 leva 41,5 (redução de 0,95), φ 20 leva 61,5 (0,90).
        var inclined = LoosePiece.Loop(60, 45, 15)!;
        Assert.Equal((0.020, 42.43, 61.47), (inclined.Diameter, Math.Round(inclined.Leg, 2), Math.Round(inclined.Strength, 2)));
        Assert.Null(LoosePiece.Loop(260, 90, 15)); // φ 25: 88,6 kN por perna
        Assert.Throws<ArgumentOutOfRangeException>(() => LoosePiece.Loop(60, 40, 15));
    }
}
