using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>Lista de ferros da parede (NBR 6118:2023, 9.4.2.4 e 9.5.2.2), contra contagens e comprimentos feitos à mão.</summary>
public class WallScheduleTests
{
    private static readonly Material C30 = new("C30", 26e6, 25, 13e6, 1e-5, 2.5) { Kind = MaterialKind.CastInPlaceConcrete };
    private static readonly SlabLayer?[] Mesh = [new(0.010, 0.15), new(0.008, 0.20), new(0.008, 0.20), new(0.008, 0.20)];
    // φ 10: ℓb = 25φ·… = φ/4·fyd/fbd; na horizontal, má aderência (0,7).
    private static double Lb(double phi, bool vertical) => Anchorage.Basic(phi, new ConcreteDesignParameters(30), goodBond: vertical);
    private static double Cm(double v) => Math.Ceiling(v * 100 - 1e-6) / 100;

    private static Plate Wall(int id, double x0, double x1, double z0, double z1, params IReadOnlyList<Vector3>[] openings) =>
        new(id, [new(x0, 0, z0), new(x1, 0, z0), new(x1, 0, z1), new(x0, 0, z1)], 0.20, C30, 0.5) { Kind = PlateKind.Wall, Openings = openings };

    private static StructuralModel Model(params Plate[] plates)
    {
        var m = new StructuralModel();
        foreach (var p in plates)
            m.SetPlate(p);
        return m;
    }

    private static List<BarMark> Marks(StructuralModel m, int position, int plate = 1, SlabLayer?[]? mesh = null) =>
        [.. ConcreteMemberDesigner.WallSchedule(m, m.Plates.First(p => p.Id == plate), mesh ?? Mesh, 0.03).Where(b => b.Mark.Split('-')[0] == $"N{position}")];

    [Fact]
    public void Free_wall_has_both_meshes_turned_at_the_ends_and_starters()
    {
        var m = Model(Wall(1, 0, 6, 0, 3));
        // Verticais: (6 − 0,07)/0,15 = 39,5, 41 barras; 3 m menos dois cobrimentos mais a dobra de 14 cm no topo.
        var v = Assert.Single(Marks(m, 1));
        Assert.Equal((41, 3.08), (v.Quantity, Math.Round(v.Length, 6)));
        var h = Assert.Single(Marks(m, 3));
        // Horizontais: (3 − 0,068)/0,20 = 14,7, 16 barras; 6 m menos os cobrimentos mais as duas dobras.
        Assert.Equal((16, 6.22), (h.Quantity, Math.Round(h.Length, 6)));
        var s = Assert.Single(Marks(m, 5));
        Assert.Equal((41, Cm(3 * Lb(0.010, true))), (s.Quantity, Math.Round(s.Length, 6)));
        Assert.Empty(Marks(m, 7));
        Assert.Empty(ConcreteMemberDesigner.WallSchedule(m, m.Plates.First(), [Mesh[0], null, Mesh[2], Mesh[3]], 0.03));
    }

    [Fact]
    public void Opening_cuts_the_bars_and_puts_them_back_on_the_sides()
    {
        IReadOnlyList<Vector3> door = [new(2, 0, 0), new(3.2, 0, 0), new(3.2, 0, 2.1), new(2, 0, 2.1)];
        var m = Model(Wall(1, 0, 6, 0, 3, door));
        var v = Marks(m, 1);
        // A porta de 1,2 m corta 8 verticais, que ficam só na verga (90 cm) com dobra nas duas pontas e sem espera.
        Assert.Equal([33, 8], v.Select(b => b.Quantity));
        Assert.Equal(0.9 + 2 * (0.14 - 0.03), v[1].Length, 6);
        Assert.Equal(33, Assert.Single(Marks(m, 5)).Quantity);
        // Reforço da frente: 4 verticais de cada lado (metade de 8) e, só em cima, 6 horizontais (metade de 10,5).
        var extra = Marks(m, 7);
        Assert.Equal(8, extra.Where(b => b.Diameter == 0.010).Sum(b => b.Quantity));
        Assert.Equal(Cm(Math.Min(2.1 + 2 * Lb(0.010, true), 2.94)), extra.Single(b => b.Diameter == 0.010).Length, 6);
        Assert.Equal(6 + 6, extra.Where(b => b.Diameter == 0.008 && Math.Abs(b.Length - Cm(1.2 + 2 * Lb(0.008, false))) < 1e-6).Sum(b => b.Quantity));
    }

