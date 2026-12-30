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
    public void Stair_flight_service_deflection_and_cracks()
    {
        // O mesmo lance, ψ1 = 0,4 e ψ2 = 0,3: Mqp = (g + 0,3·3)·ℓ²/8 e Mfreq = (g + 0,4·3)·ℓ²/8, g = laje + degraus +
        // revestimento; Ecs do C25 com granito = 0,8625·5600·√25 MPa (8.2.8). Flecha vertical do lance inclinado biapoiado 5·M·ℓ²/(48·EI·cos α)
        // (trabalhos virtuais no comprimento ℓ/cos α, com M(x) da projeção horizontal) com a
        // rigidez de Branson e (1 + αf), αf = 2 − ξ(1 mês) (17.3.2.1.2); fissura pelo 17.3.3.2 com φ 10.
        var segments = new[] { new StairSegment(3.6, 0.175, 0.28) };
        var cos = 0.28 / Math.Sqrt(0.28 * 0.28 + 0.175 * 0.175);
        var g = 25 * 0.12 / cos + 25 * 0.175 / 2 + 1;
        var (mqp, mfr) = ((g + 0.9) * 3.6 * 3.6 / 8, (g + 1.2) * 3.6 * 3.6 / 8);
        var ecs = 0.8625 * 5600 * 5 * 1000;
        var steel = Stair.Design(segments, 0.12, 1, 3, C25).Main.As;
        var s = Stair.Service(segments, 0.12, 1, 3, C25, ecs, steel, 0.010);
        var ei = BeamDeflection.Stiffness(1, 0.12, 0.09, steel, mqp, C25, ecs).EI;
        Assert.Equal(5 * mqp * 3.6 * 3.6 / (48 * ei * cos) * (1 + 2 - 0.68 * 0.996 * 1), s.Deflection, 9);
        Assert.Equal(3.6 / 250, s.DeflectionLimit, 12);
        var sigma = BeamCracking.SteelStress(1, 0.09, steel, mfr);
        Assert.Equal(BeamCracking.Width(0.010, sigma, steel / 0.06, C25).Wk, s.CrackWidth, 12);
        Assert.Equal(s.Deflection <= 3.6 / 250 && s.CrackWidth <= 0.3e-3, s.Ok);

        // Com a As do ELU informada, a adotada abaixo dela não atende, mesmo passando no serviço.
        var short_ = Stair.Service(segments, 0.12, 1, 3, C25, ecs, steel, 0.010, required: 1.5 * steel);
        Assert.Equal(1.5, short_.SteelRatio, 12);
        Assert.False(short_.Ok);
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
    public void Tank_wall_base_shear_without_stirrups()
    {
        // Parede de 10 cm (d = 7 cm) com 4 m de água, apoiada na tampa: V = 2·10·16/5 = 64, Vd = 76,8 kN/m (γf = 1,2),
        // acima do VRd1 de 19.4.1; com 2 m, Vd = 19,2 kN/m, passa.
        var c = new ConcreteDesignParameters(30);
        var deep = WaterTankWall.Shear(WaterTankWall.Forces(4, TankWallSupport.Propped).BaseShear, 0.07, 10e-4, c);
        Assert.Equal(76.8, deep.Vd, 9);
        Assert.Equal(SlabShear.VRd1(1, 0.07, 10e-4, c), deep.VRd1, 12);
        Assert.True(deep.Vd > deep.VRd1);
        var shallow = WaterTankWall.Shear(WaterTankWall.Forces(2, TankWallSupport.Propped).BaseShear, 0.07, 10e-4, c);
        Assert.True(shallow.Vd <= shallow.VRd1);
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

    [Fact]
    public void Stair_with_landing_takes_the_moment_where_the_shear_vanishes()
    {
        // Patamar de 1,2 m à esquerda e lance de 2,4 m (espelho 17,5, piso 28), h = 12 cm. Equilíbrio de viga biapoiada
        // com duas cargas distribuídas por trecho (Martha, Análise de Estruturas, 2. ed., 2017).
        var r = Stair.Design([StairSegment.Landing(1.2), new StairSegment(2.4, 0.175, 0.28)], 0.12, 1, 3, C25);
        var cos = 0.28 / Math.Sqrt(0.28 * 0.28 + 0.175 * 0.175);
        double p1 = 25 * 0.12 + 4, p2 = 25 * 0.12 / cos + 25 * 0.175 / 2 + 4, l = 3.6;
        var ra = (p1 * 1.2 * (l - 0.6) + p2 * 2.4 * 1.2) / l;
        var rb = p1 * 1.2 + p2 * 2.4 - ra;
        Assert.True(ra - p1 * 1.2 > 0); // a cortante zera no lance
        var a = (ra - p1 * 1.2) / p2;
        var m = ra * (1.2 + a) - p1 * 1.2 * (0.6 + a) - p2 * a * a / 2;
        Assert.Equal(1.4 * m, r.Md, 9);
        Assert.Equal(1.4 * Math.Max(ra, rb), r.Vd, 9);
        Assert.Equal(p2, r.Load, 9);
        // O patamar mais leve baixa o momento em relação ao vão todo com a carga do lance.
        Assert.True(r.Md < 1.4 * p2 * l * l / 8);
    }

    [Fact]
    public void Tank_plate_uses_wood_armer_on_each_face_and_the_crack_limit_per_layer()
    {
        // Só mx: vira a faixa da parede na face inferior, em X.
        var one = WaterTankPlate.Steel((10, 0, 0), (13, 0, 0), 0.20, 0.15, 0.010, C25);
        Assert.Equal(WaterTankWall.Steel(10, 0.20, 0.15, 0.010, C25, ultimateMoment: 13).As, one.Bottom.AsX, 12);
        Assert.Equal((0.0, 0.0, 0.0), (one.Bottom.AsY, one.Top.AsX, one.Top.AsY));

        // Só mxy = 6: Wood-Armer dá ±6 nas duas direções das duas faces; Y por dentro (d − φ).
        var twist = WaterTankPlate.Steel((0, 0, 6), (0, 0, 8), 0.20, 0.15, 0.010, C25);
        Assert.Equal(WaterTankWall.Steel(6, 0.20, 0.14, 0.010, C25, ultimateMoment: 8).As, twist.Top.AsY, 12);
        Assert.Equal(twist.Bottom.AsX, twist.Top.AsX, 12);
        Assert.True(twist.Top.Wk <= 0.1e-3);
    }

    [Fact]
    public void Tank_face_adds_the_pull_of_the_other_walls_to_the_bending()
    {
        const double t = 0.20, d = 0.16, fyd = 500_000 / 1.15; // d − t/2 = 6 cm
        double Face(double m, double n) => WaterTankWall.Face(0, 0, m, n, t, d, 0.010, C25).As;
        // Só flexão: a mesma da faixa. Tração centrada de 400 kN/m: metade em cada face. M = 6 e N = 400: 200 ± 6/0,12.
        Assert.Equal(WaterTankWall.Steel(0, t, d, 0.010, C25, ultimateMoment: 30).As, Face(30, 0), 12);
        Assert.Equal(200 / fyd, Face(0, 400), 12);
        Assert.Equal(250 / fyd, Face(6, 400), 12);
        // Grande excentricidade: M − N·0,06 = 30 e mais N/fyd. As duas contas dão o mesmo na fronteira M = N·0,06.
        Assert.Equal(WaterTankWall.Steel(0, t, d, 0.010, C25, ultimateMoment: 30).As + 100 / fyd, Face(36, 100), 12);
        Assert.Equal(400 / fyd, Face(24, 400), 12);
        // Em serviço, a tração sozinha já abre a fissura: a armadura sobe até o limite.
        var (steel, wk) = WaterTankWall.Face(0, 200, 0, 280, t, d, 0.010, C25);
        Assert.True(steel > 140 / fyd * 1.01 && wk <= 0.1e-3);
    }
}
