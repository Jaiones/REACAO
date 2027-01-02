using Reacao.Catalogs;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Barras da nervurada para o Revit: nervuras no meio de cada entre-eixo, positivas 4 cm além do contorno (20.1 da ABNT
/// NBR 6118:2023), negativos como na maciça e superior da região maciça. Contas à mão.
/// </summary>
public class RibbedRebarsTests
{
    private static StructuralModel Model()
    {
        var m = new StructuralModel();
        var system = new SlabSystem(SlabType.Ribbed) { TwoWay = true, RibSpacing = 0.60, RibWidth = 0.13, TotalHeight = 0.26, Topping = 0.05 };
        m.SetPlate(new Plate(1, [new(0, 0, 3), new(6, 0, 3), new(6, 4.8, 3), new(0, 4.8, 3)], 0.26,
            Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial(), 0.5)
        {
            LocalAxisX = new Vector3(1, 0, 0),
            System = system,
            Regions = [new SlabRegion(SlabRegionKind.Solid, [new(0, 0, 3), new(1.2, 0, 3), new(1.2, 1.2, 3), new(0, 1.2, 3)]) { Thickness = 0.26 }],
        });
        return m;
    }

    [Fact]
    public void Ribs_regions_and_topping_get_bar_sets()
    {
        // 1,4 cm² por nervura: φ8 pede 3 barras (0,50 cm² cada), φ10 duas (1,57 cm²). Em y (4,8 m) cabem 8 nervuras de x,
        // no meio dos entre-eixos (0,30 a 4,50 m); em x (6 m), 10 nervuras de y.
        Assert.Equal((0.0125, 1, true), ConcreteMemberDesigner.RibBars(1.1e-4, 0.08, 0.019)); // 1,23 cm², e não 2 φ10 (1,57)
        var r = ConcreteMemberDesigner.RibbedRebars(Model(), 1, 1.4e-4, 1.0e-4, 10e-4)!;
        var n1 = r.Bars.Where(b => b.Mark == "N1").ToList();
        Assert.Equal(2, n1.Count);
        Assert.All(n1, b => Assert.Equal((0.010, 8, 0.60), (b.Diameter, b.Count, b.Spacing)));
        Assert.Equal(-0.04, n1[0].Points[0].X, 9);
        Assert.Equal(6.04, n1[0].Points[1].X, 9);
        // As duas barras ficam a bw/2 − c − φ/2 do eixo da primeira nervura (y = 0,30).
        var c = r.Cover;
        Assert.Equal(0.30 - (0.065 - c - 0.005), n1.Min(b => b.Points[0].Y), 9);
        Assert.Equal(10, r.Bars.First(b => b.Mark == "N2").Count);
        // Negativos com 1,0 cm² por entre-eixo de 0,60 = 1,67 cm²/m, e a malha da mesa.
        Assert.Contains(r.Bars, b => b.Mark.StartsWith("N4", StringComparison.Ordinal));
        Assert.Contains(r.Bars, b => b.Mark == "N5");
        // Região maciça: 10 cm²/m na menor bitola que cabe (φ12,5 c/ 12: 10,2 cm²/m), dentro de 0 a 1,2 m.
        var n7 = r.Bars.Single(b => b.Mark == "N7");
        var layer = SlabDetailing.Choose(10e-4, 0.26, main: true, [.. SlabDetailing.Standard, 0.020])!;
        Assert.Equal((layer.Diameter, layer.Spacing), (n7.Diameter, n7.Spacing));
        Assert.True(layer.AreaPerMeter >= 10e-4);
        Assert.All(n7.Points, p => Assert.InRange(p.X, 0, 1.2));
    }

    [Fact]
    public void Bars_stop_at_the_opening()
    {
        // Abertura de 1,2 × 1,2 m: corta as nervuras de x em y = 2,10 e 2,70 e as de y em x = 2,70 e 3,30, duas barras em cada.
        var m = Model();
        m.SetPlate(m.Plates.Single() with { Openings = [[new(2.4, 1.8, 3), new(3.6, 1.8, 3), new(3.6, 3.0, 3), new(2.4, 3.0, 3)]] });
        double Total(MemberRebars r, string mark) => r.Bars.Where(b => b.Mark.Split('-')[0] == mark).Sum(b => b.Count * b.Points.Zip(b.Points.Skip(1), (p, q) => (q - p).Length).Sum());
        var (whole, cut) = (ConcreteMemberDesigner.RibbedRebars(Model(), 1, 1.4e-4, 1.0e-4, 10e-4)!, ConcreteMemberDesigner.RibbedRebars(m, 1, 1.4e-4, 1.0e-4, 10e-4)!);
        foreach (var mark in new[] { "N1", "N2" })
            Assert.Equal(Total(whole, mark) - 2 * 2 * (1.2 + 2 * cut.Cover), Total(cut, mark), 6);
        foreach (var b in cut.Bars.Where(b => b.Mark[..2] is "N1" or "N2" or "N5" or "N6"))
            for (var k = 0; k < b.Count; k++)
                for (var t = 0.0; t <= 1; t += 0.02)
                {
                    var p = b.Points[0] + (b.Points[^1] - b.Points[0]) * t + b.Direction * (k * b.Spacing);
                    Assert.False(p.X is > 2.4 and < 3.6 && p.Y is > 1.8 and < 3.0, $"{b.Mark} em {p}");
                }
    }

    /// <summary>
    /// Entre-eixo de 1,00 m: as nervuras são vigas no cortante (NBR 6118:2023, 13.2.4.2). Duas barras embaixo levam estribo fechado; uma
    /// só, grampo de um ramo. Nada nas aberturas nem na região maciça, e tudo dentro do cobrimento.
    /// </summary>
    [Theory]
    [InlineData(3.0e-4, RebarKind.Stirrup, 0.13)] // d = 22,5 cm: 0,6·d = 13,5 cm; 2 ramos de 5 mm a cada 13 cm dão 3,0 cm²/m
    [InlineData(0.4e-4, RebarKind.Tie, 0.09)] // 1 ramo: 0,196/2,0 = 9,8 cm
    public void Ribs_checked_as_beams_get_stirrups(double area, RebarKind kind, double spacing)
    {
        var m = Model();
        var plate = m.Plates.Single();
        m.SetPlate(plate with { System = plate.System! with { RibSpacing = 1.0 }, Openings = [[new(2.2, 1.8, 3), new(3.8, 1.8, 3), new(3.8, 3.0, 3), new(2.2, 3.0, 3)]] });
        var r = ConcreteMemberDesigner.RibbedRebars(m, 1, area, 0.5e-4, stirrups: (2.0e-4, 0.3))!;
        var hoops = r.Bars.Where(b => b.Mark is "N11" or "N12").ToList();
        Assert.All(hoops, b => Assert.Equal((kind, 0.005, spacing), (b.Kind, b.Diameter, b.Spacing)));
        // Nervuras de x em y = 0,9 a 3,9: a de 1,9 e a de 2,9 têm dois trechos, antes e depois da abertura.
        var along = hoops.Where(b => b.Mark == "N11").ToList();
        Assert.Equal(6, along.Count);
        foreach (var b in hoops)
            foreach (var k in new[] { 0, b.Count - 1 })
                foreach (var p in b.Points.Select(p => p + b.Direction * (k * b.Spacing)))
                {
                    Assert.False(p.X is > 2.2 and < 3.8 && p.Y is > 1.8 and < 3.0 || p.X < 1.2 && p.Y < 1.2, $"{b.Mark} em {p}");
                    Assert.InRange(Math.Abs(p.Z - 3), 0, 0.13 - r.Cover - 0.0025 + 1e-9);
                }

        // A barra de baixo apoia dentro do estribo.
        var n1 = r.Bars.Where(b => b.Mark.Split('-')[0] == "N1").ToList();
        Assert.Equal(3 - 0.13 + r.Cover + 0.005 + n1[0].Diameter / 2, n1[0].Points.Min(p => p.Z), 9);
        Assert.Equal(along.Min(b => b.Points.Min(p => p.Z)), n1[0].Points.Min(p => p.Z) - n1[0].Diameter / 2 - 0.0025, 9);
        // Sem a verificação de viga (entre-eixo de 0,60 m) não há estribo nem recuo das barras.
        Assert.Equal(0, ConcreteMemberDesigner.RibStirrup(plate));
        // Pouca largura e muita cortante: nenhuma bitola até bw/10 chega a 7 cm de passo.
        Assert.False(ConcreteMemberDesigner.RibStirrups(plate, r.Cover, (20e-4, 0.3), 1).Fits);
    }

    [Theory]
    [InlineData(1.2e-4, 0.4e-4)]
    [InlineData(0.4e-4, 1.2e-4)]
    public void Each_rib_direction_gets_its_own_steel_with_the_larger_one_below(double along, double across)
    {
        var r = ConcreteMemberDesigner.RibbedRebars(Model(), 1, along, 1.0e-4, cross: (across, 0.5e-4))!;
        double Area(string mark) => r.Bars.Where(b => b.Mark == mark).Sum(b => Math.PI * b.Diameter * b.Diameter / 4);
        double Z(string mark) => r.Bars.First(b => b.Mark == mark).Points[0].Z;
        Assert.InRange(Area("N1"), along, 1.35 * along);
        Assert.InRange(Area("N2"), across, 1.35 * across);
        var (d1, d2) = (r.Bars.First(b => b.Mark == "N1").Diameter, r.Bars.First(b => b.Mark == "N2").Diameter);
        Assert.Equal((d1 + d2) / 2, along > across ? Z("N2") - Z("N1") : Z("N1") - Z("N2"), 9);
    }

    [Fact]
    public void Solid_region_top_bars_hook_at_the_slab_edge_and_bottom_bars_take_its_positive()
    {
        // Região de 0 a 1,2 m no canto da laje: as barras de cima viram para baixo (gancho de 90°, perna h − 2c − φ) só na
        // ponta da borda da laje (x = 0, y = 0); a outra ponta, dentro da laje, segue reta. Embaixo, N9/N10 com 4 cm²/m.
        var r = ConcreteMemberDesigner.RibbedRebars(Model(), 1, 1.2e-4, 1.0e-4, 10e-4, solidBottomPerMeter: 4e-4)!;
        var (n7, n8) = (r.Bars.Single(b => b.Mark == "N7"), r.Bars.Single(b => b.Mark == "N8"));
        foreach (var bar in new[] { n7, n8 })
        {
            Assert.Equal(3, bar.Points.Count);
            Assert.Equal(0.26 - 2 * r.Cover - bar.Diameter, bar.Points[1].Z - bar.Points[0].Z, 9);
            // 7.4.7.2: a face da perna, e não o eixo, a um cobrimento da borda.
            Assert.Equal(r.Cover + bar.Diameter / 2, bar.Points[0].X + bar.Points[0].Y - (bar == n7 ? bar.Points[0].Y : bar.Points[0].X), 9);
        }

        var n9 = r.Bars.Single(b => b.Mark == "N9");
        Assert.True(Math.PI * n9.Diameter * n9.Diameter / 4 / n9.Spacing >= 4e-4);
        Assert.True(n9.Points.All(p => p.Z < 3)); // embaixo
        Assert.Contains(r.Bars, b => b.Mark == "N10");
        Assert.DoesNotContain(ConcreteMemberDesigner.RibbedRebars(Model(), 1, 1.2e-4, 1.0e-4, 10e-4)!.Bars, b => b.Mark == "N9");
    }

    /// <summary>
    /// Ponta da barra da nervura na viga de borda (18.3.2.4, 9.4.2.5), vão de 6 m: φ10 em C30 pede ℓb·16,2·d/ℓ, uns 21 cm a partir da face
    /// de dentro. Numa viga de 20 cm não cabe reta (20 − c): vai à face de fora com gancho para cima. Numa de 40 cm cabe, e ficam os 4 cm
    /// além do eixo. Antes eram 4 cm sempre, também na viga estreita.
    /// </summary>
    [Theory]
    [InlineData(0.20, true)]
    [InlineData(0.40, false)]
    public void Rib_bars_anchor_in_the_edge_beam(double width, bool hooked)
    {
        var m = Model();
        var section = new Reacao.Catalogs.Sections.RectangleSection(width, 0.50).ToCoreSection();
        m.AddMember(new Member(1, m.AddNode(1, 0, 0, 3), m.AddNode(2, 0, 4.8, 3), section, Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial()) { Design = new MemberDesign { Role = MemberRole.Beam } });
        var r = ConcreteMemberDesigner.RibbedRebars(m, 1, 1.4e-4, 1.0e-4)!;
        foreach (var bar in r.Bars.Where(b => b.Mark == "N1"))
        {
            Assert.Equal(hooked ? -(width / 2 - r.Cover - 0.005) : -0.04, bar.Points.Min(p => p.X), 9);
            Assert.Equal(6.04, bar.Points.Max(p => p.X), 9); // a outra borda não tem viga
            Assert.Equal(hooked ? 3 : 2, bar.Points.Count);
            Assert.True(bar.Points.Max(p => p.Z) <= 3 + 0.13 - r.Cover + 1e-9);
            if (hooked)
                Assert.Equal(BeamDetailing.MandrelDiameter(0.010) / 2 + 8.5 * 0.010, bar.Points[0].Z - bar.Points[1].Z, 9);
        }
    }

    [Fact]
    public void Hooked_solid_top_grows_until_it_anchors_in_the_room_left()
    {
        // 9.4.2.5: com gancho, ℓb,nec = 0,7·ℓb·As,calc/As,ef. Com folga, fica a calculada; com 25 cm até a face do pilar,
        // As,ef = As,calc·0,7·ℓb/0,25 para o φ que sai (φ12,5: ℓb ≈ 42 cm em C30, 11,7 cm²/m). Com 15,5 cm o φ12,5
        // não cabe a 8 cm e o φ16 não tem o mínimo de 0,3·ℓb (16,1 cm) e 10φ: não atende.
        var concrete = new ConcreteDesignParameters(30);
        Assert.Equal((5e-4, true), ConcreteMemberDesigner.HookedSolidTop(5e-4, 0.26, 2.0, concrete));
        var (area, fits) = ConcreteMemberDesigner.HookedSolidTop(10e-4, 0.26, 0.25, concrete);
        var phi = SlabDetailing.Choose(area, 0.26, main: true, [.. SlabDetailing.Standard, 0.020], new SpacingRule(Min: 0.08))!.Diameter;
        Assert.True(fits);
        Assert.Equal(10e-4 * 0.7 * Anchorage.Basic(phi, concrete) / 0.25, area, 9);
        Assert.True(0.7 * Anchorage.Basic(phi, concrete) * 10e-4 / area <= 0.25 + 1e-9);
        Assert.False(ConcreteMemberDesigner.HookedSolidTop(10e-4, 0.26, 0.155, concrete).Fits);
        // Pilar de borda de 20 cm com viga: a flexão em outro ponto pede 14 cm²/m, mais que φ12,5 c/10 (12,3), e o φ16 não ancora
        // em 17 cm; a barra fina a menos de 10 cm resolve.
        Assert.Equal((14e-4, true), ConcreteMemberDesigner.HookedSolidTop(4.8e-4, 0.26, 0.17, concrete, 14e-4));
    }

    [Fact]
    public void Solid_top_that_no_bar_covers_does_not_fit()
    {
        // φ20 c/8 dá 39,3 cm²/m. Com 60 pedidos e 22 cm de folga, ancorava na conta e saía "atende" com o φ20 c/8 desenhado.
        var concrete = new ConcreteDesignParameters(40);
        Assert.False(ConcreteMemberDesigner.HookedSolidTop(60e-4, 0.35, 0.22, concrete).Fits);
        Assert.False(ConcreteMemberDesigner.HookedSolidTop(5e-4, 0.35, 2.0, concrete, 60e-4).Fits);
        Assert.False(ConcreteMemberDesigner.SolidBarsFit(60e-4, 0.35));
        Assert.True(ConcreteMemberDesigner.SolidBarsFit(39e-4, 0.35));
        Assert.Equal(39.27e-4, ConcreteMemberDesigner.SolidLayer(60e-4, 0.35).AreaPerMeter, 6);
    }

    [Fact]
    public void Solid_slab_is_not_a_ribbed_slab() =>
        Assert.Null(ConcreteMemberDesigner.RibbedRebars(SolidModel(), 1, 1e-4, 1e-4));


    private static StructuralModel SolidModel()
    {
        var m = new StructuralModel();
        m.SetPlate(new Plate(1, [new(0, 0, 0), new(4, 0, 0), new(4, 4, 0), new(0, 4, 0)], 0.10,
            Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial(), 0.5));
        return m;
    }
}
