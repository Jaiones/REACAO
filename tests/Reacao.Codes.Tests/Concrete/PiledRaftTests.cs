using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Codes.Concrete.Slabs;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Radier estaqueado: punção pela ABNT NBR 6118:2023, 19.5.2 e 19.5.3, em conta fechada (perímetros dos contornos C e
/// C' de pilar retangular e circular), e carga na estaca contra a admissível.
/// </summary>
public class PiledRaftTests
{
    private static readonly ConcreteDesignParameters C30 = new(30);

    [Fact]
    public void Column_punching_discounts_only_the_piles_inside_C1()
    {
        // d = 1,0 m: C' a 2 m das faces de um pilar 0,6 × 0,6. Estaca a 2,0 m do centro (1,7 m da face): dentro;
        // a 2,7 m na diagonal (dx = dy = 1,6, distância 2,26 m): fora; a 3,0 m no eixo (2,7 m da face): fora.
        var col = new RaftColumn(0, 0, 0.6, 0.6, 6000);
        RaftPile[] piles = [new(2.0, 0, 0.5, 800, 1100, 1000), new(1.9, 1.9, 0.5, 800, 1100, 1000), new(0, 3.0, 0.5, 800, 1100, 1000)];
        Assert.Single(PiledRaft.InsideC1(col, piles, 1.0));

        var r = PiledRaft.Column(col, piles, 1.0, 1.0, 0.005, 0.005, C30, 1.1);
        var expected = Punching.Interior(0.6, 0.6, 1.0, 1.0, 0.005, 0.005, 6000 - 1100, C30, slabThickness: 1.1);
        Assert.Equal(expected.TauSdC1, r.TauSdC1, 6);
        // u' = 2,4 + 2π·2 = 14,966 m; τSd = 4900/(14,966·1) = 327,4 kN/m².
        Assert.Equal(4900 / (2.4 + 4 * Math.PI), r.TauSdC1, 1);
    }

    [Fact]
    public void Pile_punching_uses_circular_contours_and_capacity_flags_tension()
    {
        // Estaca D = 0,5 m, Rd = 1100 kN, d = 1,0 m: u0 = π·0,5 = 1,571 m → τ = 700,3 kN/m²;
        // u1 = π·4,5 = 14,137 m → τ = 77,8 kN/m².
        var pile = new RaftPile(0, 0, 0.5, 800, 1100, 1000);
        var r = PiledRaft.Pile(pile, 1.0, 1.0, 0.005, 0.005, C30);
        Assert.Equal(700.3, r.TauSdC, 1);
        Assert.Equal(77.8, r.TauSdC1, 1);
        Assert.True(r.Ok);

        // Estaca de canto a 0,60 m das duas bordas: C' de raio R = 0,40 + 2·1,375 = 3,15 m, cortado pelas bordas, fica
        // com o arco R·(π/2 + 2·asen(0,60/R)) = 6,155 m.
        var corner = new RaftPile(3.9, 3.9, 0.8, 433, 603.9, 686);
        var raft = (-4.5, -4.5, 4.5, 4.5);
        var r3 = 3.15;
        Assert.Equal(r3 * (Math.PI / 2 + 2 * Math.Asin(0.6 / r3)), PiledRaft.ArcInside(3.9, 3.9, r3, raft), 2);
        var c = PiledRaft.Pile(corner, 1.375, 1.375, 0.0018, 0.0018, C30, raft);
        Assert.Equal(603.9 / (6.155 * 1.375), c.TauSdC1, 0);
        Assert.True(c.Ok);

        // O contorno medido na malha dá o mesmo arco, e o resto da força (vizinhas menos pilares) só entra em C'.
        Assert.Equal(PiledRaft.ArcInside(3.9, 3.9, r3, raft), PiledRaft.ArcInside(3.9, 3.9, r3, (x, y) => Math.Abs(x) <= 4.5 && Math.Abs(y) <= 4.5), 2);
        var group = PiledRaft.Pile(corner, 1.375, 1.375, 0.0018, 0.0018, C30, 6.155, 100);
        Assert.Equal(c.TauSdC, group.TauSdC, 9);
        Assert.Equal(703.9 / (6.155 * 1.375), group.TauSdC1, 6);
        Assert.Equal(0, PiledRaft.Pile(corner, 1.375, 1.375, 0.0018, 0.0018, C30, 6.155, -700).TauSdC1);

        Assert.Equal(0.8, PiledRaft.PileUtilization(pile), 9);
        Assert.True(double.IsPositiveInfinity(PiledRaft.PileUtilization(pile with { Service = -50 })));
    }

    [Fact]
    public void Raft_steel_is_governed_by_the_minimum_in_a_thick_raft()
    {
        // Radier de 1,50 m, C30, Md = 290,6 kN·m/m em X (d = 1,438 m): flexão pede As ≈ 290,6/(434 783·0,99·1,438) ≈ 4,7
        // cm²/m; a mínima de 17.3.5.2.1 é 0,15 %·1,50 = 22,5 cm²/m (o momento mínimo 0,8·W0·1,3·fct,m dá menos) e governa.
        var s = PiledRaft.Reinforcement(290.6, 0, 0, 1.50, 1.438, 1.418, C30);
        Assert.Equal(22.5, s.BottomX * 1e4, 6);
        Assert.Equal(22.5, s.TopY * 1e4, 6);
        Assert.InRange(WoodArmer.SteelPerMeter(290.6, 1.50, 1.438, C30) * 1e4, 4.5, 5.0);

        // Laje fina com momento grande: a flexão governa e mxy soma |mxy| nas duas direções (Wood e Armer).
        var thin = PiledRaft.Reinforcement(100, 0, 20, 0.30, 0.25, 0.24, C30);
        Assert.Equal(WoodArmer.SteelPerMeter(120, 0.30, 0.25, C30), thin.BottomX, 12);
    }
}
