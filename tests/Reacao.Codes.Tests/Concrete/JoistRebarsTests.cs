using Reacao.Catalogs;
using Reacao.Codes.Design;
using Reacao.Codes.Concrete;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>Barras da treliçada: vigotas a meio entre-eixo da borda e só o que falta depois dos banzos da treliça. Contas à mão.</summary>
public class JoistRebarsTests
{
    // 3,0 × 4,0 m com as vigotas em y, a cada 42 cm; TB 12M tem dois banzos inferiores φ5: 2 × 0,196 = 0,393 cm².
    private static StructuralModel Model()
    {
        var m = new StructuralModel();
        m.SetPlate(new Plate(1, [new(0, 0, 3), new(3, 0, 3), new(3, 4, 3), new(0, 4, 3)], 0.16, Reacao.Catalogs.Materials.Concrete.FromFck(25).ToCoreMaterial(), 0.5)
        {
            System = new SlabSystem(SlabType.Lattice) { Direction = new Vector3(0, 1, 0), RibSpacing = 0.42, RibWidth = 0.10, TotalHeight = 0.16, Topping = 0.04, Product = "TB 12M", PinnedRibs = true },
        });
        return m;
    }

    private sealed class NoForces : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations => [];
        public IReadOnlyList<SectionForces> Stations(int member, string combination) => [];
    }

    [Fact]
    public void Extra_bar_covers_what_the_girder_lacks_in_every_joist()
    {
        var bars = ConcreteMemberDesigner.JoistRebars(Model(), 1, 0.80e-4, 0)!.Bars;
        // Faltam 0,407 cm²: duas φ5 (0,393) não chegam, uma φ8 (0,503) cobre com menos aço que duas φ6,3 (0,623).
        var extra = Assert.Single(bars, b => b.Mark == "N1");
        Assert.Equal((0.008, 7), (extra.Diameter, extra.Count)); // a primeira a 0,21 m da borda x = 3: eixos em 2,79 − 0,42k, o 7º em 0,27 m
        Assert.Equal(0.27, Math.Min(extra.Points[0].X, extra.Points[0].X + 6 * extra.Spacing * extra.Direction.X), 9);
        Assert.Equal(4.08, (extra.Points[1] - extra.Points[0]).Length, 9); // 4 cm além de cada borda
        Assert.Equal(0, extra.Points[1].X - extra.Points[0].X, 9);
        Assert.Equal(["N1", "N7", "N7", "N4", "N4", "N5", "N6"], bars.Select(b => b.Mark));
        Assert.All(bars.Skip(3), m => Assert.True(Math.PI * m.Diameter * m.Diameter / 4 / m.Spacing >= 0.9e-4 - 1e-9));
    }

    // Força de 2 kN (1,4·2 = 2,8 kN) na capa de 4 cm, ℓ0 = 42 − 10 = 32 cm e d = 2 cm: manda a borda na vigota, 2,8/π = 0,891 kN·m/m (Timoshenko e
    // Woinowsky-Krieger, Theory of Plates and Shells, 2ª ed., art. 51), e As ≈ 0,891/(43,48·0,0186) = 1,10 cm²/m, acima de 0,9. A malha a cobre.
    [Fact]
    public void Topping_mesh_covers_a_point_force_between_the_joists()
    {
        var m = Model();
        Assert.Null(ConcreteMemberDesigner.RibbedFlange(m, m.Plates.Single())); // sem força, entre-eixo até 65 cm dispensa (13.2.4.2 a)
        var live = m.AddLoadCase(new LoadCase("Q"));
        live.Add(new NodalLoad(m.AddNode(1, 1.5, 2, 3), Fz: -2));
        m.AddCombination("ELU", (live, 1.4));
        var flange = ConcreteMemberDesigner.RibbedFlange(m, m.Plates.Single())!.Value;
        Assert.Equal(0.891, flange.Md, 0.001);
        Assert.Equal(1.10e-4, flange.As, 0.02e-4);
        Assert.True(flange.Ok && flange.Punching > 0);
        Assert.All(ConcreteMemberDesigner.JoistRebars(m, 1, 0.80e-4, 0)!.Bars.Where(b => b.Mark is "N5" or "N6"), b => Assert.True(Math.PI * b.Diameter * b.Diameter / 4 / b.Spacing >= flange.As - 1e-9));
    }

    // C25 e φ8 (ℓb = 30,2 cm): a barra leva sozinha 5,4·d/ℓ·As = 5,4·0,131/4·0,80 = 0,14 cm² de 0,50, ou 0,28·ℓb: manda o mínimo de
    // 10 cm (9.4.2.5). Viga de 12 cm: 9,5 cm da face de dentro à de fora menos o cobrimento, gancho. De 30 cm: reta, 4 cm além do eixo.
    [Theory]
    [InlineData(0.12, true)]
    [InlineData(0.30, false)]
    public void Extra_bar_anchors_in_the_edge_beam(double width, bool hooked)
    {
        var m = Model();
        var section = new Reacao.Catalogs.Sections.RectangleSection(width, 0.40).ToCoreSection();
        m.AddMember(new Member(1, m.AddNode(1, 0, 0, 3), m.AddNode(2, 3, 0, 3), section, Reacao.Catalogs.Materials.Concrete.FromFck(25).ToCoreMaterial()) { Design = new MemberDesign { Role = MemberRole.Beam } });
        var r = ConcreteMemberDesigner.JoistRebars(m, 1, 0.80e-4, 0)!;
        var extra = Assert.Single(r.Bars, b => b.Mark == "N1");
        Assert.Equal(hooked ? -(width / 2 - r.Cover - 0.004) : -0.04, extra.Points.Min(p => p.Y), 9);
        Assert.Equal(4.04, extra.Points.Max(p => p.Y), 9); // a outra borda não tem viga
        Assert.Equal(hooked, extra.Points.Count > 2);
        Assert.True(extra.Points.Max(p => p.Z) <= 3 + 0.08 - r.Cover + 1e-9);

        // O que ancora: a φ8 (com gancho, trecho/0,7) mais os dois banzos φ5 da treliça, retos até a face de fora.
        var concrete = new ConcreteDesignParameters(25);
        var room = width - r.Cover;
        double Share(double length, double phi) => Math.PI * phi * phi / 4 * Math.Min(1, length / Reacao.Codes.Concrete.Detailing.Anchorage.Basic(phi, concrete));
        var (area, span, _) = ConcreteMemberDesigner.RibAnchored(m, m.Plates.First(), 0.80e-4)!.Value;
        Assert.Equal(Share(hooked ? room / 0.7 : width / 2 + 0.04, 0.008) + 2 * Share(room, 0.005), area, 7);
        Assert.Equal(4, span, 9);
        Assert.Null(ConcreteMemberDesigner.RibAnchored(Model(), Model().Plates.First(), 0.80e-4)); // sem viga de borda
    }

    // Faltam 1,15 cm²: uma φ12,5 (1,23) cobre com menos aço que duas φ10 (1,57). Na viga de 14 cm sobram 11,5 cm retos, e em C25 a
    // φ12,5 pede 0,3·ℓb = 14 cm (9.4.2.5): vão duas φ10, que pedem 11,3. Na de 20 cm, a φ12,5 cabe.
    [Theory]
    [InlineData(0.14, 0.010, 14)]
    [InlineData(0.20, 0.0125, 7)]
    public void Extra_bar_is_thinner_where_the_hook_does_not_fit(double width, double phi, int count)
    {
        var m = Model();
        var section = new Reacao.Catalogs.Sections.RectangleSection(width, 0.40).ToCoreSection();
        m.AddMember(new Member(1, m.AddNode(1, 0, 0, 3), m.AddNode(2, 3, 0, 3), section, Reacao.Catalogs.Materials.Concrete.FromFck(25).ToCoreMaterial()) { Design = new MemberDesign { Role = MemberRole.Beam } });
        var extra = ConcreteMemberDesigner.JoistRebars(m, 1, 1.54e-4, 0)!.Bars.Where(b => b.Mark == "N1").ToList();
        Assert.All(extra, b => Assert.Equal(phi, b.Diameter));
        Assert.Equal(count, extra.Sum(b => b.Count));
        Assert.Null(ConcreteMemberDesigner.RibAnchored(m, m.Plates.First(), 1.54e-4)!.Value.Short);
    }

    // Duas biapoiadas de 4,0 m em y lado a lado na linha das vigotas (y = 4): vão de 4 m, menor lado de 3 m.
    [Theory]
    [InlineData(0.80e-4, 0.9e-4)] // 0,15 × 0,80 / 0,42 = 0,29 cm²/m: manda o mínimo de 0,9
    [InlineData(4.20e-4, 1.5e-4)] // 0,15 × 4,20 / 0,42 = 1,5 cm²/m
    public void Pinned_joists_get_one_short_top_bar_over_the_beam_between_two_slabs(double asPerRib, double need)
    {
        var m = Model();
        var first = m.Plates.First();
        m.SetPlate(first with { Id = 2, Outline = [new(0, 4, 3), new(3, 4, 3), new(3, 8, 3), new(0, 8, 3)] });
        var steel = m.Plates.ToDictionary(p => p.Id, p => ConcreteMemberDesigner.JoistCrackSteel(p, asPerRib)!.Value);
        Assert.Equal((double.NaN, need), (steel[1].TopX, Math.Round(steel[1].TopY, 9)));

        var top = Assert.Single(ConcreteMemberDesigner.JoistRebars(m, 1, asPerRib, 0, steel)!.Bars, b => b.Mark.StartsWith("N3", StringComparison.Ordinal));
        Assert.True(Math.PI * top.Diameter * top.Diameter / 4 / top.Spacing >= need - 1e-9);
        Assert.Equal(2, top.Points.Count); // reta: na capa não há altura para a perna
        Assert.Equal((3.25, 4.75), (Math.Round(top.Points.Min(p => p.Y), 6), Math.Round(top.Points.Max(p => p.Y), 6))); // 0,25 × 3 m para cada lado
        // A comum sai numa laje só; a borda de fora de cada uma ganha a N4, 0,20 × 3 m para dentro.
        Assert.DoesNotContain(ConcreteMemberDesigner.JoistRebars(m, 2, asPerRib, 0, steel)!.Bars, b => b.Mark[..2] == "N3");
        var edge = Assert.Single(ConcreteMemberDesigner.JoistRebars(m, 2, asPerRib, 0, steel)!.Bars, b => b.Mark[..2] == "N4");
        Assert.Equal(7.40, edge.Points.Min(p => p.Y), 6);
        // Vigota contínua não usa a construtiva.
        Assert.Null(ConcreteMemberDesigner.JoistCrackSteel(first with { System = first.System! with { PinnedRibs = false } }, asPerRib));
    }

    [Fact]
    public void Joists_that_land_on_the_beam_give_the_shared_bar_when_the_other_slab_runs_along_it()
    {
        // A laje 1 tem as vigotas em x, paralelas à viga y = 4; as da laje 2, em y, chegam nela.
        var m = Model();
        var first = m.Plates.First();
        m.SetPlate(first with { System = first.System! with { Direction = new Vector3(1, 0, 0) } });
        m.SetPlate(first with { Id = 2, Outline = [new(0, 4, 3), new(3, 4, 3), new(3, 8, 3), new(0, 8, 3)] });
        var steel = m.Plates.ToDictionary(p => p.Id, p => ConcreteMemberDesigner.JoistCrackSteel(p, 0.80e-4)!.Value);
        Assert.DoesNotContain(ConcreteMemberDesigner.JoistRebars(m, 1, 0.80e-4, 0, steel)!.Bars, b => b.Mark[..2] == "N3");
        Assert.Single(ConcreteMemberDesigner.JoistRebars(m, 2, 0.80e-4, 0, steel)!.Bars, b => b.Mark[..2] == "N3");
    }

    [Fact]
    public void Topping_mesh_laps_over_the_beam_only_where_the_next_slab_has_a_topping()
    {
        // A laje 2 ocupa metade da borda y = 4 da laje 1 (x de 0 a 1,5).
        var m = Model();
        m.SetPlate(m.Plates.First() with { Id = 2, Outline = [new(0, 4, 3), new(1.5, 4, 3), new(1.5, 8, 3), new(0, 8, 3)] });
        IEnumerable<RebarPlacement> Mesh(int id) => ConcreteMemberDesigner.JoistRebars(m, id, 0.39e-4, 0)!.Bars.Where(b => b.Mark[..2] is "N5" or "N6" && Math.Abs(b.Points[1].X - b.Points[0].X) < 1e-9);
        var one = Mesh(1).ToList();
        Assert.Equal(2, one.Count);
        var (into, stops) = (one.Max(b => b.Points.Max(p => p.Y)), one.Min(b => b.Points.Max(p => p.Y)));
        Assert.True(stops < 4);
        var back = Assert.Single(Mesh(2)).Points.Min(p => p.Y);
        Assert.Equal(into - 4, 4 - back, 9); // metade do traspasse em cada laje
        // C25, φ5 CA-60 liso (η1 = 1): ℓb = 51 cm, traspasse de 2·ℓb com todas as barras na mesma seção, reduzido pela folga de aço.
        Assert.InRange(into - back, 0.90, 1.15);
        Assert.All(one, b => Assert.True(b.Points.Min(p => p.Y) > 0));
    }

    [Fact]
    public void Bars_stop_at_the_openings()
    {
        var m = Model();
        m.SetPlate(m.Plates.First() with { Openings = [[new(1, 1, 3), new(2, 1, 3), new(2, 2, 3), new(1, 2, 3)]] });
        Assert.All(ConcreteMemberDesigner.JoistRebars(m, 1, 0.80e-4, 0)!.Bars.Where(b => b.Mark[..2] is "N1" or "N5" or "N6"), b =>
        {
            for (var i = 0; i < b.Count; i++)
            {
                var (p, q) = (b.Points[0] + b.Direction * (i * b.Spacing), b.Points[1] + b.Direction * (i * b.Spacing));
                Assert.False(Math.Max(Math.Min(p.X, q.X), 1) <= Math.Min(Math.Max(p.X, q.X), 2) && Math.Max(Math.Min(p.Y, q.Y), 1) <= Math.Min(Math.Max(p.Y, q.Y), 2));
            }
        });
    }

    [Theory]
    [InlineData(3.9, 0)]
    [InlineData(4.0, 1)]
    [InlineData(5.0, 2)]
    [InlineData(6.0, 2)]
    public void Cross_ribs_follow_the_usual_2_m_rule(double span, int count)
    {
        // Uma a 4 m e duas a 6 m (NBR 6118:1980, em Cunha, EESC-USP, 2012, p. 12), no máximo a cada 2 m; TB 12: 2 φ8 (Laje Fácil, 2007).
        var m = Model();
        m.SetPlate(m.Plates.First() with { Outline = [new(0, 0, 3), new(3, 0, 3), new(3, span, 3), new(0, span, 3)] });
        var bars = ConcreteMemberDesigner.JoistRebars(m, 1, 0.80e-4, 0)!.Bars.Where(b => b.Mark[..2] == "N7").ToList();
        Assert.Equal(count == 0 ? 0 : 2, bars.Count);
        Assert.All(bars, b =>
        {
            Assert.Equal((count, 0.008), (b.Count, b.Diameter));
            Assert.Equal(0, b.Points[1].Y - b.Points[0].Y, 9); // de través às vigotas
            Assert.Equal(3.08, (b.Points[1] - b.Points[0]).Length, 9);
            Assert.InRange(span / (count + 1), 1.5, 2);
        });
    }

    [Fact]
    public void Quantities_count_the_joist_slab_steel()
    {
        var m = Model();
        var ribbed = new Dictionary<int, RibSteelNeed> { [1] = new(0.80e-4, 0) };
        var slab = Assert.Single(ConcreteMemberDesigner.Quantities(m, new NoForces(), ribbedSteel: ribbed).Slabs);
        var bars = ConcreteMemberDesigner.PlateRebars(m, 1, ConcreteMemberDesigner.WithJoists(m, null, ribbed), null, ribbed)!.Bars;
        Assert.Contains(bars, b => b.Mark == "N1");
        Assert.Equal(bars.Sum(b => b.Count), slab.Steel.Sum(s => s.Quantity));
        Assert.True(slab.SteelMass > 0);
    }

    [Fact]
    public void Girder_alone_needs_no_extra_bar_and_solid_slab_is_not_a_joist_slab()
    {
        Assert.DoesNotContain(ConcreteMemberDesigner.JoistRebars(Model(), 1, 0.39e-4, 0)!.Bars, b => b.Mark == "N1");
        var solid = new StructuralModel();
        solid.SetPlate(Model().Plates.First() with { System = null });
        Assert.Null(ConcreteMemberDesigner.JoistRebars(solid, 1, 1e-4, 0));
    }
}