    [Fact]
    public void Continuous_walls_splice_once_and_corners_anchor()
    {
        var corner = new Plate(3, [new(6, 0, 0), new(6, 4, 0), new(6, 4, 3), new(6, 0, 3)], 0.20, C30, 0.5) { Kind = PlateKind.Wall };
        var m = Model(Wall(1, 0, 6, 0, 3), Wall(2, 0, 6, 3, 6), corner);
        // De baixo: do cobrimento até ℓ0t = 2ℓb dentro da de cima, que não tem espera.
        Assert.Equal(Cm(3 - 0.03 + 2 * Lb(0.010, true)), Assert.Single(Marks(m, 1)).Length, 6);
        Assert.Empty(Marks(m, 5, plate: 2));
        // Horizontal: dobra livre em x = 0 e ℓb no canto com a outra parede.
        Assert.Equal(Cm(6 + 0.11 + Lb(0.008, false)), Assert.Single(Marks(m, 3)).Length, 6);
    }

    [Fact]
    public void Long_bars_are_split_at_the_commercial_length()
    {
        var h = Assert.Single(Marks(Model(Wall(1, 0, 20, 0, 3)), 3));
        // 20,22 m em dois pedaços de até 12 m, com uma emenda de 2ℓb.
        Assert.Equal((32, Cm((20.22 + 2 * Lb(0.008, false)) / 2)), (h.Quantity, Math.Round(h.Length, 6)));
    }

    [Fact]
    public void Triangular_wall_bars_follow_the_outline()
    {
        var m = Model(new Plate(1, [new(0, 0, 0), new(6, 0, 0), new(0, 0, 3)], 0.20, C30, 0.5) { Kind = PlateKind.Wall });
        var v = Marks(m, 1);
        // Área do triângulo: a soma das verticais sem as pontas é perto de 9 m² / 0,15 m.
        Assert.InRange(v.Sum(b => b.TotalLength - 0.08 * b.Quantity), 9 / 0.15 * 0.95, 9 / 0.15 * 1.05);
    }

    [Theory]
    // φ 10 a cada 15 cm: com φt 8, 20φt = 16 cm segura a vizinha de cada lado, 1 grampo a cada 3; φt 5 e 6,3 (10 e 12,6 cm) só a própria barra.
    [InlineData(0.010, 0.15, 0.008, 0.008, 3, 0.12)]
    // Com a horizontal de 6,3, φt 8 sairia para o cobrimento: 5 mm em cada vertical.
    [InlineData(0.010, 0.15, 0.0063, 0.005, 1, 0.12)]
    // φ 12,5 a cada 10 cm: φt 5 já alcança a vizinha; na altura, 12φ = 15 cm.
    [InlineData(0.0125, 0.10, 0.008, 0.005, 3, 0.15)]
    public void Ties_hold_the_bars_within_twenty_diameters(double phi, double spacing, double horizontal, double tie, int every, double up)
    {
        SlabLayer?[] mesh = [new(phi, spacing), new(phi, spacing), new(horizontal, 0.15), new(horizontal, 0.15)];
        Assert.Equal((tie, every, up), ConcreteMemberDesigner.WallTies(0.20, mesh));
        var m = Model(Wall(1, 0, 6, 0, 3));
        var ties = Assert.Single(ConcreteMemberDesigner.WallSchedule(m, m.Plates.First(), mesh, 0.03, tied: true), b => b.Mark == "N8");
        // Todas as verticais têm um grampo nela ou a até uma barra de distância.
        var bars = Marks(m, 1, mesh: mesh).Single().Quantity;
        Assert.Equal((int)Math.Ceiling(bars / (double)every) * (int)Math.Ceiling(3 / up - 1e-9), ties.Quantity);
        Assert.Equal((tie, Cm(0.20 - 0.06 - tie + 2 * Math.Max(5 * tie, 0.05))), (ties.Diameter, Math.Round(ties.Length, 6)));
        Assert.Empty(Marks(m, 8, mesh: mesh));
    }
}
