using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Concrete;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Interop.Revit;
using Xunit;

namespace Reacao.Editor.Tests;

// Armadura do pilar calculada no Reação e levada ao pacote do Revit (ADR 0180, 10.1e). É também o pilar de exemplo do
// detalhamento: dois lances de 3 m, 30 × 30 cm, C30, com esforços só de demonstração.
public class RevitRebarsTests
{
    internal static StructuralModel Column()
    {
        var model = new StructuralModel();
        var nodes = Enumerable.Range(0, 3).Select(i => model.AddNode(i + 1, 0, 0, 3 * i)).ToList();
        var (section, material) = (new RectangleSection(0.30, 0.30).ToCoreSection(), Concrete.FromFck(30).ToCoreMaterial());
        for (var i = 0; i < 2; i++)
            // Sem vigas no modelo, o nó do meio não trava o pilar: ℓe = lance informado (K = 1), como se as vigas existissem.
            model.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], section, material)
            {
                Design = new MemberDesign { Role = MemberRole.Column, BucklingY = new BucklingAxis { Factor = 1 }, BucklingZ = new BucklingAxis { Factor = 1 } },
            });
        model.AddSupport(Support.Fixed(nodes[0]));
        var load = new LoadCase("G", includeSelfWeight: true);
        load.Add(new NodalLoad(nodes[1], Fz: -300));
        load.Add(new NodalLoad(nodes[2], Fx: 5, Fz: -300, My: 20));
        model.AddLoadCase(load);
        model.AddCombination(new LoadCombination("ELU 1", [(load, 1.4)]));
        return model;
    }

    [Fact]
    public void Column_rebars_go_to_the_package_in_metres_and_radians()
    {
        var document = ModelBridge.FromModel(Column());
        var model = ModelBridge.ToModel(document);
        var set = AnalysisRunner.Run(document, 1, TestContext.Current.CancellationToken);
        var package = RevitPackage.FromJson(RevitRebars.AddTo(RevitExchange.Export(model).Package, model, new ResultDesignForces(set)).ToJson());

        Assert.Equal([1, 2], package.Rebars.Select(r => r.Bar).Distinct());
        var stirrups = package.Rebars.Where(r => r.Stirrup).ToList();
        Assert.All(stirrups, s => Assert.Equal((3 * Math.PI / 4, 1.0), (s.HookAngle, s.Direction.Z)));
        // O lance de baixo sobe acima do nó 2 (espera); o de cima termina no topo. Grampos (18.2.4) são abertos com ganchos.
        Assert.True(package.Rebars.Where(r => r is { Bar: 1, Stirrup: false, HookAngle: 0 }).All(r => r.Points[^1].Z > 3.2));
        Assert.All(package.Rebars.Where(r => r is { Bar: 2, Stirrup: false, HookAngle: 0 }), r => Assert.Equal(6, r.Points[^1].Z, 9));
    }

    [Fact]
    public void Without_results_the_package_says_why_it_has_no_rebars()
    {
        var model = Column();
        var package = RevitRebars.AddTo(RevitExchange.Export(model).Package, model, null);

        Assert.Empty(package.Rebars);
        Assert.Contains(package.Warnings, w => w.Contains("calcule o modelo"));
    }

    [Fact]
    public void Equal_beam_bars_side_by_side_become_one_set()
    {
        // Três ø16 em y = 0, 5 e 10 cm, com os cantos primeiro, e uma na segunda camada: um conjunto de 3 a cada 5 cm e a outra solta.
        static RebarPlacement Bar(string mark, double y, double z) =>
            new(mark, RebarKind.Longitudinal, 0.016, [new(0, y, z + 0.2), new(0, y, z), new(5, y, z)], 0, 0, 0.08);
        var sets = RevitRebars.Together([Bar("N1", 0, 0), Bar("N1", 0.10, 0), Bar("N1", 0.05, 0), Bar("N1", 0, 0.04) with { Layer = 2 }, Bar("N2", 0.05, 0.04)]);

        Assert.Equal([("N1", 3), ("N1", 1), ("N2", 1)], sets.Select(b => (b.Mark, b.Count)));
        Assert.Equal((0.05, 1.0), (Math.Round(sets[0].Spacing, 9), Math.Round(sets[0].Direction.Y, 9)));
    }

    [Fact]
    public void Column_bars_of_different_lengths_get_their_own_position()
    {
        // Três que emendam com desvio (uma delas 1 cm diferente), uma que morre no lance e o estribo, que vem antes na lista.
        static RebarPlacement Bar(params (double X, double Z)[] points) =>
            new("N1", RebarKind.Longitudinal, 0.016, [.. points.Select(p => new Vector3(p.X, 0, p.Z))], 0, 0, 0.08);
        var tie = Bar((0, 0), (0.2, 0), (0.2, 0.4), (0, 0.4)) with { Mark = "N2", Kind = RebarKind.Stirrup };
        var bars = RevitRebars.ColumnMarks([tie, Bar((0, 0), (0, 2.79), (0.02, 2.85), (0.02, 3.44)), Bar((0, 0), (0, 2.78), (0.02, 2.85), (0.02, 3.44)),
            Bar((0, 0), (0, 2.85)), Bar((0, 0), (0, 2.64), (0.03, 2.85), (0.03, 3.44))]);

        Assert.Equal(["N1", "N1", "N2", "N3", "N4"], bars.Select(b => b.Mark));
        Assert.Equal(RebarKind.Stirrup, bars[^1].Kind);
    }

    [Fact]
    public void Bars_of_one_mark_have_one_length()
    {
        // 41,2 + 987,2 cm arredondam para os mesmos 41 e 987 da outra, com 0,5 cm a mais no total; a perna está no fim.
        var bar = new RebarPlacement("N6", RebarKind.Longitudinal, 0.0125, [new(0, 0, 0), new(9.872, 0, 0), new(9.872, 0, -0.412)], 0, 0, 0.0625);

        var fitted = RevitRebars.Fitted(bar, [0.410, 9.869]);

        Assert.Equal([9.869, 0.410], fitted.Points.Zip(fitted.Points.Skip(1), (p, q) => Math.Round((q - p).Length, 6)));
        Assert.All(fitted.Points.Zip(bar.Points), p => Assert.InRange((p.First - p.Second).Length, 0, 0.003));
        Assert.Same(bar, RevitRebars.Fitted(bar, [0.412, 9.872]));
    }

    [Fact]
    public void Bar_outside_its_span_goes_to_the_span_that_holds_it()
    {
        static RevitBar Beam(int id, double from, double to) => new(id, RevitBarKind.Beam, new(from, 0, 3), new(to, 0, 3), new(0, 0, 1), "20x60", "C25") { Mark = "V110" };
        var package = new RevitPackage { Bars = [Beam(1, 0, 2.9), Beam(2, 2.9, 7), Beam(3, 7, 8)] };
        static RevitRebar Bar(double from, double to) => new(1, "N8", false, 0.0125, "CA-50", [new(from, 0, 2.7), new(to, 0, 2.7)], new(0, 1, 0));

        Assert.Equal(2, RevitRebars.HostOf(package, Bar(4.55, 7.12)));
        // A que começa no trecho dela fica nele.
        Assert.Equal(1, RevitRebars.HostOf(package, Bar(2.4, 7.12)));
    }

    [Fact]
    public void Equal_beam_bars_out_of_step_become_one_set()
    {
        // Costela que desvia 2 cm numa ponta e 1 cm na outra, a do outro lado virada, e a mesma barra no sentido contrário; negativos fora de passo.
        static RevitRebar Bar(string mark, int layer, params (double X, double Y, double Z)[] points) =>
            new(7, mark, false, 0.010, "CA-50", [.. points.Select(p => new RevitPoint(p.X, p.Y, p.Z))], new(0, 1, 0), Layer: layer);
        static RevitRebar Side(double y, double sign, double z) => Bar("N1", 0, (0, y, z), (0.2, y, z), (0.3, y + sign * 0.02, z), (3, y + sign * 0.02, z), (3.1, y + sign * 0.01, z), (4, y + sign * 0.01, z));
        static RevitRebar Top(double y, double z) => Bar("N2", 1, (0, y, z - 0.2), (0, y, z), (4, y, z));
        var back = Side(0.12, 1, 0.4);
        var sets = RevitRebars.Gathered([Side(0, -1, 0.2), Side(0.12, 1, 0.2), back with { Points = [.. back.Points.Reverse()] }, Top(0, 0.6), Top(0.03, 0.6) with { Count = 2, Spacing = 0.04 },
            Top(0, 0.05), Bar("N1", 0, (5, 0, 0.2), (5.2, 0, 0.2), (5.3, -0.02, 0.2), (8, -0.02, 0.2), (8.1, -0.01, 0.2), (9, -0.01, 0.2))]);

        // As de baixo e as do vão seguinte são outros desenhos.
        Assert.Equal([("N1", 3), ("N2", 3), ("N2", 1), ("N1", 1)], sets.Select(b => (b.Mark, b.Count)));
        Assert.Equal([0.03, 0.07], sets[1].Places.Select(p => Math.Round(p[0].Y, 9)));
        Assert.All(sets.SelectMany(b => b.Places.Select(p => RevitRebarFit.Between(b.Points, p)!.Value.Off)), off => Assert.InRange(off, 0, 1e-9));
    }

    [Fact]
    public void The_whole_beam_has_one_position_per_bar()
    {
        // V101 de três vãos com 20 × 50 nas pontas e 25 × 50 no meio: três elementos no Revit, uma lista de posições só.
        var model = new StructuralModel();
        var nodes = new[] { 0.0, 4, 10, 14 }.Select((x, i) => model.AddNode(i + 1, x, 0, 3)).ToList();
        var concrete = Concrete.FromFck(30).ToCoreMaterial();
        var load = new LoadCase("G", includeSelfWeight: true);
        model.AddLoadCase(load);
        for (var i = 0; i < 3; i++)
        {
            var member = model.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], new RectangleSection(i == 1 ? 0.25 : 0.20, 0.50).ToCoreSection(), concrete));
            load.Add(new MemberUniformLoad(member, LoadDirection.GlobalZ, i == 1 ? -30 : -15));
        }

        nodes.ForEach(n => model.AddSupport(n.Id is 1 or 4 ? Support.Fixed(n) : Support.Pinned(n)));
        model.AddCombination(new LoadCombination("ELU 1", [(load, 1.4)]));
        model.SetMemberGroup(new MemberGroup("V101", [1, 2, 3]));
        var document = ModelBridge.FromModel(model);
        model = ModelBridge.ToModel(document);
        var set = AnalysisRunner.Run(document, 1, TestContext.Current.CancellationToken);
        var package = RevitRebars.AddTo(RevitExchange.Export(model).Package, model, new ResultDesignForces(set));

        Assert.Equal(["V101", "V101", "V101"], package.Bars.Select(b => b.Mark));
        Assert.Equal(3, package.Rebars.Select(r => r.Bar).Distinct().Count());
        static double Length(RevitRebar r) => r.Points.Zip(r.Points.Skip(1), (a, b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2) + Math.Pow(a.Z - b.Z, 2))).Sum();
        Assert.All(package.Rebars.GroupBy(r => r.Mark), g =>
        {
            Assert.Single(g.Select(r => (r.Diameter, r.Stirrup)).Distinct());
            Assert.InRange(g.Max(Length) - g.Min(Length), 0, 0.04);
        });
        // Os vãos das pontas são iguais, espelhados: a mesma posição arma os dois.
        Assert.Contains(package.Rebars.GroupBy(r => r.Mark), g => g.Any(r => r is { Bar: 1, Stirrup: false }) && g.Any(r => r.Bar == 3));
        var number = package.Rebars.ToLookup(r => r.Stirrup, r => int.Parse(r.Mark[1..], System.Globalization.CultureInfo.InvariantCulture));
        Assert.True(number[true].Min() > number[false].Max());
    }

    [Theory]
    [InlineData(0.001, 2)]
    [InlineData(0.004, 4)]
    public void Crank_too_short_for_revit_goes_straight(double offset, int points)
    {
        var bar = new RebarPlacement("N1", RebarKind.Longitudinal, 0.016, [new(0, 0, 0), new(0, 0, 2.8), new(offset, 0, 2.8 + 6 * offset), new(offset, 0, 3.4)], 0, 0, 0);

        var sent = RevitRebars.Uncranked(bar);

        Assert.Equal(points, sent.Count);
        Assert.Equal(3.4, sent[^1].Z, 9);
        if (points == 2)
            Assert.Equal(0, sent[^1].X, 9);
    }

    [Fact]
    public void Foundation_goes_with_its_outline_and_rebars_apart_from_the_bars()
    {
        // Sapata 1 e barra 1 no mesmo pacote: 2,0 × 1,5 × 0,5 m girada de 90°, com o centro 0,3 m ao lado do pilar em Y.
        var source = Column();
        source.Foundations =
        [
            new Foundation(1, FoundationKind.Footing, [new FoundationColumn(1, 0.3, 0.3)], 2.0, 1.5, 0.5, 0.05, 25_000)
            {
                Rotation = Math.PI / 2, OffsetY = 0.3, SoilPressure = 300, Bars = [new FoundationBars("a", 0.0125, 8), new FoundationBars("b", 0.010, 10)],
            },
        ];
        var document = ModelBridge.FromModel(source);
        var model = ModelBridge.ToModel(document);
        var set = AnalysisRunner.Run(document, 1, TestContext.Current.CancellationToken);
        var package = RevitPackage.FromJson(RevitRebars.AddTo(RevitExchange.Export(model).Package, model, new ResultDesignForces(set)).ToJson());

        var slab = Assert.Single(package.Slabs);
        Assert.Equal((1, true, 0.5, "C25"), (slab.Number, slab.Foundation, slab.Thickness, slab.Material));
        Assert.Contains(package.Materials, m => m.Name == "C25" && m.Fck == 25);
        // A direção a (2,0 m) aponta para +Y: o primeiro lado vai de (0,75; −0,7) a (0,75; 1,3), na face de cima.
        Assert.Equal([(0.75, -0.7, 0.0), (0.75, 1.3, 0.0), (-0.75, 1.3, 0.0), (-0.75, -0.7, 0.0)],
            slab.Outline.Select(p => (Math.Round(p.X, 9), Math.Round(p.Y, 9), Math.Round(p.Z, 9))));
        // Pilar 30 × 30 com cortante, 4 φ 12,5: a armadura transversal mínima (17.4.1.1.1) pede 1,74 cm²/m por ramo, φ5 c/11 em vez
        // de φ6,3 a cada 12φ = 15 cm; quatro dentro da sapata.
        Assert.Equal([("F1.1", 8), ("F1.2", 10), ("F1.E", 1), ("F1.T", 4)], slab.Rebars.Select(r => (r.Mark, r.Count)).Distinct());
        // Barras "a" dentro do contorno, com o cobrimento de 5 cm.
        Assert.All(slab.Rebars[0].Points, p => Assert.InRange(p.Y, -0.65, 1.25));
        Assert.Equal([1, 2], package.Rebars.Select(r => r.Bar).Distinct());

        // Sem calcular, as malhas vão e as esperas não.
        var raw = Assert.Single(RevitRebars.AddTo(RevitExchange.Export(model).Package, model, null).Slabs);
        Assert.Equal(["F1.1", "F1.2"], raw.Rebars.Select(r => r.Mark));
    }

    [Fact]
    public void Foundation_takes_the_service_loads_of_its_column()
    {
        // Estática do pilar de 6 m: V = 5 kN, M na base = 20 + 5 × 6 kN·m e N = 2 × 300 kN + peso; o vento ao contrário tira 10 kN e inverte o V.
        var source = Column();
        var wind = new LoadCase("W");
        wind.Add(new NodalLoad(source.GetNode(3), Fx: -8, Fy: 2, Fz: 10));
        source.AddLoadCase(wind);
        source.AddCombination(new LoadCombination("ELS 1", [(source.LoadCases[0], 1.0)]) { Kind = CombinationKind.ServiceRare });
        source.AddCombination(new LoadCombination("ELS 2", [(source.LoadCases[0], 1.0), (wind, 1.0)]) { Kind = CombinationKind.ServiceRare });
        source.Foundations = [new Foundation(1, FoundationKind.Footing, [new FoundationColumn(1, 0.3, 0.3)], 2.0, 1.5, 0.5, 0.05, 25_000)];
        var document = ModelBridge.FromModel(source);
        var model = ModelBridge.ToModel(document);
        var set = AnalysisRunner.Run(document, 1, TestContext.Current.CancellationToken);
        var package = RevitPackage.FromJson(RevitRebars.AddTo(RevitExchange.Export(model).Package, model, new ResultDesignForces(set), set).ToJson());

        var loads = Assert.Single(package.Slabs).Loads!;
        var weight = 0.3 * 0.3 * 6 * source.Members.First().Material.UnitWeight;
        Assert.Equal(10, loads.NMax - loads.NMin, 6);
        Assert.Equal(600 + weight, loads.NMax, 1);
        Assert.Equal((5.0, -3.0, 2.0, 0.0), (Math.Round(loads.FxMax, 6), Math.Round(loads.FxMin, 6), Math.Round(loads.FyMax, 6), Math.Round(loads.FyMin, 6)));
        Assert.Equal((50.0, 0.0, 0.0, -12.0), (Math.Round(loads.MyMax, 6), Math.Round(loads.MyMin, 6), Math.Round(loads.MxMax, 6), Math.Round(loads.MxMin, 6)));

        // Sem os resultados, a fundação vai sem os esforços.
        Assert.Null(Assert.Single(RevitRebars.AddTo(RevitExchange.Export(model).Package, model, null).Slabs).Loads);
    }

    [Fact]
    public void Pile_cap_goes_with_the_pile_tops_under_it()
    {
        var model = new StructuralModel();
        model.AddNode(1, 1, 2, 0);
        model.Foundations = [new Foundation(7, FoundationKind.PileCap, [new FoundationColumn(1, 0.3, 0.3)], 3.0, 1.0, 0.8, 0.05, 25_000)
        {
            Piles = [new FoundationPile(-1, 0), new FoundationPile(1, 0)], PileDiameter = 0.40, PileCapacity = 800,
        }];
        var package = RevitRebars.AddTo(RevitExchange.Export(model).Package, model, null);

        var slab = Assert.Single(package.Slabs);
        Assert.Equal([new RevitPoint(0, 2, -0.8), new RevitPoint(2, 2, -0.8)], slab.Piles);
        Assert.Contains(package.Warnings, w => w.Contains("sem armadura adotada") && w.Contains('7'));
        Assert.Throws<InvalidDataException>(() => RevitPackage.FromJson((package with { Slabs = [slab, slab] }).ToJson()));
    }

    [Fact]
    public void Lightened_slab_goes_as_a_floor_of_two_layers()
    {
        var model = new StructuralModel();
        static Vector3[] Box(double x, double y, double a, double b) => [new(x, y, 3), new(x + a, y, 3), new(x + a, y + b, 3), new(x, y + b, 3)];
        var concrete = Concrete.FromFck(30).ToCoreMaterial();
        model.SetPlate(new Plate(1, Box(0, 0, 6, 6), 0.20, concrete, 0.5)
        {
            System = new SlabSystem(SlabType.Ribbed) { Direction = new(1, 0, 0), RibSpacing = 0.5, RibWidth = 0.1, TotalHeight = 0.25, Topping = 0.05 },
        });
        model.SetPlate(new Plate(2, Box(6, 0, 6, 6), 0.20, concrete, 0.5) { System = new SlabSystem(SlabType.HollowCore) { Direction = new(1, 0, 0), Product = "PA 15", Topping = 0.05 } });
        model.SetPlate(new Plate(3, Box(12, 0, 6, 6), 0.20, concrete, 0.5) { System = new SlabSystem(SlabType.HollowCore) { Direction = new(1, 0, 0), Product = "PA 20" } });
        model.SetPlate(new Plate(4, Box(18, 0, 6, 6), 0.18, concrete, 0.5) { System = new SlabSystem(SlabType.PostTensioned) });

        var package = RevitPackage.FromJson(RevitExchange.Export(model).Package.ToJson());

        Assert.Equal([(0.25, 0.20, "Nervuras 10/50 cm"), (0.20, 0.15, "Painel alveolar PA 15"), (0.20, 0, ""), (0.18, 0, "")],
            package.Slabs.Select(l => (Math.Round(l.Thickness, 9), Math.Round(l.LowerThickness, 9), l.LowerMaterial)));
        // Concreto da nervurada: (5 + 20 · 10/50) / 25; do painel alveolar o Reação não sabe.
        Assert.Equal([0.36, 0, 1, 1], package.Slabs.Select(l => Math.Round(l.ConcreteShare, 9)));
        Assert.Contains(package.Warnings, w => w.Contains("duas camadas") && w.Contains("1, 2"));
        Assert.Contains(package.Warnings, w => w.Contains("como maciças: 3."));

        // A placa tem a espessura equivalente (20 cm), e o piso, os 25 cm: a malha fica junto da face de baixo do piso.
        model.SlabReinforcements = [new SlabReinforcement(1) { BottomX = new(0.008, 0.15), BottomY = new(0.008, 0.15) }];
        var rebars = RevitRebars.AddTo(RevitExchange.Export(model).Package, model, null).Slabs[0].Rebars;
        Assert.InRange(rebars.Min(r => r.Points[0].Z) - (3.10 - 0.25), 0.02, 0.04);
    }

    [Fact]
    public void Ribbed_slab_goes_with_its_share_of_concrete()
    {
        var model = new StructuralModel();
        static Vector3[] Box(double a, double b) => [new(0, 0, 3), new(a, 0, 3), new(a, b, 3), new(0, b, 3)];
        var system = new SlabSystem(SlabType.Ribbed) { TwoWay = true, Direction = new(1, 0, 0), RibSpacing = 0.61, RibWidth = 0.13, TotalHeight = 0.26, Topping = 0.05 };
        model.SetPlate(new Plate(1, Box(6, 6), 0.26, Concrete.FromFck(25).ToCoreMaterial(), 0.5) { System = system, Regions = [new SlabRegion(SlabRegionKind.Solid, Box(3, 3)) { Thickness = 0.26 }] });

        // Por célula de 61 x 61: nervuras em 1 - (48/61)² da área; um quarto da laje é maciço.
        var ribs = 1 - Math.Pow(48.0 / 61, 2);
        Assert.Equal((5 + 21 * (0.25 + 0.75 * ribs)) / 26, RevitExchange.Export(model).Package.Slabs.Single().ConcreteShare, 9);
    }

    [Fact]
    public void Calculated_ribbed_slab_takes_its_rib_bars()
    {
        // Nervuras a cada 50 cm numa faixa de 2 m: quatro nervuras com barra embaixo, a 30 cm da face de cima.
        var model = SlabChecksTests.RibbedOneWay();
        var set = SlabChecksTests.Run(model);
        var slab = RevitRebars.AddTo(RevitExchange.Export(model).Package, model, null, set).Slabs.Single();
        var ribs = slab.Rebars.MinBy(r => r.Points[0].Z)!;
        Assert.Equal(0.5, ribs.Spacing, 9);
        Assert.InRange(ribs.Points[0].Z - (slab.Outline[0].Z - 0.30), 0.015, 0.05);
        Assert.True(slab.Rebars.Where(r => r.Mark == ribs.Mark).Sum(r => r.Count * Math.PI * r.Diameter * r.Diameter / 4) >= 4 * SlabChecks.Ribbed(model, set).Single().AsPositive);
    }

    [Theory]
    [InlineData(PlateAlignment.Top, -0.06)]
    [InlineData(PlateAlignment.Bottom, 0.06)]
    public void Bars_follow_the_slab_drawn_with_a_face_on_the_floor_level(PlateAlignment alignment, double shift)
    {
        (double Top, List<double> Bars) Of(PlateAlignment at)
        {
            var model = new StructuralModel();
            model.SetPlate(new Plate(1, [new(0, 0, 3), new(4, 0, 3), new(4, 4, 3), new(0, 4, 3)], 0.12, Concrete.FromFck(25).ToCoreMaterial(), 0.5) { Alignment = at });
            model.SlabReinforcements = [new SlabReinforcement(1) { BottomX = new(0.008, 0.15), BottomY = new(0.008, 0.15), TopX = new(0.008, 0.15), TopY = new(0.008, 0.15) }];
            var slab = RevitRebars.AddTo(RevitExchange.Export(model).Package, model, null).Slabs.Single();
            return (slab.Outline[0].Z, [.. slab.Rebars.SelectMany(r => r.Points).Select(p => p.Z)]);
        }

        var (middle, moved) = (Of(PlateAlignment.Middle), Of(alignment));

        Assert.NotEmpty(middle.Bars);
        Assert.Equal(middle.Top + shift, moved.Top, 9);
        Assert.All(middle.Bars.Zip(moved.Bars), z => Assert.Equal(z.First + shift, z.Second, 9));
    }

    [Fact]
    public void Slabs_of_a_floor_share_the_marks_of_equal_bars()
    {
        // Duas lajes de 4 × 3 m lado a lado, a segunda com abertura, no plano médio z = 3; e uma parede, que não vai.
        var concrete = Concrete.FromFck(25).ToCoreMaterial();
        static Vector3[] Box(double x, double y, double lx, double ly) => [new(x, y, 3), new(x + lx, y, 3), new(x + lx, y + ly, 3), new(x, y + ly, 3)];
        var model = new StructuralModel();
        model.SetPlate(new Plate(1, Box(0, 0, 4, 3), 0.12, concrete, 0.5));
        model.SetPlate(new Plate(2, Box(4, 0, 4, 3), 0.12, concrete, 0.5) { Openings = [Box(5, 1, 1, 1)] });
        model.SetPlate(new Plate(3, [new(0, -2, 0), new(4, -2, 0), new(4, -2, 3), new(0, -2, 3)], 0.15, concrete, 0.5) { Kind = PlateKind.Wall }); // longe das lajes: parede sob a borda a apoiaria e mudaria as barras
        SlabBars mesh = new(0.008, 0.15);
        model.SlabReinforcements = [new SlabReinforcement(1) { BottomX = mesh, BottomY = mesh }, new SlabReinforcement(2) { BottomX = mesh, BottomY = mesh }];

        var package = RevitPackage.FromJson(RevitRebars.AddTo(RevitExchange.Export(model).Package, model, null).ToJson());
        Assert.Equal([1, 2], package.Slabs.Select(s => s.Number));
        Assert.All(package.Slabs, s => Assert.Equal((false, 0.12, 3.06), (s.Foundation, s.Thickness, Math.Round(s.Outline[0].Z, 9))));
        Assert.Equal(4, Assert.Single(package.Slabs[1].Openings).Count);
        Assert.Contains(package.Warnings, w => w.Contains("1 placas"));

        // N1 = 4,08 m em x e N2 = 3,08 m em y, iguais nas duas lajes; as cortadas na abertura e os reforços ganham outras posições.
        string[] MarksOf(int slab) => package.Slabs[slab].Rebars.Select(r => r.Mark).Distinct().ToArray();
        Assert.Equal(["N1", "N2"], MarksOf(0));
        Assert.True(MarksOf(1).Length > 3 && MarksOf(1).Contains("N1") && MarksOf(1).Contains("N2"));
        Assert.All(package.Slabs.SelectMany(s => s.Rebars).GroupBy(r => r.Mark),
            g => Assert.Single(g.Select(r => Math.Round(r.Points[0].DistanceTo(r.Points[^1]), 2)).Distinct()));
    }

    [Fact]
    public void Sloped_footing_takes_the_plateau_around_the_column()
    {
        // 2,0 × 1,6 m girada de 90°, h0 = 30 e h1 = 60 cm; o pilar 20 × 40 fica 0,2 m antes do centro em X global, com folga de 5 cm.
        var model = new StructuralModel();
        model.AddNode(1, 0, 0, 0);
        model.Foundations = [new Foundation(1, FoundationKind.Footing, [new FoundationColumn(1, 0.20, 0.40)], 2.0, 1.6, 0.6, 0.05, 25_000)
        {
            Rotation = Math.PI / 2, OffsetX = 0.2, SoilPressure = 300, EdgeHeight = 0.30, TopMargin = 0.05,
        }];
        Assert.Empty(model.Foundations[0].Validate());
        var slab = Assert.Single(RevitPackage.FromJson(RevitExchange.Export(model).Package.ToJson()).Slabs);

        Assert.Equal((0.6, 0.3), (slab.Thickness, slab.EdgeThickness));
        // O lado ap = 0,20 (+ folgas = 0,30) corre em Y global; o topo fica em volta do pilar, na origem.
        Assert.Equal([(0.25, -0.15, 0.0), (0.25, 0.15, 0.0), (-0.25, 0.15, 0.0), (-0.25, -0.15, 0.0)],
            slab.Plateau.Select(p => (Math.Round(p.X, 9), Math.Round(p.Y, 9), Math.Round(p.Z, 9))));
    }

    [Fact]
    public void Footing_under_fill_takes_the_pedestal_as_its_own_column()
    {
        // Sapata 1,35 × 1,25 × 0,40 girada de 90°, pilarete 55 × 43 cm, aterro de 0,60 m e pilar de aço de 13,3 × 20,7 cm.
        var model = new StructuralModel();
        model.AddNode(1, 2, 3, 0);
        model.AddNode(2, 2, 3, 5);
        var steel = new Material("A572", 2.0e8, 78.5, 7.7e7, 1.2e-5, 7.85) { Kind = MaterialKind.Steel };
        model.AddMember(new Member(1, model.GetNode(1), model.GetNode(2), CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(0.133, 0.207)), steel)
        { Design = new MemberDesign { Role = MemberRole.Column } });
        model.Foundations = [new Foundation(1, FoundationKind.Footing, [new(1, 0.55, 0.43)], 1.35, 1.25, 0.4, 0.05, 25_000)
            { Rotation = Math.PI / 2, OffsetX = 0.1, SoilPressure = 150, FillHeight = 0.6, Bars = [new("a", 0.010, 9, 0.15), new("b", 0.010, 9, 0.15)] }];
        var package = RevitPackage.FromJson(RevitRebars.AddTo(RevitExchange.Export(model).Package, model, null).ToJson());
        var slab = Assert.Single(package.Slabs);
        var pedestal = slab.Pedestal!;

        // Do topo da sapata ao nó, no eixo do pilar e não no centro da sapata; a barra 1 continua sendo a de aço.
        Assert.Equal(-0.6, slab.Outline[0].Z, 9);
        Assert.Equal((-1, new RevitPoint(2, 3, -0.6), new RevitPoint(2, 3, 0)), (pedestal.Id, pedestal.Start, pedestal.End));
        Assert.Equal(1, Assert.Single(package.Bars).Id);
        // A altura da seção (43) corre na direção b, que com o giro é −X; o material é o da sapata.
        Assert.Equal((-1.0, 0.0), (Math.Round(pedestal.Up.X, 9), Math.Round(pedestal.Up.Y, 9)));
        Assert.Equal((RevitShape.Rectangle, 0.55, 0.43), package.SectionOf(pedestal) is var s ? (s.Shape, s.Width, s.Height) : default);
        Assert.Equal(RevitMaterialKind.Concrete, package.MaterialOf(pedestal).Kind);
        Assert.Equal(slab.Material, pedestal.Material);
        // Só os estribos moram no pilarete: as verticais nascem na sapata e a malha é dela.
        Assert.Equal(["F1.PE"], slab.Rebars.Where(slab.InPedestal).Select(r => r.Mark).Distinct());
        Assert.Contains(slab.Rebars, r => r.Mark == "F1.P");
    }
}
