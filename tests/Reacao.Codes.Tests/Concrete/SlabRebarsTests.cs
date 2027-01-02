using Reacao.Catalogs;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Barras da laje para o Revit (formato 34): malhas no retângulo do contorno, positivas 4 cm além do contorno (20.1 da
/// ABNT NBR 6118:2023) e cobrimento de laje do critério padrão. Contas à mão.
/// </summary>
public class SlabRebarsTests
{
    private static StructuralModel Model()
    {
        var m = new StructuralModel();
        m.SetPlate(new Plate(1, [new(0, 0, 3), new(4, 0, 3), new(4, 5, 3), new(0, 5, 3)], 0.10,
            Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial(), 0.5));
        return m;
    }

    [Fact]
    public void Saved_layers_become_bar_sets_in_the_slab()
    {
        var model = Model();
        model.SlabReinforcements = [new SlabReinforcement(1) { BottomX = new SlabBars(0.0063, 0.12), BottomY = new SlabBars(0.005, 0.20) }];
        var r = ConcreteMemberDesigner.SlabRebars(model, 1)!;
        var c = r.Cover;
        Assert.Equal(2, r.Bars.Count);
        var x = r.Bars[0];
        // N1: 4 m + 2·4 cm ao longo de x, repetida em y a cada 12 cm na largura 5 − 2c; por baixo, a c + φ/2 da face.
        Assert.Equal(4.08, (x.Points[1] - x.Points[0]).Length, 9);
        Assert.Equal((int)Math.Floor((5 - 2 * c) / 0.12 + 1e-9) + 1, x.Count);
        Assert.Equal(1.0, x.Direction.Y, 9);
        Assert.Equal(3 - 0.05 + c + 0.00315, x.Points[0].Z, 9);
        // N2 por cima da N1.
        var y = r.Bars[1];
        Assert.Equal(5.08, (y.Points[1] - y.Points[0]).Length, 9);
        Assert.Equal(3 - 0.05 + c + 0.0063 + 0.0025, y.Points[0].Z, 9);
    }

    [Fact]
    public void Automatic_layers_follow_the_required_area()
    {
        // 2,5 cm²/m em x com h = 10 cm: φ6,3 c/12 (o mesmo de SlabDetailingTests); sem área, sem camada.
        var (bx, by, tx, ty) = ConcreteMemberDesigner.SlabLayers(Model(), 1, (2.5e-4, double.NaN, double.NaN, double.NaN));
        Assert.Equal(new SlabLayer(0.0063, 0.12), bx);
        Assert.Null(by);
        Assert.Null(tx);
        Assert.Null(ty);
    }

    [Theory]
    [InlineData(20e-4, 0.016, 0.10)]
    [InlineData(20.3e-4, 0.020, 0.15)] // φ16 c/10 dá 20,1
    [InlineData(36e-4, 0.020, 0.08)]
    [InlineData(40e-4, 0, 0)] // nem φ20 c/8 (39,3)
    public void When_16_mm_is_not_enough_a_thick_slab_goes_to_20_mm(double area, double diameter, double spacing)
    {
        var model = Model();
        model.SetPlate(model.Plates.Single() with { Thickness = 0.28 });
        var layer = ConcreteMemberDesigner.SlabLayers(model, 1, (area, double.NaN, double.NaN, double.NaN)).BottomX;
        Assert.Equal((diameter, spacing), (Math.Round(layer?.Diameter ?? 0, 4), Math.Round(layer?.Spacing ?? 0, 4)));
    }

    private static Plate Slab(int id, double x0, double x1, IReadOnlyList<IReadOnlyList<Vector3>>? openings = null) =>
        new(id, [new(x0, 0, 3), new(x1, 0, 3), new(x1, 5, 3), new(x0, 5, 3)], 0.10, Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial(), 0.5)
            { Openings = openings };

    [Fact]
    public void Negatives_over_the_shared_support_and_at_free_edges()
    {
        // Duas lajes 4 × 5 lado a lado (apoio comum em x = 4), superior em x φ8 c/20. Na borda comum o negativo avança
        // 0,25·máx(lx1, lx2) = 0,25·4 = 1 m para cada lado, gerado só pela laje 1; na borda sem continuidade, 0,20·lx =
        // 0,80 m para dentro a partir de 4 cm além do eixo do apoio. As duas barras dobram a 90° para baixo nas duas pontas, com
        // perna de h − 2c − φ (Carvalho e Figueiredo Filho, Cálculo e detalhamento de estruturas usuais de concreto armado, fig. 7.19, p. 333).
        var model = new StructuralModel();
        model.SetPlate(Slab(1, 0, 4));
        model.SetPlate(Slab(2, 4, 8));
        model.SlabReinforcements = [.. new[] { 1, 2 }.Select(i => new SlabReinforcement(i) { TopX = new SlabBars(0.008, 0.20) })];
        var one = ConcreteMemberDesigner.SlabRebars(model, 1)!;
        var two = ConcreteMemberDesigner.SlabRebars(model, 2)!;
        var c = one.Cover;

        var shared = one.Bars.Single(b => b.Mark == "N3");
        Assert.Equal(new[] { 3.0, 3.0, 5.0, 5.0 }, shared.Points.Select(p => Math.Round(p.X, 9)));
        Assert.Equal(0.10 - 2 * c - 0.008, shared.Points[2].Z - shared.Points[3].Z, 9);
        Assert.Equal((int)Math.Floor((5 - 2 * c) / 0.20 + 1e-9) + 1, shared.Count);
        Assert.Equal(3 + 0.05 - c - 0.004, shared.Points[1].Z, 9);
        Assert.DoesNotContain(two.Bars, b => b.Mark == "N3");

        var edge = one.Bars.Single(b => b.Mark == "N4");
        // No apoio a perna de h − 2c − φ = 4,2 cm não tem os 8φ retos do gancho de ângulo reto: sai o semicircular (9.4.2.3), com 6φ entre
        // eixos e volta de 5φ (metade da dobra e 2φ retos). A ponta de dentro fica com a perna.
        Assert.Equal(5, edge.Points.Count);
        Assert.Equal(-0.04, edge.Points[2].X, 9);
        Assert.Equal(-0.04 + 5 * 0.008, edge.Points[0].X, 9);
        Assert.Equal(6 * 0.008, (edge.Points[1] - edge.Points[2]).Length, 9);
        Assert.Equal(0.80, edge.Points[3].X, 9);
        Assert.All(new[] { (2, 1), (3, 4) }, k => Assert.Equal(0.10 - 2 * c - 0.008, edge.Points[k.Item1].Z - edge.Points[k.Item2].Z, 9));
        Assert.Equal(8.04, two.Bars.Single(b => b.Mark == "N4").Points.Max(p => p.X), 9);
    }

    [Fact]
    public void Negative_length_follows_the_moment_diagram_when_given()
    {
        // Mesmas lajes, com Mx = −10 + 10·|x − 4|/1,2 kN·m/m nos centros (y = 2,5): o momento zera a 1,2 m do apoio. O
        // negativo vai 1,2 + a_ℓ (1,5d, 19.4.1 e 18.3.2.3.1) + ℓb,nec mínimo (9.4.2.5) para cada lado, mais que 0,25·lx = 1 m.
        // Na borda livre (x = 0) o momento lá é positivo: fica a regra de 0,20·lx.
        var model = new StructuralModel();
        model.SetPlate(Slab(1, 0, 4));
        model.SetPlate(Slab(2, 4, 8));
        model.SlabReinforcements = [.. new[] { 1, 2 }.Select(i => new SlabReinforcement(i) { TopX = new SlabBars(0.008, 0.20) })];
        var moments = Enumerable.Range(0, 16).Select(k => 0.25 + 0.5 * k)
            .Select(x => new SlabMoment(new Vector3(x, 2.5, 3), -10 + 10 * Math.Abs(x - 4) / 1.2, 0)).ToList();
        var r = ConcreteMemberDesigner.SlabRebars(model, 1, moments: moments)!;
        var d = 0.10 - r.Cover - 0.004;
        var reach = 1.2 + 1.5 * d + Anchorage.Necessary(0.008, new ConcreteDesignParameters(30), 0, 1);
        var shared = r.Bars.Single(b => b.Mark == "N3");
        Assert.Equal(4 - reach, shared.Points[0].X, 9);
        Assert.Equal(4 + reach, shared.Points[2].X, 9);
        Assert.Equal(0.80, r.Bars.Single(b => b.Mark == "N4").Points[3].X, 9);
    }

    /// <summary>
    /// Só a faixa de y = 0 a 1 tem momento negativo longo (zera a 1,8 m do apoio; no resto, a 0,4 m): as barras dela vão a 1,8 + a_ℓ +
    /// ℓb,mín, e as outras ficam na regra de 0,25·lx. Antes a faixa pior esticava a borda inteira.
    /// </summary>
    [Fact]
    public void Only_the_bars_of_the_long_negative_strip_are_long()
    {
        var model = new StructuralModel();
        model.SetPlate(Slab(1, 0, 4));
        model.SetPlate(Slab(2, 4, 8));
        model.SlabReinforcements = [.. new[] { 1, 2 }.Select(i => new SlabReinforcement(i) { TopX = new SlabBars(0.008, 0.20) })];
        var moments = (from k in Enumerable.Range(0, 16) from j in Enumerable.Range(0, 10) let x = 0.25 + 0.5 * k let y = 0.25 + 0.5 * j
            select new SlabMoment(new Vector3(x, y, 3), -10 + 10 * Math.Abs(x - 4) / (y < 1 ? 1.8 : 0.4), 0)).ToList();
        var bars = ConcreteMemberDesigner.SlabRebars(model, 1, moments: moments)!.Bars.Where(b => b.Mark.StartsWith("N3", StringComparison.Ordinal)).OrderBy(b => b.Points[0].Y).ToList();
        Assert.Equal(2, bars.Count);
        Assert.InRange(bars[0].Points.Max(p => p.X) - 4, 1.8 + 0.10, 1.8 + 0.5);
        Assert.Equal(1.0, bars[1].Points.Max(p => p.X) - 4, 9);
        // Até a faixa vizinha (centro em y = 1,25) vale a longa; nenhuma barra some na divisão.
        Assert.InRange(bars[0].Points[0].Y + (bars[0].Count - 1) * 0.20, 1.05, 1.25);
        Assert.Equal(bars[0].Points[0].Y + bars[0].Count * 0.20, bars[1].Points[0].Y, 9);
        Assert.InRange(bars[1].Points[0].Y + (bars[1].Count - 1) * 0.20, 4.7, 5.0);
    }

    [Fact]
    public void Negative_stops_at_the_outer_edges_of_the_two_slabs()
    {
        // Sacada de 1 m (x 0 a 1) ao lado de laje de 4 m (x 1 a 5), como as do prédio de Paiva com vazio além da laje
        // grande: com momento negativo na laje toda, o diagrama manda o negativo além das bordas; ele para a um cobrimento
        // da borda de fora de cada laje. A borda livre da sacada (x = 0) também não passa do contorno para dentro.
        var model = new StructuralModel();
        model.SetPlate(Slab(1, 0, 1));
        model.SetPlate(Slab(2, 1, 5));
        model.SlabReinforcements = [.. new[] { 1, 2 }.Select(i => new SlabReinforcement(i) { TopX = new SlabBars(0.008, 0.20) })];
        var moments = Enumerable.Range(0, 20).Select(k => new SlabMoment(new Vector3(0.125 + 0.25 * k, 2.5, 3), -10, 0)).ToList();
        var r = ConcreteMemberDesigner.SlabRebars(model, 1, moments: moments)!;
        var shared = r.Bars.Single(b => b.Mark == "N3");
        Assert.Equal(5 - r.Cover - 0.004, shared.Points[^1].X, 9); // a face da perna a um cobrimento (7.4.7.2)
        // O N4 da borda x = 0 (sem viga em nenhuma borda, ela conta como apoio) cobria a sacada inteira, na mesma linha do N3:
        // viram uma barra só, com o gancho do N4 em x = −0,04 e a perna do N3 na outra ponta.
        Assert.DoesNotContain(r.Bars, b => b.Mark.StartsWith("N4"));
        Assert.Equal(5, shared.Points.Count);
        Assert.Equal(-0.04, shared.Points[2].X, 9);
    }

    [Fact]
    public void Balcony_with_more_top_steel_lays_the_shared_negative_and_stops_at_its_free_edge()
    {
        // Laje 1 (x 1 a 5) com φ5 c/10 em cima (1,96 cm²/m) e sacada 2 (x 0 a 1) com φ10 c/15 (5,24 cm²/m), vigas nas bordas
        // menos na borda livre da sacada (x = 0). A borda comum sai com a maior das duas, gerada pela sacada mesmo com
        // número maior (achado do prédio de Paiva: a L3 pedia 5,13 e saía com 1,96). Na borda livre não há apoio: a malha
        // de baixo para no cobrimento (não 4 cm para fora) e não há negativo de borda por cima do comum. Com momentos só
        // nas sacadas (a vizinha nervurada não tem) e outra sacada além da laje 1, o negativo não pula até ela.
        var model = new StructuralModel();
        model.SetPlate(Slab(1, 1, 5));
        model.SetPlate(Slab(2, 0, 1));
        model.SetPlate(Slab(3, 5, 6));
        model.SlabReinforcements = [new SlabReinforcement(1) { TopX = new SlabBars(0.005, 0.10) },
            new SlabReinforcement(2) { TopX = new SlabBars(0.010, 0.15), BottomX = new SlabBars(0.0063, 0.15) }];
        var concrete = Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial();
        var section = new Reacao.Catalogs.Sections.RectangleSection(0.20, 0.50).ToCoreSection();
        var id = 0;
        void Beam(double x0, double y0, double x1, double y1) => model.AddMember(new Member(++id, model.AddNode(100 + 2 * id, x0, y0, 3), model.AddNode(101 + 2 * id, x1, y1, 3),
            section, concrete) { Design = new MemberDesign { Role = MemberRole.Beam } });
        Beam(0, 0, 6, 0);
        Beam(0, 5, 6, 5);
        Beam(5, 0, 5, 5);
        Beam(1, 0, 1, 5);
        var moments = new[] { 0.25, 0.75, 5.25, 5.75 }.Select(x => new SlabMoment(new Vector3(x, 2.5, 3), -10, 0)).ToList();
        Assert.DoesNotContain(ConcreteMemberDesigner.SlabRebars(model, 1)!.Bars, b => b.Mark == "N3" && b.Points.Min(p => p.X) < 1.5);
        var balcony = ConcreteMemberDesigner.SlabRebars(model, 2, moments: moments)!;
        var shared = balcony.Bars.Single(b => b.Mark == "N3");
        Assert.Equal(0.010, shared.Diameter, 9);
        Assert.Equal(0.15, shared.Spacing, 9);
        Assert.Equal(1 + 0.25 * 4, shared.Points.Max(p => p.X), 9); // regra prática, não até a outra sacada
        // Alcance do critério no lugar do 0,25: 0,35 do vão de 4 m.
        model.SetDesignCriterion(new DesignCriterion("Concreto", MaterialKind.CastInPlaceConcrete, new MemberDesign())
            { Options = new Dictionary<string, string> { [ConcreteCriteriaKeys.SlabNegativeReach] = "0.35" } });
        Assert.Equal(1 + 0.35 * 4, ConcreteMemberDesigner.SlabRebars(model, 2, moments: moments)!.Bars.Single(b => b.Mark == "N3").Points.Max(p => p.X), 9);
        Assert.DoesNotContain(balcony.Bars, b => b.Mark.StartsWith("N4") && b.Points.Min(p => p.X) < balcony.Cover + 1e-9);
        var bottom = balcony.Bars.Single(b => b.Mark == "N1");
        Assert.Equal(balcony.Cover, bottom.Points.Min(p => p.X), 9);
        Assert.Equal(1 + 0.04, bottom.Points.Max(p => p.X), 9);
    }

    [Theory]
    [InlineData(0.12)]
    [InlineData(0.20)]
    public void Bar_tips_keep_the_cover_from_the_outer_face_of_a_narrow_edge_beam(double width)
    {
        // Laje de 4 × 5 m sozinha, com vigas de largura b nas quatro bordas (como a borda da escada do prédio de Paiva, vigas de
        // 12 cm): a positiva passaria 4 cm do eixo (20.1), mas sem laje do outro lado a ponta fica a um cobrimento da face de fora
        // da viga (7.4.7.2): 4 cm com b = 20 cm, b/2 − c = 6 − 2,5 = 3,5 cm com b = 12 cm. Aí sobram 9,5 cm desde a face de dentro,
        // menos que os 10 cm de ℓb,mín (9.4.2.5): a barra dobra, com a face da dobra a um cobrimento. A primeira barra tem a face, e não o
        // eixo, a um cobrimento da borda.
        var model = Model();
        model.SlabReinforcements = [new SlabReinforcement(1) { BottomX = new SlabBars(0.0063, 0.12), TopX = new SlabBars(0.008, 0.15) }];
        var concrete = Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial();
        var section = new Reacao.Catalogs.Sections.RectangleSection(width, 0.40).ToCoreSection();
        var id = 0;
        void Beam(double x0, double y0, double x1, double y1) => model.AddMember(new Member(++id, model.AddNode(100 + 2 * id, x0, y0, 3), model.AddNode(101 + 2 * id, x1, y1, 3),
            section, concrete) { Design = new MemberDesign { Role = MemberRole.Beam } });
        Beam(0, 0, 4, 0);
        Beam(0, 5, 4, 5);
        Beam(0, 0, 0, 5);
        Beam(4, 0, 4, 5);
        var r = ConcreteMemberDesigner.SlabRebars(model, 1)!;
        var beyond = width > 0.15 ? 0.04 : width / 2 - r.Cover - 0.00315;
        var n1 = r.Bars.Single(b => b.Mark == "N1");
        Assert.Equal(-beyond, n1.Points.Min(p => p.X), 9);
        Assert.Equal(4 + beyond, n1.Points.Max(p => p.X), 9);
        Assert.Equal(width > 0.15 ? 2 : 6, n1.Points.Count);
        Assert.Equal(r.Cover + 0.00315, n1.Points[0].Y, 9);
        Assert.All(r.Bars.Where(b => b.Direction.Y == 1), b => Assert.True(b.Points.Min(p => p.X) >= -width / 2 + r.Cover - 1e-9, b.Mark));
    }

    [Fact]
    public void Slab_bar_ends_follow_the_criteria_without_leaving_a_bar_unanchored()
    {
        // Laje de h × 4 × 5 m, C30, sozinha, com vigas de largura b nas bordas. Positiva φ12,5: fctd = 0,21·30^(2/3)/1,4 = 1,448 MPa,
        // fbd = 2,25·1,448 = 3,259 MPa, ℓb = φ/4·434,78/3,259 = 41,7 cm; com d = 20 − 2,5 − 0,625 = 16,9 cm, na faixa biengastada
        // As,calc/As,ef = 16,2·d/ℓ = 0,683 e ℓb,nec = 28,5 cm (NBR 6118:2023, 9.3.2.1, 9.4.2.4 e 9.4.2.5).
        (MemberRebars Rebars, RebarPlacement N1, RebarPlacement N4) Lay(double h, double b, double phi, params (string Key, string Value)[] options)
        {
            var model = new StructuralModel();
            var concrete = Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial();
            model.SetPlate(new Plate(1, [new(0, 0, 3), new(4, 0, 3), new(4, 5, 3), new(0, 5, 3)], h, concrete, 0.5));
            model.SlabReinforcements = [new SlabReinforcement(1) { BottomX = new SlabBars(phi, 0.12), TopX = new SlabBars(0.008, 0.15) }];
            var section = new Reacao.Catalogs.Sections.RectangleSection(b, 0.40).ToCoreSection();
            foreach (var (i, x0, y0, x1, y1) in new[] { (1, 0, 0, 4, 0), (2, 0, 5, 4, 5), (3, 0, 0, 0, 5), (4, 4, 0, 4, 5) })
                model.AddMember(new Member(i, model.AddNode(100 + 2 * i, x0, y0, 3), model.AddNode(101 + 2 * i, x1, y1, 3), section, concrete) { Design = new MemberDesign { Role = MemberRole.Beam } });
            model.SetDesignCriterion(new DesignCriterion("Concreto", MaterialKind.CastInPlaceConcrete, new MemberDesign()) { Options = options.ToDictionary(o => o.Key, o => o.Value) });
            var r = ConcreteMemberDesigner.SlabRebars(model, 1)!;
            return (r, r.Bars.Single(x => x.Mark == "N1"), r.Bars.First(x => x.Mark.StartsWith("N4")));
        }

        // Viga de 40: reta, 28,5 − 20 = 8,5 cm além do eixo. Viga de 20: nem até a face de fora (17,5 cm) ancora, e dobra a 90°
        // com 8φ retos (9.4.2.3), que cabem em 20 cm.
        var (_, straight, _) = Lay(0.20, 0.40, 0.0125);
        Assert.Equal(2, straight.Points.Count);
        Assert.Equal(-0.0852, straight.Points[0].X, 3);
        var (hooks, bent, _) = Lay(0.20, 0.20, 0.0125);
        Assert.Equal(4, bent.Points.Count);
        Assert.Equal(-(0.10 - hooks.Cover - 0.00625), bent.Points[1].X, 9);
        Assert.Equal(BeamDetailing.MandrelDiameter(0.0125) / 2 + 8.5 * 0.0125, bent.Points[0].Z - bent.Points[1].Z, 9);

        // Laje fina com φ8 na viga de 20: reta por padrão; com o critério, gancho semicircular com o cobrimento de cima guardado.
        Assert.Equal(2, Lay(0.10, 0.20, 0.008).N1.Points.Count);
        var (thin, always, legs) = Lay(0.10, 0.20, 0.008, (ConcreteCriteriaKeys.SlabBottomHooks, "true"));
        Assert.Equal(6, always.Points.Count);
        Assert.True(always.Points.Max(p => p.Z) <= 3.05 - thin.Cover - 0.004 + 1e-9);
        Assert.Equal(BeamDetailing.MandrelDiameter(0.008) + 0.008, (always.Points[1] - always.Points[2]).Length, 9);

        // φ 5 é CA-60: pino de 6φ (Tabela 9.1), 7φ = 35 mm entre os eixos das duas pernas.
        var (_, wire, _) = Lay(0.10, 0.20, 0.005, (ConcreteCriteriaKeys.SlabBottomHooks, "true"));
        Assert.Equal(0.030, wire.BendDiameter, 9);
        Assert.Equal(0.035, (wire.Points[1] - wire.Points[2]).Length, 9);

        // Negativo de borda: perna nas duas pontas; sem a de dentro, sobra a do apoio.
        Assert.Equal(5, legs.Points.Count);
        var (_, _, one) = Lay(0.10, 0.20, 0.008, (ConcreteCriteriaKeys.SlabTopLegs, "false"));
        Assert.Equal(4, one.Points.Count);
        var hooked = one.Points.MinBy(p => p.Z);
        Assert.True(Math.Min(Math.Abs(hooked.X), Math.Abs(hooked.X - 4)) < 0.1);
    }

    [Fact]
    public void Edge_partly_shared_with_a_neighbour_gets_the_edge_negative_in_the_rest()
    {
        // Laje 1 de 4 × 5 m; a laje 2 (x 4 a 6) encosta só em y 0 a 2 da borda x = 4, e o resto (y 2 a 5) dá para um vazio com
        // viga, como a nervurada do prédio de Paiva junto à escada. Na parte comum sai o N3; no resto, o N4 de borda sem
        // continuidade, com gancho. Antes o resto ficava sem negativo.
        var model = new StructuralModel();
        model.SetPlate(Slab(1, 0, 4));
        model.SetPlate(new Plate(2, [new(4, 0, 3), new(6, 0, 3), new(6, 2, 3), new(4, 2, 3)], 0.10, Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial(), 0.5));
        model.SlabReinforcements = [new SlabReinforcement(1) { TopX = new SlabBars(0.008, 0.15) }, new SlabReinforcement(2) { TopX = new SlabBars(0.0063, 0.15) }];
        var concrete = Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial();
        var section = new Reacao.Catalogs.Sections.RectangleSection(0.20, 0.50).ToCoreSection();
        var id = 0;
        void Beam(double x0, double y0, double x1, double y1) => model.AddMember(new Member(++id, model.AddNode(100 + 2 * id, x0, y0, 3), model.AddNode(101 + 2 * id, x1, y1, 3),
            section, concrete) { Design = new MemberDesign { Role = MemberRole.Beam } });
        Beam(0, 0, 4, 0);
        Beam(0, 5, 4, 5);
        Beam(0, 0, 0, 5);
        Beam(4, 0, 4, 5);
        var r = ConcreteMemberDesigner.SlabRebars(model, 1)!;
        bool AtRightEdge(RebarPlacement b) => b.Points.Max(p => p.X) > 3.9 && b.Points.Min(p => p.X) > 1;
        var shared = r.Bars.Single(b => b.Mark.StartsWith("N3") && AtRightEdge(b));
        Assert.True(shared.Points[0].Y < 0.1 && shared.Points[0].Y + (shared.Count - 1) * shared.Spacing < 2);
        var rest = r.Bars.Single(b => b.Mark.StartsWith("N4") && AtRightEdge(b));
        Assert.Equal(2 + r.Cover + 0.004, rest.Points[0].Y, 9);
        Assert.InRange(rest.Points[0].Y + (rest.Count - 1) * rest.Spacing, 4.7, 5 - r.Cover);
        Assert.Equal(4, rest.Points.Count); // gancho no apoio e perna na outra ponta
    }

    [Fact]
    public void Edge_held_by_several_short_beams_is_not_a_free_edge()
    {
        // Borda x = 4 (5 m) com três vigas seguidas de 1,6, 1,6 e 1,8 m, nenhuma com a metade da borda sozinha (como a borda da
        // escada do prédio de Paiva): a borda é apoiada e leva o N4 com gancho. Antes saía como borda livre, sem negativo.
        var model = Model();
        model.SlabReinforcements = [new SlabReinforcement(1) { TopX = new SlabBars(0.008, 0.15) }];
        var concrete = Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial();
        var section = new Reacao.Catalogs.Sections.RectangleSection(0.20, 0.50).ToCoreSection();
        var id = 0;
        void Beam(double x0, double y0, double x1, double y1) => model.AddMember(new Member(++id, model.AddNode(100 + 2 * id, x0, y0, 3), model.AddNode(101 + 2 * id, x1, y1, 3),
            section, concrete) { Design = new MemberDesign { Role = MemberRole.Beam } });
        Beam(0, 0, 4, 0);
        Beam(0, 5, 4, 5);
        Beam(0, 0, 0, 5);
        Beam(4, 0, 4, 1.6);
        Beam(4, 1.6, 4, 3.2);
        Beam(4, 3.2, 4, 5);
        var r = ConcreteMemberDesigner.SlabRebars(model, 1)!;
        var edge = r.Bars.Single(b => b.Mark.StartsWith("N4") && b.Points.Max(p => p.X) > 3.9);
        Assert.Equal(5, edge.Points.Count);
        Assert.Equal(4.04, edge.Points.Max(p => p.X), 9);
    }

    [Fact]
    public void Equal_negatives_that_overlap_become_one_bar_end_to_end()
    {
        // Laje estreita: o N4 da borda y = 0 (gancho em y = −0,04) vai até 2,4 e o da borda y = 2,8 (gancho em 2,84) desce até
        // 0,4, ambos φ8 c/11 com 20 barras na mesma linha e altura: viram uma barra de −0,04 a 2,84 com os dois ganchos. Um N3
        // de outro passo, ou deslocado de lado, fica como está.
        static RebarPlacement Bar(string mark, double spacing, double x, params (double Y, double Z)[] p) =>
            new(mark, RebarKind.Longitudinal, 0.008, [.. p.Select(q => new Vector3(x, q.Y, q.Z))], 0, 0, 0.032, 20, spacing, new Vector3(1, 0, 0));
        var bars = new List<RebarPlacement>
        {
            Bar("N4", 0.11, 0.03, (-0.04, 2.0), (-0.04, 2.1), (2.4, 2.1)),
            Bar("N4", 0.11, 0.03, (2.84, 2.0), (2.84, 2.1), (0.4, 2.1)),
            Bar("N3", 0.15, 0.03, (1.0, 2.1), (3.0, 2.1)),
            Bar("N3", 0.11, 0.08, (1.0, 2.1), (3.0, 2.1)),
        };
        var joined = ConcreteMemberDesigner.Joined(bars);
        Assert.Equal(3, joined.Count);
        var one = joined[0];
        Assert.Equal(4, one.Points.Count);
        Assert.Equal(new[] { -0.04, -0.04, 2.84, 2.84 }, one.Points.Select(p => Math.Round(p.Y, 9)));
        Assert.Equal(new[] { 2.0, 2.1, 2.1, 2.0 }, one.Points.Select(p => Math.Round(p.Z, 9)));
    }

    [Fact]
    public void Balcony_without_side_beams_gets_top_distribution_bars()
    {
        // Sacada 2 (x 0 a 1) presa só pela borda x = 1, sem viga nas bordas y = 0 e y = 5 (como a do prédio de Paiva): em cima,
        // ao longo de y, a distribuição de 20.1, a maior entre 20 % da principal (φ10 c/15 = 5,24 cm²/m → 1,05) e 0,9 cm²/m,
        // pela sacada inteira, a um cobrimento das bordas livres, com gancho nelas. Antes não saía nenhuma barra de cima nessa direção.
        var model = new StructuralModel();
        model.SetPlate(Slab(1, 1, 5));
        model.SetPlate(Slab(2, 0, 1));
        model.SlabReinforcements = [new SlabReinforcement(1) { TopX = new SlabBars(0.005, 0.10) }, new SlabReinforcement(2) { TopX = new SlabBars(0.010, 0.15) }];
        var concrete = Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial();
        var section = new Reacao.Catalogs.Sections.RectangleSection(0.20, 0.50).ToCoreSection();
        var id = 0;
        void Beam(double x0, double y0, double x1, double y1) => model.AddMember(new Member(++id, model.AddNode(100 + 2 * id, x0, y0, 3), model.AddNode(101 + 2 * id, x1, y1, 3),
            section, concrete) { Design = new MemberDesign { Role = MemberRole.Beam } });
        Beam(1, 0, 5, 0);
        Beam(1, 5, 5, 5);
        Beam(5, 0, 5, 5);
        Beam(1, 0, 1, 5);
        var balcony = ConcreteMemberDesigner.SlabRebars(model, 2)!;
        var top = balcony.Bars.Single(b => b.Mark == "N5");
        Assert.True(Math.PI * top.Diameter * top.Diameter / 4 / top.Spacing >= 0.2 * 5.236e-4 - 1e-9);
        Assert.InRange(top.Spacing, 0.10, 0.33);
        Assert.Equal(balcony.Cover, top.Points.Min(p => p.Y), 9);
        Assert.Equal(5 - balcony.Cover, top.Points.Max(p => p.Y), 9);
        Assert.Equal(6, top.Points.Count); // gancho semicircular para baixo nas duas bordas livres: a laje de 10 cm não tem os 8φ retos (9.4.2.3)
        Assert.True(top.Points[2].Z > 3 && top.Points[3].Z > 3 && top.Points[0].Z < top.Points[2].Z); // em cima
        Assert.DoesNotContain(ConcreteMemberDesigner.SlabRebars(model, 1)!.Bars, b => b.Mark == "N5"); // a laje apoiada não leva
    }

    [Fact]
    public void Ribbed_slab_leaves_the_shared_negative_to_the_balcony_with_more_steel()
    {
        // A laje 1 do teste acima, agora nervurada (φ5 c/10 equivalente em cima), ao lado da sacada maciça 2 que pede
        // 5,24 cm²/m pelo cálculo (sem armadura gravada): a nervurada não repete o negativo na borda comum (prédio de
        // Paiva, frente de testes: L2 punha φ5 c/10 por baixo do φ10 c/15 de L1 e L3, uns 49 kg sobrepostos).
        var model = new StructuralModel();
        model.SetPlate(Slab(1, 1, 5) with { System = new SlabSystem(SlabType.Ribbed) { Direction = new Vector3(0, 1, 0), RibSpacing = 0.5, RibWidth = 0.1, TotalHeight = 0.3, Topping = 0.05 } });
        model.SetPlate(Slab(2, 0, 1));
        var concrete = Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial();
        var section = new Reacao.Catalogs.Sections.RectangleSection(0.20, 0.50).ToCoreSection();
        var id = 0;
        void Beam(double x0, double y0, double x1, double y1) => model.AddMember(new Member(++id, model.AddNode(100 + 2 * id, x0, y0, 3), model.AddNode(101 + 2 * id, x1, y1, 3),
            section, concrete) { Design = new MemberDesign { Role = MemberRole.Beam } });
        Beam(0, 0, 5, 0);
        Beam(0, 5, 5, 5);
        Beam(5, 0, 5, 5);
        Beam(1, 0, 1, 5);
        var asTop = 1.96e-4 * 0.5; // por nervura
        bool SharedNegative(MemberRebars r) => r.Bars.Any(b => b.Mark.StartsWith("N3") && b.Points.Min(p => p.X) < 1.5);
        Assert.True(SharedNegative(ConcreteMemberDesigner.RibbedRebars(model, 1, 1e-4, asTop)!));
        var neighbours = new Dictionary<int, (double, double, double, double)> { [2] = (0, 0, 5.24e-4, 5.24e-4) };
        Assert.False(SharedNegative(ConcreteMemberDesigner.RibbedRebars(model, 1, 1e-4, asTop, neighbours: neighbours)!));
    }

    [Fact]
    public void Openings_cut_the_mesh_and_get_edge_bars()
    {
        // Abertura de 1 × 1 m em (1,5…2,5; 2…3), inferior em x φ10 c/10: as barras com y entre 2 e 3 param a um
        // cobrimento da abertura, e a área cortada volta metade de cada lado (13.2.5), com ℓb além dos cantos.
        var model = new StructuralModel();
        model.SetPlate(Slab(1, 0, 4, [[new(1.5, 2, 3), new(2.5, 2, 3), new(2.5, 3, 3), new(1.5, 3, 3)]]));
        model.SlabReinforcements = [new SlabReinforcement(1) { BottomX = new SlabBars(0.010, 0.10) }];
        var r = ConcreteMemberDesigner.SlabRebars(model, 1)!;
        var c = r.Cover;
        // Uma marca por φ e comprimento (pedido do Revit): a barra inteira fica "N1" e os dois trechos cortados, de
        // mesmo comprimento (abertura no meio do vão), "N1-2".
        var mesh = r.Bars.Where(b => b.Mark.StartsWith("N1") && !b.Mark.StartsWith("N1R")).ToList();
        Assert.All(mesh.GroupBy(b => b.Mark), g => Assert.Single(g.Select(b => Math.Round((b.Points[1] - b.Points[0]).Length, 2)).Distinct()));
        Assert.Equal(["N1", "N1-2"], mesh.Select(b => b.Mark).Distinct().Order());
        var cut = Enumerable.Range(0, (int)Math.Floor((5 - 2 * c) / 0.10 + 1e-9) + 1).Count(k => c + k * 0.10 is var y && y >= 2 - 1e-9 && y <= 3 + 1e-9);
        Assert.Equal(cut, mesh.Where(b => Math.Abs(b.Points[1].X - (1.5 - c)) < 1e-9).Sum(b => b.Count));
        Assert.Equal(cut, mesh.Where(b => Math.Abs(b.Points[0].X - (2.5 + c)) < 1e-9).Sum(b => b.Count));
        Assert.Equal(mesh.Sum(b => b.Count) - 2 * cut, mesh.Where(b => (b.Points[1] - b.Points[0]).Length > 4).Sum(b => b.Count));
        var edges = r.Bars.Where(b => b.Mark == "N1R").ToList();
        Assert.Equal(2, edges.Count);
        Assert.True(edges.Sum(b => b.Count) >= cut);
        var lb = Anchorage.Basic(0.010, new ConcreteDesignParameters(30));
        Assert.Equal(1.0 + 2 * lb, (edges[0].Points[1] - edges[0].Points[0]).Length, 9);
    }

    [Fact]
    public void Free_edge_and_openings_get_the_u_bars_of_figure_20_1()
    {
        // NBR 6118:2023, 20.2 e Figura 20.1. Sacada de 2 × 5 m, h = 10 cm, C30, vigas em y = 0, y = 5 e x = 2, borda x = 0 livre, com
        // φ6,3 c/15 embaixo em x: o U repete φ e passo da malha, com pernas de máx(2h = 20 cm; ℓb) medidas da face.
        // ℓb = (φ/4)·fyd/fbd = (0,0063/4)·434,78/(2,25·0,7·0,3·30^(2/3)/1,4) = 0,2102 m.
        var model = new StructuralModel();
        model.SetPlate(Slab(1, 0, 2, [[new(0.8, 2, 3), new(1.2, 2, 3), new(1.2, 3, 3), new(0.8, 3, 3)]]));
        model.SlabReinforcements = [new SlabReinforcement(1) { BottomX = new SlabBars(0.0063, 0.15) }];
        var concrete = Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial();
        var section = new Reacao.Catalogs.Sections.RectangleSection(0.20, 0.50).ToCoreSection();
        var id = 0;
        void Beam(double x0, double y0, double x1, double y1) => model.AddMember(new Member(++id, model.AddNode(100 + 2 * id, x0, y0, 3), model.AddNode(101 + 2 * id, x1, y1, 3),
            section, concrete) { Design = new MemberDesign { Role = MemberRole.Beam } });
        Beam(0, 0, 2, 0);
        Beam(0, 5, 2, 5);
        Beam(2, 0, 2, 5);
        var r = ConcreteMemberDesigner.SlabRebars(model, 1)!;
        var c = r.Cover;
        var loops = r.Bars.Where(b => b.Mark.StartsWith("N6")).ToList();
        // Um na borda livre e um em cada lado da abertura; nenhum nas bordas com viga.
        Assert.Equal(5, loops.Count);
        var edge = loops.Single(b => b.Direction.Y > 0.5 && b.Points.Min(p => p.X) < 0.5);
        Assert.Equal((0.0063, 0.15), (edge.Diameter, edge.Spacing));
        Assert.Equal(c + 0.0063 / 2, edge.Points[1].X, 9);
        Assert.Equal(0.2102, edge.Points[0].X, 3);
        Assert.Equal(0.2102, edge.Points[3].X, 3);
        Assert.Equal(3 - 0.05 + c + 0.0063 / 2, edge.Points[0].Z, 9);
        Assert.True(edge.Points[2].Z > 3);
        // A As por metro do U é a da malha que chega à borda, em toda a borda.
        Assert.InRange((edge.Count + 1) * edge.Spacing, 4.8, 5.2);
        // Barras ao longo da borda nos dois cantos do U (não há malha em y), por dentro dele.
        var along = r.Bars.Where(b => b.Mark.StartsWith("N7") && Math.Abs(b.Points[0].X - b.Points[1].X) < 1e-9 && b.Points[0].X < 0.5).ToList();
        Assert.Equal(2, along.Count);
        Assert.All(along, b => Assert.Equal(c + 1.5 * 0.0063, b.Points[0].X, 9));
        // Na abertura as pernas vão para dentro da laje e a barra de canto passa ℓb dos cantos.
        var left = loops.Single(b => b.Direction.Y > 0.5 && b.Points.Max(p => p.X) is > 0.7 and < 0.8);
        Assert.Equal(0.8 - 0.2102, left.Points[0].X, 3);
        Assert.Contains(r.Bars, b => b.Mark.StartsWith("N7") && Math.Abs(b.Points[0].X - (0.8 - c - 1.5 * 0.0063)) < 1e-9
            && Math.Abs(b.Points.Min(p => p.Y) - (2 - 0.2102)) < 1e-3);

        // Laje sem armadura escolhida e nervurada ficam sem o U (a figura é da maciça).
        model.SlabReinforcements = [];
        Assert.DoesNotContain(ConcreteMemberDesigner.SlabRebars(model, 1)?.Bars ?? [], b => b.Mark.StartsWith("N6"));
    }

    [Fact]
    public void Bars_longer_than_stock_are_lapped_with_transverse_steel()
    {
        // NBR 6118:2023, 9.5.2.2 e 9.5.2.4.1. Barra reta de 20 m, φ10 c/10, C30, comercial de 12 m: ℓb = 0,3337 m e, com 100 % emendadas,
        // ℓ0t = 2·0,3337 = 0,6673 m; dois trechos de (20 + 0,6673)/2 = 10,3337 m. Metade da força de uma barra (0,3927 cm²) em cada
        // terço de 22,2 cm: a malha φ5 c/20 dá uma barra (0,1963) por terço, faltam uma; 2 φ5 = 0,3927 e o passo de 11,1 cm ≤ 15 cm.
        var bar = new RebarPlacement("N1", RebarKind.Longitudinal, 0.010, [new(0, 0, 0), new(20, 0, 0)], 0, 0, 0.05, 11, 0.10, new Vector3(0, 1, 0));
        var parts = ConcreteMemberDesigner.Stocked(bar, 12, new ConcreteDesignParameters(30), (new SlabLayer(0.005, 0.20), new Vector3(0, 0, 1))).ToList();
        var pieces = parts.Where(b => b.Mark == "N1").ToList();
        Assert.Equal(2, pieces.Count);
        Assert.All(pieces, b => Assert.Equal(10.3337, (b.Points[1] - b.Points[0]).Length, 3));
        Assert.Equal(0.6673, pieces[0].Points[1].X - pieces[1].Points[0].X, 3);
        Assert.Equal(0.010, pieces[1].Points[0].Y, 9); // encostada na vizinha
        var transverse = parts.Where(b => b.Mark == "NT").ToList();
        Assert.Equal([1, 1], transverse.Select(b => b.Count));
        Assert.All(transverse, b => Assert.Equal(1.1, (b.Points[1] - b.Points[0]).Length, 9));
        Assert.All(transverse, b => Assert.InRange(b.Points[0].X, pieces[1].Points[0].X, pieces[0].Points[1].X));
        // Malha perpendicular que já dá a força no passo de 15 cm: nada a mais. E a barra que cabe na comercial sai inteira.
        Assert.DoesNotContain(ConcreteMemberDesigner.Stocked(bar, 12, new ConcreteDesignParameters(30), (new SlabLayer(0.008, 0.10), new Vector3(0, 0, 1))), b => b.Mark == "NT");
        Assert.Same(bar, Assert.Single(ConcreteMemberDesigner.Stocked(bar, 20, null, (null, new Vector3(0, 0, 1)))));

        // Na laje de 20 × 5 m: com a malha φ8 c/10 cruzando, nada a mais; sem ela, a transversal entra por cima da barra de baixo.
        var model = new StructuralModel();
        model.SetPlate(Slab(1, 0, 20));
        model.SlabReinforcements = [new SlabReinforcement(1) { BottomX = new SlabBars(0.010, 0.10), BottomY = new SlabBars(0.008, 0.10) }];
        var slab = ConcreteMemberDesigner.SlabRebars(model, 1)!.Bars;
        Assert.All(slab, b => Assert.True(b.Points.Zip(b.Points.Skip(1), (p, q) => (q - p).Length).Sum() <= 12 + 1e-9));
        Assert.DoesNotContain(slab, b => b.Mark.StartsWith("NT"));
        model.SlabReinforcements = [new SlabReinforcement(1) { BottomX = new SlabBars(0.010, 0.10) }];
        slab = ConcreteMemberDesigner.SlabRebars(model, 1)!.Bars;
        var lapped = slab.Where(b => b.Mark.StartsWith("NT")).ToList();
        Assert.Equal(2, lapped.Count);
        Assert.All(lapped, b => Assert.True(b.Points[0].Z > slab.First(x => x.Mark.StartsWith("N1")).Points[0].Z));
    }
}

public class SlabConcreteVolumeTests
{
    private static Plate Slab(SlabSystem? system, double thickness = 0.26) =>
        new(1, [new(0, 0, 3), new(6, 0, 3), new(6, 5, 3), new(0, 5, 3)], thickness, Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial(), 0.5) { System = system };

    [Fact]
    public void Ribbed_slab_counts_topping_and_ribs_not_the_full_height()
    {
        // Nervurada em duas direções como a L2 do prédio de Paiva: h = 26, capa 5, nervura 13 a cada 61 cm. Por m²:
        // 0,05 + 0,21·(2·13/61 − (13/61)²) = 0,1300 m³ (o cruzamento conta uma vez), metade do maciço de 26 cm.
        var r = 0.13 / 0.61;
        var two = new SlabSystem(SlabType.Ribbed) { TwoWay = true, RibSpacing = 0.61, RibWidth = 0.13, TotalHeight = 0.26, Topping = 0.05 };
        Assert.Equal(30 * (0.05 + 0.21 * (2 * r - r * r)), ConcreteMemberDesigner.SlabConcreteVolume(Slab(two), 30), 9);
        Assert.Equal(30 * (0.05 + 0.21 * r), ConcreteMemberDesigner.SlabConcreteVolume(Slab(two with { TwoWay = false }), 30), 9);
        // Região maciça de 1,2 × 1,2 na altura total soma o que falta até 26 cm.
        var withRegion = Slab(two) with { Regions = [new SlabRegion(SlabRegionKind.Solid, [new(0, 0, 3), new(1.2, 0, 3), new(1.2, 1.2, 3), new(0, 1.2, 3)]) { Thickness = 0.26 }] };
        Assert.Equal(30 * (0.05 + 0.21 * (2 * r - r * r)) + 1.44 * (0.26 - (0.05 + 0.21 * (2 * r - r * r))), ConcreteMemberDesigner.SlabConcreteVolume(withRegion, 30), 9);
        // Maciça: área × espessura.
        Assert.Equal(30 * 0.12, ConcreteMemberDesigner.SlabConcreteVolume(Slab(null, 0.12), 30), 12);
    }
}
