using Reacao.Codes.Memorial;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Columns;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Reports;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Parede do modelo pela NBR 6118:2023, contra faixas de 1 m em conta fechada: cortina em balanço com água, cortina apoiada na laje
/// de cima e parede comprimida pelo pilar-padrão com curvatura aproximada (15.8.3.3.2).
/// </summary>
public class WallDesignTests
{
    private const double Height = 3;
    // Sem Poisson, para a parede longa trabalhar como a faixa.
    private static readonly Material C30 = new("C30", 26e6, 25, 13e6, 1e-5, 2.5) { Kind = MaterialKind.CastInPlaceConcrete };

    // Parede de 6 m no plano XZ, engastada em toda a base, com ou sem laje no topo e carga vertical na borda de cima.
    internal static (StructuralModel Model, ResultSet Set) Wall(double h, double top = 0, bool slab = false, bool water = true, bool reversed = false, double width = 6, bool sides = false)
    {
        var m = new StructuralModel();
        for (var i = 0; i <= width / 0.25; i++)
            m.AddSupport(Support.Fixed(m.AddNode(i + 1, i * 0.25, 0, -Height)));
        Vector3[] o = [new(0, 0, -Height), new(width, 0, -Height), new(width, 0, 0), new(0, 0, 0)];
        for (var s = 0; sides && s < 2; s++)
        {
            for (var i = 1; i <= 8; i++)
                m.AddSupport(Support.Fixed(m.AddNode(200 + 20 * s + i, s * width, i * 0.25, -Height)));
            m.SetPlate(new Plate(3 + s, [new(s * width, 0, -Height), new(s * width, 2, -Height), new(s * width, 2, 0), new(s * width, 0, 0)], h, C30, 0.25) { Kind = PlateKind.Wall });
        }

        m.SetPlate(new Plate(1, reversed ? [o[1], o[0], o[3], o[2]] : o, h, C30, 0.25) { Kind = PlateKind.Wall });
        if (slab)
        {
            for (var i = 0; i <= 24; i++)
                m.AddSupport(Support.Fixed(m.AddNode(100 + i, i * 0.25, 4, 0)));
            m.SetPlate(new Plate(2, [new(0, 0, 0), new(6, 0, 0), new(6, 4, 0), new(0, 4, 0)], 0.12, C30, 0.25));
        }

        var g = new LoadCase("G", includeSelfWeight: true) { Nature = LoadNature.Permanent };
        if (top > 0)
            g.Add(new PlateLineLoad(1, new(0, 0, 0), new(6, 0, 0), -top));
        m.AddLoadCase(g);
        var d = ModelBridge.FromModel(m);
        if (water)
            d = WallPressureEdits.Put([1], "Água", new WallPressure(1, WallPressure.Water)).Apply(d);
        d = CombinationEdits.Generate(d).Edit!.Apply(d);
        var set = AnalysisRunner.Run(d, 1, TestContext.Current.CancellationToken);
        return (ModelBridge.ToModel(d), set);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cantilever_wall_with_water_matches_the_strip(bool reversed)
    {
        var (model, set) = Wall(0.25, reversed: reversed);
        var r = Assert.Single(SlabChecks.Walls(model, set));
        Assert.True(r.Issue is null, r.Issue);
        // Md = 1,4·γ·H³/6 = 63 kN·m/m no pé, tracionando a face da água (a cortante do elemento, a favor da segurança, passa até 8 % com esta malha); a outra face não é tracionada na vertical.
        var wet = r.Md.VerticalFront > r.Md.VerticalBack;
        var (md, dry, steel, face) = wet ? (r.Md.VerticalFront, r.Md.VerticalBack, r.VerticalFront, r.Front) : (r.Md.VerticalBack, r.Md.VerticalFront, r.VerticalBack, r.Back);
        Assert.InRange(md, 63, 63 * 1.08);
        Assert.True(dry < 0.05 * 63, $"{dry}");
        // A água fica do lado para onde a parede não é empurrada.
        var push = model.LoadCases.Single(c => c.Name == "Água").PlatePressures.Sum(p => p.At(-Height)) * PlaneGeometry.Normal(model.Plates.First().Outline).Y;
        Assert.Equal(push > 0 ? "−Y" : "+Y", face);
        // Cobrimento de elemento em contato com o solo, 3 cm, e a vertical por dentro: a área não fica abaixo da flexão simples.
        Assert.True(steel >= RectangularBeamFlexure.DesignSingly(1, 0.25, 0.25 - 0.03 - 0.015, 63, new ConcreteDesignParameters(30)).As);
        Assert.InRange(r.Wk, 0, r.WkLimit);
        Assert.Equal(2 * Height * Math.Sqrt(12) / 0.25, r.Lambda, 6);
        // Flecha da carga triangular no balanço, p·H⁴/(30·EI) = 2,39 mm, com a fluência; M = 45 kN·m/m fica no momento de fissuração (45,2).
        var elastic = 10 * Height * Math.Pow(Height, 4) / (30 * 26e6 * Math.Pow(0.25, 3) / 12);
        Assert.InRange(r.Deflection, elastic * (1 + ConcreteCriteria.ForWalls(model).Creep) * 0.99, elastic * (1 + ConcreteCriteria.ForWalls(model).Creep) * 1.10);
        Assert.Equal(2 * Height / 250, r.DeflectionLimit, 9);
    }

    [Fact]
    public void Cracked_wall_deflects_more_and_side_walls_shorten_the_span()
    {
        // 20 cm com água: 45 kN·m/m passa do momento de fissuração (29), e a flecha fica entre a do estádio I e a do II puro.
        var (model, set) = Wall(0.20);
        var r = Assert.Single(SlabChecks.Walls(model, set));
        var elastic = 10 * Height * Math.Pow(Height, 4) / (30 * 26e6 * Math.Pow(0.20, 3) / 12) * (1 + ConcreteCriteria.ForWalls(model).Creep);
        Assert.InRange(r.Deflection, 1.3 * elastic, 6 * elastic);
        // Duas paredes nas pontas, a 2,5 m: o vão que limita a flecha passa a ser a distância entre elas.
        var (box, boxSet) = Wall(0.20, width: 2.5, sides: true);
        var held = SlabChecks.Walls(box, boxSet).Single(w => w.Plate == 1);
        Assert.True(held.Error is null, held.Error);
        Assert.Equal(2.5 / 250, held.DeflectionLimit, 9);
        Assert.True(held.Deflection < elastic / 2);
    }

    [Fact]
    public void Wall_steel_reaches_the_takeoff_and_the_memorial()
    {
        var (model, set) = Wall(0.25);
        var r = Assert.Single(SlabChecks.Walls(model, set));
        var q = ConcreteMemberDesigner.Quantities(model, new ResultDesignForces(set), TestContext.Current.CancellationToken, wallLayers: SlabChecks.WallLayers([r]));
        var wall = Assert.Single(q.Walls);
        Assert.Equal((6 * Height * 0.25, 2 * 6 * Height), (wall.Volume, wall.Formwork));
        // Malha das quatro camadas em 18 m², mais dobras e esperas: nunca menos que a malha, nem o dobro dela.
        var mesh = r.Layers.Sum(l => l!.AreaPerMeter) * 6 * Height * 7850;
        Assert.InRange(q.SteelMass, mesh, 1.8 * mesh);
        Assert.Equal("Paredes", Assert.Single(q.Rates).Kind);
        Assert.Contains("parede;1;", ConcreteQuantitiesCsv.Write(q));
        Assert.Equal("Paredes", Assert.Single(ConcreteMemberDesigner.Quantities(model, new ResultDesignForces(set), TestContext.Current.CancellationToken).Undetailed).Kind);
        var chapters = ProjectMemorial.Build(model, set, ApostilaLevel.Technical).Chapters;
        Assert.Contains(chapters.SelectMany(c => c.Tables), t => t.Title.StartsWith("Paredes: lista de ferros", StringComparison.Ordinal) && t.Rows.Count == wall.Marks.Count);
        Assert.Contains(chapters.SelectMany(c => c.Tables).SelectMany(t => t.Rows), t => t[0].Contains("Paredes", StringComparison.Ordinal) && t[^1].Contains("kg/m³", StringComparison.Ordinal));
    }

    [Fact]
    public void Slab_on_top_props_the_wall()
    {
        var (model, set) = Wall(0.20, slab: true);
        var r = Assert.Single(SlabChecks.Walls(model, set));
        Assert.True(r.Issue is null, r.Issue);
        // Engastada embaixo e apoiada em cima: 1,4·γ·H³/15 = 25,2 no pé e 1,4·γ·H³/33,5 = 11,3 no vão; a laje segura um pouco do giro.
        Assert.InRange(Math.Max(r.Md.VerticalFront, r.Md.VerticalBack), 22, 26.5);
        Assert.InRange(Math.Min(r.Md.VerticalFront, r.Md.VerticalBack), 8, 12.5);
        Assert.Equal(Height * Math.Sqrt(12) / 0.20, r.Lambda, 6);
        // Engastada e apoiada com carga triangular: 0,00239·p·H⁴/EI, sem fissurar (18 kN·m/m contra 29), menos M·H²/(32·EI) do momento que a
        // laje de 12 cm e 4 m passa ao topo: a parte dela do engaste perfeito da água (p·H²/30) e a da parede no do peso da laje (g·4²/12).
        var ei = 26e6 * Math.Pow(0.20, 3) / 12;
        var (wall, floor) = (4 * ei / Height, 4 * 26e6 * Math.Pow(0.12, 3) / 12 / 4);
        var end = floor / (wall + floor) * 10 * Height * Height * Height / 30 + wall / (wall + floor) * 25 * 0.12 * 16 / 12;
        var total = (0.00239 * 10 * Height * Math.Pow(Height, 4) - end * Height * Height / 32) / ei * (1 + ConcreteCriteria.ForWalls(model).Creep);
        Assert.InRange(r.Deflection, 0.95 * total, 1.05 * total);
        Assert.Equal(Height / 250, r.DeflectionLimit, 9);
        Assert.True(r.Issue is null, r.Issue);
    }

    [Fact]
    public void Loaded_wall_resists_the_second_order_moment()
    {
        var (model, set) = Wall(0.15, top: 700, slab: true, water: false);
        var r = Assert.Single(SlabChecks.Walls(model, set));
        Assert.True(r.Issue is null, r.Issue);
        // Nd = 1,4·(700 + 25·0,15·3) e λ = 69,3: momento mínimo mais 2ª ordem a meia altura, na seção com as barras adotadas.
        // Com 15 cm, γn = 1,95 − 0,05·15 = 1,2 (13.2.3).
        Assert.Equal(1.2, r.GammaN, 9);
        var nd = 1.4 * (700 + 25 * 0.15 * Height / 2);
        var concrete = new ConcreteDesignParameters(30);
        var total = nd * (0.015 + 0.03 * 0.15) + nd * Height * Height / 10 * 0.005 / (0.15 * (nd / (0.15 * concrete.Fcd) + 0.5));
        var arm = 0.15 / 2 - 0.025 - 0.015; // classe I de pilar: 2,5 cm
        double Use(double steel) => new RectangularColumnSection(1, 0.15, [new(0, -arm, steel), new(0, arm, steel)], concrete).Utilization(1.2 * nd, 1.2 * total, 0);
        Assert.InRange(Use(Math.Min(r.VerticalFront, r.VerticalBack)), 0.80, 1.02);
        Assert.True(r.VerticalFront + r.VerticalBack >= Math.Max(0.004 * 0.15, 0.15 * r.Compression / Nbr6118.Fyd(500_000)));
        Assert.True(r.HorizontalFront >= 0.25 * r.VerticalFront);
        var memorial = string.Join("\n", ProjectMemorial.Build(model, set, ApostilaLevel.Technical).Chapters.SelectMany(c => c.Tables).SelectMany(t => t.Rows).SelectMany(r => r));
        Assert.Contains("Parede 1", memorial);
        Assert.Contains("γn = 1,20", memorial);
        // Sem a laje, 6 m de flambagem: λ = 139 com muita compressão não é verificada, e não passa calada.
        var (free, freeSet) = Wall(0.15, top: 700, water: false);
        Assert.Contains("λ = 139", Assert.Single(SlabChecks.Walls(free, freeSet)).Issue);
    }

    private static WallRow WithFire(StructuralModel model, ResultSet set, int minutes)
    {
        model.SetDesignCriterion(new DesignCriterion("Concreto", MaterialKind.CastInPlaceConcrete, new MemberDesign())
        { Options = new Dictionary<string, string> { [ConcreteCriteriaKeys.FireMinutes] = $"{minutes}" } });
        return Assert.Single(SlabChecks.Walls(model, set));
    }

    [Fact]
    public void Loaded_wall_has_pillar_bars_ties_and_the_fire_table_of_the_wall_column()
    {
        var (model, set) = Wall(0.15, top: 700, slab: true, water: false);
        var r = Assert.Single(SlabChecks.Walls(model, set));
        Assert.True(r.Loaded);
        Assert.Null(r.Fire);
        // 18.4.2.1: φ 10 ou mais, e o mesmo passo nas duas faces, para o grampo pegar uma barra em cada.
        Assert.True(r.Layers[0]!.Diameter >= 0.010 && r.Layers[1]!.Diameter >= 0.010 && r.Layers[0]!.Spacing == r.Layers[1]!.Spacing);
        Assert.Contains("grampos φ", r.BarText);
        var q = ConcreteMemberDesigner.Quantities(model, new ResultDesignForces(set), TestContext.Current.CancellationToken, wallLayers: SlabChecks.WallLayers([r]));
        Assert.Contains(q.Walls.SelectMany(w => w.Marks), b => b.Mark == "N8");

        // μfi = 0,7/λ, com λ o múltiplo de Nd e do momento total que esgota a seção com as barras adotadas, em conta à parte; Tabela 13 da
        // NBR 15200 com 60 min: 120 mm até μfi = 0,35 e 140 em 0,70, c1 = 10 mm.
        // O critério com o TRRF muda o cobrimento do modelo sem critério: as barras são as da verificação com ele.
        r = WithFire(model, set, 60);
        var f = r.Fire!;
        // 15.8.3.3.2: ν + 0,5 abaixo de 1, vale a curvatura-limite 0,005/h. A normal a meia altura é a do pé menos o peso de meia parede (0,8 %).
        var concrete = new ConcreteDesignParameters(30);
        var arm = 0.15 / 2 - r.Cover - 1.5 * r.Layers[0]!.Diameter;
        var section = new RectangularColumnSection(1, 0.15, [new(0, -arm, r.Layers[0]!.AreaPerMeter), new(0, arm, r.Layers[1]!.AreaPerMeter)], concrete);
        double Width(double n)
        {
            var total = n * (0.015 + 0.03 * 0.15) + n * Height * Height / 10 * 0.005 / 0.15;
            var scale = Enumerable.Range(0, 3000).Select(i => i / 1000.0).Last(k => section.Utilization(k * 1.2 * n, k * 1.2 * total, 0) <= 1);
            return 0.12 + 0.02 * (0.7 / scale - 0.35) / 0.35;
        }

        Assert.True(f.Ok, f.Error);
        Assert.InRange(f.HeightNeeded, Width(0.99 * r.Compression), Width(r.Compression));
        Assert.Equal((0.15, 0.010), (f.Height, f.C1Needed));
        Assert.Equal(r.Cover + r.Layers[2]!.Diameter + r.Layers[0]!.Diameter / 2, f.C1, 9);
        // 120 min pede 160 mm ou mais: 15 cm não atende, e o memorial diz.
        Assert.False(WithFire(model, set, 120).Fire!.Ok);
        var table = ProjectMemorial.Build(model, set, ApostilaLevel.Technical).Chapters.SelectMany(c => c.Tables).Single(t => t.Title.StartsWith("Lajes e paredes em situação de incêndio", StringComparison.Ordinal));
        Assert.Contains(table.Rows, row => row[0] == "Parede 1" && row[^1] == "NÃO ATENDE");
    }

    [Fact]
    public void Bent_wall_takes_the_slab_axis_distance_in_fire()
    {
        // Cortina em balanço, quase sem compressão: a Tabela 13 daria c1 = 25 mm em 90 min, e a laje em uma direção dá 30; em 180, 55.
        var (model, set) = Wall(0.25);
        var f = WithFire(model, set, 90).Fire!;
        Assert.True(f.Ok, f.Error);
        Assert.Contains("laje em uma direção", f.Kind);
        Assert.Equal(0.030, f.C1Needed);
        Assert.InRange(f.C1, 0.030, 0.055);
        Assert.False(WithFire(model, set, 180).Fire!.Ok);
    }

    [Fact]
    public void Thin_wall_fails_and_coverage_follows()
    {
        var (model, set) = Wall(0.12);
        Assert.NotNull(Assert.Single(SlabChecks.Walls(model, set)).Issue);
        Assert.Contains(DesignCoverage.Outside(model, slabsChecked: true), l => l.Contains("parede", StringComparison.Ordinal) && l.Contains("Revit", StringComparison.Ordinal));
        Assert.Contains(DesignCoverage.Outside(model), l => l.Contains("parede", StringComparison.Ordinal) && l.Contains("reacao_concreto", StringComparison.Ordinal));
    }
}
