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
}
