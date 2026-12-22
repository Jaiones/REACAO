using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Slabs;
using Reacao.Codes.Concrete.Stairs;
using Reacao.Codes.Concrete.Tanks;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Escada e reservatório em conta fechada. Escada: lance biapoiado armado longitudinalmente (R. C. Carvalho e
/// L. M. Pinheiro, Cálculo e Detalhamento de Estruturas Usuais de Concreto Armado, vol. 2, Pini, 2009, escadas).
/// Reservatório: faixa vertical da parede sob empuxo triangular (Martha, Análise de Estruturas, 2. ed., 2017) e
/// ABNT NBR 6118:2023, 11.4.1.3 e 13.4.2.
/// </summary>
public class StairAndTankTests
{
    private static readonly ConcreteDesignParameters C25 = new(25);

    [Fact]
    public void Stair_flight_load_per_horizontal_projection_and_mid_span_moment()
    {
        // Espelho 17,5 cm, piso 28 cm (tan α = 0,625), h = 12 cm, ℓ = 3,6 m, revestimento 1 kN/m², uso 3 kN/m².
        var r = Stair.Design(3.6, 0.175, 0.28, 0.12, 1, 3, C25);
        var cos = 0.28 / Math.Sqrt(0.28 * 0.28 + 0.175 * 0.175);
        var p = 25 * 0.12 / cos + 25 * 0.175 / 2 + 1 + 3;
        Assert.Equal(p, r.Load, 9);
        Assert.Equal(1.4 * p * 3.6 * 3.6 / 8, r.Md, 9);
        Assert.Equal(1.4 * p * 3.6 / 2, r.Vd, 9);
        Assert.Equal(RectangularBeamFlexure.Design(1, 0.12, 0.09, 0.03, r.Md, C25).As, r.Main.As, 12);
        Assert.Equal(Math.Max(Math.Max(0.2 * r.Main.As, 0.9e-4), 0.5 * RectangularBeamFlexure.MinimumSteel(1, 0.12, 0.09, C25, 500_000 / 1.15)), r.Distribution, 12);
        Assert.Equal(SlabShear.VRd1(1, 0.09, r.Main.As, C25), r.VRd1, 9);
        Assert.True(r.ShearOk);
    }

    [Fact]
    public void Tank_wall_strip_under_triangular_water_pressure()
    {
        // H = 2 m de água: balanço M = 10·8/6, V = 10·4/2; engastada e apoiada M = 10·8/15, V = 2·10·4/5, positivo 10·8/(15√5).
        var c = WaterTankWall.Forces(2, TankWallSupport.Cantilever);
        Assert.Equal((80 / 6.0, 0, 20.0), (c.BaseMoment, c.SpanMoment, c.BaseShear));
        var p = WaterTankWall.Forces(2, TankWallSupport.Propped);
        Assert.Equal(80 / 15.0, p.BaseMoment, 12);
        Assert.Equal(16, p.BaseShear, 12);
        Assert.Equal(80 / (15 * Math.Sqrt(5)), p.SpanMoment, 12);
        // Equilíbrio do engaste-apoio: a tampa leva γw·H²/10 e o fundo o resto da resultante γw·H²/2.
        Assert.Equal(10 * 4 / 2.0 - 10 * 4 / 10.0, p.BaseShear, 12);
    }

    [Fact]
    public void Tank_wall_steel_is_governed_by_the_crack_limit()
    {
        // Balanço de 2 m, parede de 20 cm, d = 15 cm, φ 10: a armadura do ELU (γf = 1,2) não segura wk ≤ 0,1 mm; a achada
        // segura, e 2 % a menos já não.
        var m = WaterTankWall.Forces(2, TankWallSupport.Cantilever).BaseMoment;
        var (steel, wk, sigma) = WaterTankWall.Steel(m, 0.20, 0.15, 0.010, C25);
        var uls = RectangularBeamFlexure.Design(1, 0.20, 0.15, 0.05, 1.2 * m, C25).As;
        Assert.True(steel > uls);
        Assert.True(wk <= 0.1e-3);
        double Wk(double a) => BeamCracking.Width(0.010, BeamCracking.SteelStress(1, 0.15, a, m), a / Math.Min(0.05 + 0.075, 0.10), C25).Wk;
        Assert.Equal(Wk(steel), wk, 12);
        Assert.Equal(BeamCracking.SteelStress(1, 0.15, steel, m), sigma, 9);
        Assert.True(Wk(steel / 1.02) > 0.1e-3);
    }
}
