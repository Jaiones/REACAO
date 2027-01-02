using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Flecha e fissuras da laje sobre pilares sem vigas (ABNT NBR 6118:2023, 17.3.2.1, 17.3.3.2 e Tabela 13.3): o limite é o do vão
/// entre pilares, seja qual for o número de vãos da placa, e a região maciça da nervurada tem a rigidez e as barras dela.
/// </summary>
public sealed class FlatSlabServiceTests
{
    private const double C = 0.40;

    private static readonly Material C40 = new("C40", 31_875_798, 25, 31_875_798 / 2.4) { Kind = MaterialKind.CastInPlaceConcrete };

    private static (StructuralModel Model, ResultSet Set) Slab(int spans, double l, double h, double live, Func<Plate, Plate>? change = null, double mesh = 0.5)
    {
        var m = new StructuralModel();
        var side = spans * l;
        var plate = new Plate(1, [new(0, 0, 0), new(side, 0, 0), new(side, side, 0), new(0, side, 0)], h, C40, mesh) { LocalAxisX = new Vector3(1, 0, 0) };
        m.SetPlate(change?.Invoke(plate) ?? plate);
        var g = new LoadCase("G", includeSelfWeight: true);
        var q = new LoadCase("Q");
        q.Add(new PlatePressure(1, -live));
        var section = new Section("Ret 40x40", C * C, C * C * C * C / 12, C * C * C * C / 12, 0.14 * C * C * C * C) { Bounds = new SectionBounds(-C / 2, C / 2, -C / 2, C / 2) };
        var id = 0;
        for (var i = 0; i <= spans; i++)
            for (var j = 0; j <= spans; j++)
            {
                id++;
                var (top, foot) = (m.AddNode(id, i * l, j * l, 0), m.AddNode(100 + id, i * l, j * l, -3));
                m.AddSupport(new Support(foot, [true, true, true, true, true, true]));
                m.AddMember(new Member(id, foot, top, section, C40) { Design = new MemberDesign { Role = MemberRole.Column } });
            }

        m.AddLoadCase(g);
        m.AddLoadCase(q);
        m.AddCombination("ELU", (g, 1.4), (q, 1.4));
        m.AddCombination(new LoadCombination("CQP", [(g, 1.0), (q, 0.4)]) { Kind = CombinationKind.ServiceQuasiPermanent });
        m.AddCombination(new LoadCombination("CF", [(g, 1.0), (q, 0.6)]) { Kind = CombinationKind.ServiceFrequent });
        m = ModelBridge.ToModel(ModelBridge.FromModel(m));
        return (m, AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Deflection_limit_is_the_span_between_columns_and_not_the_side_of_the_plate()
    {
        var (three, four) = (Slab(3, 7, 0.18, 1), Slab(4, 7, 0.18, 1));
        var (a, b) = (Assert.Single(SlabChecks.Serviceability(three.Model, three.Set)), Assert.Single(SlabChecks.Serviceability(four.Model, four.Set)));
        Assert.Null(a.Error);
        Assert.Null(b.Error);
        Assert.Equal((7, 0.028), (Math.Round(a.Lx, 6), Math.Round(a.DeflectionLimit, 6)));
        Assert.Equal((a.Lx, a.DeflectionLimit), (b.Lx, b.DeflectionLimit)); // antes, 21 e 28 m: 84 e 112 mm
        Assert.InRange(b.Deflection / a.Deflection, 0.9, 1.1);
    }

    private static Func<Plate, Plate> Ribbed(int spans, double l, double half) => p => p with
    {
        Thickness = 0.35,
        System = new SlabSystem(SlabType.Ribbed) { TwoWay = true, RibSpacing = 0.8, RibWidth = 0.15, TotalHeight = 0.35, Topping = 0.05, Direction = new Vector3(1, 0, 0) },
        Regions = [.. from i in Enumerable.Range(0, spans + 1)
                      from j in Enumerable.Range(0, spans + 1)
                      let x0 = Math.Max(i * l - half, 0)
                      let x1 = Math.Min(i * l + half, spans * l)
                      let y0 = Math.Max(j * l - half, 0)
                      let y1 = Math.Min(j * l + half, spans * l)
                      select new SlabRegion(SlabRegionKind.Solid, [new(x0, y0, 0), new(x1, y0, 0), new(x1, y1, 0), new(x0, y1, 0)]) { Thickness = 0.35 }],
    };

    [Fact]
    public void A_larger_solid_region_does_not_make_the_ribbed_slab_sag_or_crack_more()
    {
        SlabServiceRow Row(double half) => Slab(3, 9.6, 0.35, 3, Ribbed(3, 9.6, half), 0.8) is var (model, set) && SlabChecks.Ribbed(model, set).Single() is { } r
            ? r.Service ?? throw new InvalidOperationException(r.Error) : null!;
        var (small, large) = (Row(1.6), Row(4.0));
        Assert.Null(small.Error);
        Assert.Null(large.Error);
        Assert.Equal(9.6, large.Lx, 6);
        // Com a seção da nervura na região maciça, a fissuração multiplicava a flecha por 3,3 e 4,4 (74 e 110 mm).
        Assert.InRange(small.StiffnessFactor, 1.2, 1.7);
        Assert.InRange(large.StiffnessFactor / small.StiffnessFactor, 0.8, 1.2);
    }

    [Fact]
    public void Rib_shear_at_the_solid_region_is_the_one_of_a_rib_and_not_the_peak_of_the_mesh()
    {
        double V(double mesh) => Slab(2, 8, 0.35, 4, Ribbed(2, 8, 1.2), mesh) is var (model, set) && SlabChecks.Ribbed(model, set).Single() is { Error: null } r
            ? r.Vd : throw new InvalidOperationException();
        var (coarse, fine) = (V(0.5), V(0.25));
        // O pico da casca no canto da região maciça crescia com a malha: 28 % aqui, de 0,50 para 0,25 m.
        Assert.InRange(fine / coarse, 0.9, 1.2);
    }

    [Fact]
    public void Rib_hogging_is_read_at_the_edge_of_the_solid_region_and_the_solid_shear_is_averaged()
    {
        RibbedSlabRow Row(double mesh, double live = 4) => Slab(2, 8, 0.35, live, Ribbed(2, 8, 1.2), mesh) is var (model, set) ? SlabChecks.Ribbed(model, set).Single() : default!;
        var (coarse, fine) = (Row(1), Row(0.25));
        // Pelo centro da casca, o momento de cima da nervura saía menor quanto maior a malha: 43 e 69 kN·m aqui.
        Assert.InRange(coarse.MdNegative / fine.MdNegative, 0.95, 1.05);
        Assert.InRange(fine.SolidVd / coarse.SolidVd, 0.9, 1.25);
        // Malha maior que a altura útil com a cortante do maciço acima de metade da resistência: pendência; com a fina, não.
        Assert.Contains(Row(1, 10).Pending, p => p.Code == "MACICO_MALHA_GROSSA");
        Assert.DoesNotContain(Row(0.25, 10).Pending, p => p.Code == "MACICO_MALHA_GROSSA");
    }

    [Theory]
    [InlineData(0.02)]
    [InlineData(0.10)]
    public void A_column_slightly_off_its_row_does_not_become_a_span_of_the_slab(double off)
    {
        // Comparação com o Eberick (31/12): 4 vãos de 4 m por 3 de 9 m, com um pilar fora da fila. O limite ia de 16 para 0,1 mm.
        SlabServiceRow Row(double d)
        {
            var m = new StructuralModel();
            m.SetPlate(new Plate(1, [new(0, 0, 0), new(16, 0, 0), new(16, 27, 0), new(0, 27, 0)], 0.24, C40, 1) { LocalAxisX = new Vector3(1, 0, 0) });
            for (var i = 0; i < 20; i++)
                Column(m, i + 1, i / 4 * 4, i % 4 * 9 + (i == 9 ? d : 0));
            return Assert.Single(SlabChecks.Serviceability(m, Solve(m, 2)));
        }

        var (straight, moved) = (Row(0), Row(off));
        Assert.Equal(4, straight.Lx, 6);
        Assert.Equal(straight.Lx, moved.Lx, 6);
        Assert.InRange(moved.Deflection / straight.Deflection, 0.9, 1.1);
    }

    [Fact]
    public void A_column_off_the_axis_of_a_band_beam_does_not_pry_the_slab()
    {
        // Comparação com o Eberick (31/12): nervurada rotulada em vigas-faixa 160 × 60, com um pilar 13 cm fora do eixo da faixa. A laje
        // presa ao pilar e à viga dava 96 e 146 kN·m de momento de cima (malhas de 0,8 e 0,4 m), contra 5 e 6 com o pilar no eixo.
        static Section Rect(double b, double h) => new($"{b}x{h}", b * h, b * h * h * h / 12, h * b * b * b / 12, 0.2 * Math.Max(b, h) * Math.Pow(Math.Min(b, h), 3)) { Bounds = new SectionBounds(-b / 2, b / 2, -h / 2, h / 2) };
        RibbedSlabRow Row(double off, double mesh)
        {
            var m = new StructuralModel();
            double[] xs = [0, 5, 10];
            for (var i = 0; i < 6; i++)
                Column(m, i + 1, xs[i % 3], i / 3 * 7 + (i == 1 ? off : 0));
            void Beam(int id, int a, int b, Section s) => m.AddMember(new Member(id, m.GetNode(a), m.GetNode(b), s, C40)
                { OffsetAtStart = new(0, a == 2 ? -off : 0, 0), OffsetAtEnd = new(0, b == 2 ? -off : 0, 0), Design = new MemberDesign { Role = MemberRole.Beam } });
            foreach (var (id, a) in new[] { (11, 1), (12, 2), (13, 4), (14, 5) })
                Beam(id, a, a + 1, Rect(1.6, 0.6));
            Beam(15, 1, 4, Rect(0.25, 0.6));
            Beam(16, 3, 6, Rect(0.25, 0.6));
            m.SetPlate(new Plate(1, [new(0, 0, 0), new(10, 0, 0), new(10, 7, 0), new(0, 7, 0)], 0.3, C40, mesh)
            {
                LocalAxisX = new Vector3(1, 0, 0), Hinged = true,
                System = new SlabSystem(SlabType.Ribbed) { TwoWay = true, RibSpacing = 0.8, RibWidth = 0.125, TotalHeight = 0.3, Topping = 0.05 },
            });
            Assert.Equal(off > 0, Reacao.Editor.Session.SafetyFixes.All.Single(f => f.Pr == 1704).Applies(m)); // aviso ao abrir
            return Assert.Single(SlabChecks.Ribbed(m, Solve(m, 3)));
        }

        foreach (var mesh in new[] { 0.8, 0.4 })
        {
            var (on, off) = (Row(0, mesh), Row(0.13, mesh));
            Assert.InRange(Math.Abs(off.MdNegative), 0, Math.Abs(on.MdNegative) + 3);
            Assert.InRange(off.MdPositive / on.MdPositive, 0.97, 1.03);
            Assert.InRange(off.ShearUtilization / on.ShearUtilization, 0.95, 1.05);
            Assert.InRange(off.Service!.DeflectionLimit / on.Service!.DeflectionLimit, 0.95, 1.05); // o vão entre as vigas segue o eixo delas
        }
    }

    [Fact]
    public void A_column_beside_a_narrow_beam_does_not_pry_the_slab()
    {
        // Comparação com o Eberick (31/12): pilar encostado na viga de borda de 20 cm, com o nó 18 cm fora do eixo dela. A laje presa
        // ao pilar e à viga reprovava na cortante (1,81 de aproveitamento, contra 0,82 com o pilar no eixo).
        RibbedSlabRow Row(double off)
        {
            var m = new StructuralModel();
            for (var i = 0; i < 4; i++)
                Column(m, i + 1, i % 2 * 5, i / 2 * 9 + (i == 1 ? off : 0));
            var narrow = new Section("20x50", 0.1, 0.2 * 0.125 / 12, 0.5 * 0.008 / 12, 0.001) { Bounds = new SectionBounds(-0.1, 0.1, -0.25, 0.25) };
            foreach (var (id, a, b) in new[] { (11, 1, 2), (12, 2, 4), (13, 3, 4), (14, 1, 3) })
                m.AddMember(new Member(id, m.GetNode(a), m.GetNode(b), narrow, C40) { OffsetAtEnd = new(0, id == 11 ? -off : 0, 0), Design = new MemberDesign { Role = MemberRole.Beam } });
            m.SetPlate(new Plate(1, [new(0, 0, 0), new(5, 0, 0), new(5, 9, 0), new(0, 9, 0)], 0.35, C40, 0.75)
            {
                LocalAxisX = new Vector3(1, 0, 0), Hinged = true,
                System = new SlabSystem(SlabType.Ribbed) { TwoWay = true, RibSpacing = 0.8, RibWidth = 0.125, TotalHeight = 0.35, Topping = 0.05 },
            });
            Assert.Equal(off > 0, Reacao.Editor.Session.SafetyFixes.All.Single(f => f.Pr == 1723).Applies(m)); // aviso ao abrir
            return Assert.Single(SlabChecks.Ribbed(m, Solve(m, 8)));
        }

        Assert.InRange(Row(0.18).ShearUtilization / Row(0).ShearUtilization, 0.95, 1.05);
    }

    [Fact]
    public void Rib_hogging_over_a_column_is_the_one_of_a_rib_and_not_the_peak_of_the_mesh()
    {
        // Nervurada direto no pilar, sem maciço: o momento de uma casca sobre o nó cresce sem limite com a malha; o da nervura é a
        // média no entre-eixo dela (0,8 m).
        double M(double mesh) => Slab(2, 8, 0.35, 4, p => Ribbed(2, 8, 1.2)(p) with { Regions = null }, mesh) is var (model, set) ? SlabChecks.Ribbed(model, set).Single().MdNegative : 0;
        Assert.InRange(M(0.25) / M(0.5), 0.9, 1.15);
    }

    [Fact]
    public void Shear_of_the_solid_region_over_a_band_beam_is_read_at_the_face_of_the_beam()
    {
        // Duas vigas-faixa de 2,0 × 0,6 m a 7,5 m, maciço até 1,3 m do eixo. Dentro da largura da viga a cortante é dela: lida ali,
        // ao lado do pilar, a do maciço crescia com a malha (num prédio, 139, 182 e 243 kN/m com 0,75, 0,50 e 0,25 m).
        RibbedSlabRow Row(double mesh)
        {
            var m = new StructuralModel();
            for (var i = 0; i < 4; i++)
                Column(m, i + 1, i / 2 * 7.5, i % 2 * 9);
            var band = new Section("200x60", 1.2, 2 * 0.216 / 12, 0.6 * 8 / 12, 0.1168) { Bounds = new SectionBounds(-1, 1, -0.3, 0.3) };
            m.AddMember(new Member(11, m.GetNode(1), m.GetNode(2), band, C40) { Design = new MemberDesign { Role = MemberRole.Beam } });
            m.AddMember(new Member(12, m.GetNode(3), m.GetNode(4), band, C40) { Design = new MemberDesign { Role = MemberRole.Beam } });
            SlabRegion Solid(double x0, double x1) => new(SlabRegionKind.Solid, [new(x0, 0, 0), new(x1, 0, 0), new(x1, 9, 0), new(x0, 9, 0)]) { Thickness = 0.35 };
            m.SetPlate(new Plate(1, [new(0, 0, 0), new(7.5, 0, 0), new(7.5, 9, 0), new(0, 9, 0)], 0.35, C40, mesh)
            {
                LocalAxisX = new Vector3(1, 0, 0),
                System = new SlabSystem(SlabType.Ribbed) { TwoWay = true, RibSpacing = 0.8, RibWidth = 0.125, TotalHeight = 0.35, Topping = 0.05 },
                Regions = [Solid(0, 1.3), Solid(6.2, 7.5)],
            });
            return Assert.Single(SlabChecks.Ribbed(m, Solve(m, 8)));
        }

        // Equilíbrio: a laje leva a cada viga a carga até a face, 1,4·(pp + 8)·(7,5/2 − 1). Antes, 109 e 127 kN/m com 0,5 e 0,2 m.
        var average = 1.4 * (0.35 * 25 + 8) * (7.5 / 2 - 1);
        foreach (var mesh in new[] { 0.5, 0.2 })
            Assert.InRange(Row(mesh).SolidVd / average, 0.85, 1.15);
        Assert.InRange(Row(0.75).SolidVd / average, 0.85, 1.5); // nenhuma casca do maciço com o centro fora da viga: vale a última
    }

    [Fact]
    public void Negative_moment_inside_a_band_beam_does_not_turn_positive_at_its_face()
    {
        // Duas faixas contínuas de 2 m sobre três pilares cada. Na casca de dentro da viga, ao lado do pilar, a cortante é um pico:
        // levada com ela até a face, o negativo passava de zero e armava a face de baixo do maciço. O positivo dali não passa do
        // maior momento positivo das cascas do maciço.
        var m = new StructuralModel();
        for (var i = 0; i < 9; i++)
            Column(m, i + 1, i / 3 * 7.5, i % 3 * 7.5);
        var band = new Section("200x35", 0.7, 2 * 0.35 * 0.35 * 0.35 / 12, 0.35 * 8 / 12, 0.025) { Bounds = new SectionBounds(-1, 1, -0.175, 0.175) };
        for (var i = 0; i < 9; i++)
            if (i % 3 < 2)
                m.AddMember(new Member(11 + i, m.GetNode(i + 1), m.GetNode(i + 2), band, C40) { Design = new MemberDesign { Role = MemberRole.Beam } });
        SlabRegion Solid(double x0, double x1) => new(SlabRegionKind.Solid, [new(x0, 0, 0), new(x1, 0, 0), new(x1, 15, 0), new(x0, 15, 0)]) { Thickness = 0.35 };
        m.SetPlate(new Plate(1, [new(0, 0, 0), new(15, 0, 0), new(15, 15, 0), new(0, 15, 0)], 0.35, C40, 0.5)
        {
            LocalAxisX = new Vector3(1, 0, 0),
            System = new SlabSystem(SlabType.Ribbed) { TwoWay = true, RibSpacing = 0.8, RibWidth = 0.125, TotalHeight = 0.35, Topping = 0.05 },
            Regions = [Solid(0, 1.3), Solid(6.2, 8.8), Solid(13.7, 15)],
        });
        var set = Solve(m, 8);
        var solid = AnalysisRunner.SolidShellsOf(set.Plumb!)![1];
        var state = set.States.Single(x => x.Name == "ELU").State!;
        var positive = solid.Select(id => state.Shell(id)).Max(f => Math.Max(f.Mx, f.My) + Math.Abs(f.Mxy));
        var row = Assert.Single(SlabChecks.Ribbed(m, set));
        Assert.InRange(row.SolidAsBottom, 1e-5, positive / (0.9 * 0.3 * 500e3 / 1.15)); // antes, 13,1 cm²/m contra 8,1 deste limite
    }

    [Fact]
    public void Top_steel_at_a_reentrant_corner_follows_the_design_strip_and_not_the_mesh()
    {
        // Laje em L de 6 m sem viga no prolongamento dos lados do canto, 10 kN/m², apoiada no contorno. O momento no canto é singular:
        // o da casca ia de 8,6 (malha de 1 m) a 35,4 kN·m/m (0,125 m). A média do primeiro metro, levada à linha, dá de 14,5 a 14,9
        // com malha de 0,0625 m; o momento sem a torção confere com uma placa de Kirchhoff à parte (elemento de Bogner, Fox e Schmit).
        foreach (var mesh in new[] { 2, 1, 0.5, 0.25, 0.125 })
        {
            var m = LShape(mesh, null);
            Assert.InRange(-SlabChecks.Flexure(m, Solve(m, 0)).Single().MdTopX, 14.5, 17);
        }
    }

    [Fact]
    public void Ribs_at_a_reentrant_corner_are_read_at_the_line_of_the_corner()
    {
        // A mesma laje, nervurada nas duas direções. Sem a faixa e sem o refino da malha no canto, o negativo da nervura ficava no
        // centro da casca, e com malha de 1 m saía 43 % abaixo do da malha de 0,25 m.
        double M(double mesh)
        {
            var m = LShape(mesh, new SlabSystem(SlabType.Ribbed) { TwoWay = true, RibSpacing = 0.5, RibWidth = 0.1, TotalHeight = 0.25, Topping = 0.05 });
            return Assert.Single(SlabChecks.Ribbed(m, Solve(m, 0))).MdNegative;
        }

        var fine = M(0.25);
        foreach (var mesh in new[] { 2, 1, 0.5 })
            Assert.InRange(M(mesh) / fine, 0.85, 1.05);
    }

    [Fact]
    public void A_fine_mesh_inside_a_column_with_beams_does_not_govern_the_slab()
    {
        // Laje de 17 cm com um canto cortado (malha de triângulos, com anéis até 12,5 cm em volta do pilar), vigas de 12 × 35 e
        // pilares de 50 × 50. As cascas de dentro do pilar leem o pico do nó, que cresce com a malha e reprovava a laje.
        (SlabFlexureRow, SlabServiceRow) Row(double mesh)
        {
            var m = new StructuralModel();
            Vector3[] outline = [new(0, 0, 0), new(5, 0, 0), new(6, 1, 0), new(6, 6, 0), new(0, 6, 0)];
            foreach (var (p, i) in outline.Select((p, i) => (p, i)))
                Column(m, i + 1, p.X, p.Y, 0.5);
            var beam = new Section("12x35", 0.042, 0.12 * 0.35 * 0.35 * 0.35 / 12, 0.35 * 0.12 * 0.12 * 0.12 / 12, 1.6e-4) { Bounds = new SectionBounds(-0.06, 0.06, -0.175, 0.175) };
            for (var i = 1; i <= outline.Length; i++)
                m.AddMember(new Member(10 + i, m.GetNode(i), m.GetNode(i % outline.Length + 1), beam, C40) { Design = new MemberDesign { Role = MemberRole.Beam } });
            m.SetPlate(new Plate(1, outline, 0.17, C40, mesh) { LocalAxisX = new Vector3(1, 0, 0) });
            var set = Solve(m, 5);
            return (Assert.Single(SlabChecks.Flexure(m, set)), Assert.Single(SlabChecks.Serviceability(m, set)));
        }

        // Antes: 81 kN·m/m e cortante de 1,02 com malha de 0,5 m, e 1,08 com 0,25 m. Com 0,125 m, o momento converge em 44.
        foreach (var (r, service) in new[] { 1, 0.5, 0.25 }.Select(Row))
        {
            Assert.InRange(-r.MdTopX, 40, 53);
            Assert.InRange(r.ShearUtilization, 0.5, 0.9);
            // A fissura lê o momento no mesmo lugar: a frequente (4,25 + 0,6·5) sobre a última (1,4·9,25).
            var ultimate = new[] { r.MdBottomX, r.MdBottomY, -r.MdTopX, -r.MdTopY }.Max();
            Assert.InRange(service.MaFrequent / ultimate, 0.01, 7.25 / 12.95 * 1.02);
        }
    }

    [Fact]
    public void Thick_bars_are_designed_with_their_own_effective_depth()
    {
        // NBR 6118:2023, 17.2.2: a altura útil vai ao centro da barra. A conta é com φ10; adotada uma mais grossa, a área tem de servir para a dela.
        var (model, set) = Slab(2, 6, 0.28, 14);
        var r = Assert.Single(SlabChecks.Flexure(model, set));
        var (bx, by, tx, ty) = ConcreteMemberDesigner.SlabLayers(model, 1, (r.AsBottomX, r.AsBottomY, r.AsTopX, r.AsTopY));
        Assert.True(Math.Max(tx!.Diameter, ty!.Diameter) >= 0.016, $"{r}");
        var cover = r.Thickness - r.D - 0.005;
        void Covers(double md, double d, SlabLayer layer) => Assert.True(
            layer.AreaPerMeter >= RectangularBeamFlexure.Design(1, r.Thickness, d, r.Thickness - d, Math.Abs(md), new ConcreteDesignParameters(40)).AsRequired - 1e-9);
        Covers(r.MdBottomX, r.Thickness - cover - bx!.Diameter / 2, bx);
        Covers(r.MdBottomY, r.Thickness - cover - bx.Diameter - by!.Diameter / 2, by);
        Covers(r.MdTopX, r.Thickness - cover - tx.Diameter / 2, tx);
        Covers(r.MdTopY, r.Thickness - cover - tx.Diameter - ty.Diameter / 2, ty);
    }

    // 3 × 3 pilares de 50 × 50 a cada 6 m com vigas b × h nos eixos; sem vigas com b = 0. A metade direita pode ter outra espessura.
    private static (StructuralModel Model, ResultSet Set) Framed(double b, double h, double slab, double live = 10, double mesh = 0.2, double? right = null)
    {
        var m = new StructuralModel();
        for (var i = 0; i < 9; i++)
            Column(m, i + 1, i % 3 * 6, i / 3 * 6);
        var id = 200;
        for (var i = 0; i < 9 && b > 0; i++)
            foreach (var to in new[] { i % 3 < 2 ? i + 1 : -1, i < 6 ? i + 3 : -1 }.Where(x => x > 0))
                m.AddMember(new Member(++id, m.GetNode(i + 1), m.GetNode(to + 1), Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(b, h)), C40)
                    { Design = new MemberDesign { Role = MemberRole.Beam } });
        for (var i = 0; i < 2; i++)
            m.SetPlate(new Plate(i + 1, [new(6 * i, 0, 0), new(6 * i + 6, 0, 0), new(6 * i + 6, 12, 0), new(6 * i, 12, 0)], i == 1 && right is { } t ? t : slab, C40, mesh) { LocalAxisX = new Vector3(1, 0, 0) });
        return (m, Solve(m, live));
    }

    private static List<PunchingRow> Center((StructuralModel Model, ResultSet Set) x)
    {
        var node = x.Model.Nodes.Single(n => n is { X: 6, Y: 6, Z: 0 });
        var columns = x.Model.Members.Where(c => (c.Start == node || c.End == node) && c.Design?.Role != MemberRole.Beam).Select(c => c.Id).ToHashSet();
        return SlabChecks.PunchingChecks(x.Model, x.Set).Where(r => columns.Contains(r.Column)).ToList();
    }

    // NBR 6118:2023, 19.5.2.1: com vigas sem rigidez, a força das cascas em C' volta a ser a do pilar menos a carga dentro do contorno.
    [Fact]
    public void Punching_between_weak_beams_is_the_flat_slab_one()
    {
        var flat = Assert.Single(Center(Framed(0, 0, 0.25)));
        var weak = Assert.Single(Center(Framed(0.02, 0.02, 0.25)));
        Assert.Equal((PunchingCase.Plain, PunchingCase.Framed), (flat.Case, weak.Case));
        Assert.InRange(weak.Result.TauSdC1 / flat.Result.TauSdC1, 0.88, 1.03);
        Assert.Equal(flat.Result.TauRd1, weak.Result.TauRd1, 0.05 * flat.Result.TauRd1);
    }

    // Equilíbrio vertical do que fica dentro de C': o pilar recebe a laje e as vigas ali, mais a carga de dentro. A malha não muda a resposta.
    [Theory]
    [InlineData(0.5)]
    [InlineData(0.125)]
    public void Punching_between_narrow_beams_follows_equilibrium(double mesh)
    {
        var x = Framed(0.2, 0.5, 0.25, mesh: mesh);
        var r = Assert.Single(Center(x));
        Assert.Equal(PunchingCase.Framed, r.Case);
        var fine = mesh < 0.2 ? r : Assert.Single(Center(Framed(0.2, 0.5, 0.25, mesh: 0.125)));
        Assert.InRange(r.Utilization / fine.Utilization, 0.95, 1.3); // malha grossa, a favor da segurança
        if (mesh > 0.2)
            return;
        var forces = new ResultDesignForces(x.Set);
        var node = x.Model.Nodes.Single(n => n is { X: 6, Y: 6, Z: 0 });
        var at = x.Model.Members.Where(m => m.Start == node || m.End == node).ToList();
        var column = at.Single(m => m.Id == r.Column);
        var reach = 2 * (SlabChecks.Flexure(x.Model, x.Set)[0].D - 0.005);
        double Beam(Member m) => Math.Abs(forces.ForcesAt(m.Id, r.Combination, m.Start == node ? 0.25 + reach : m.Length - 0.25 - reach)!.Vz);
        var slab = Math.Abs(forces.ForcesAt(column.Id, r.Combination, column.End == node ? column.Length : 0)!.N) - at.Where(m => m != column).Sum(Beam);
        var perimeter = 2.0 + 2 * Math.PI * reach;
        // Nas quatro vigas, a faixa de 20 cm da laje sobre elas leva menos que o resto.
        Assert.InRange(r.Fsd / slab, 0.6, 1);
        Assert.InRange(r.Fsd / (perimeter - 0.8) / (slab / perimeter), 0.75, 1.15);
    }

    [Fact]
    public void Deep_beams_relieve_the_thin_slab_and_each_thickness_has_its_own_contour()
    {
        Assert.InRange(Assert.Single(Center(Framed(0.2, 0.8, 0.12, 5))).Utilization, 0, 0.5);
        var two = Center(Framed(0.2, 0.5, 0.25, right: 0.12));
        Assert.Equal(2, two.Count);
        // A força da laje grossa não vai para o contorno da fina.
        Assert.All(two, r => Assert.InRange(r.Utilization, 0, 1));
    }

    [Theory]
    [InlineData(0.75, 16, true)]
    [InlineData(0.75, 2, false)] // cortante baixa: a malha não muda a resposta
    [InlineData(0.2, 16, false)]
    public void A_coarse_mesh_beside_a_column_with_beams_leaves_the_slab_pending(double mesh, double live, bool pending)
    {
        var m = new StructuralModel();
        for (var i = 0; i < 9; i++)
            Column(m, i + 1, i % 3 * 6, i / 3 * 6);
        var beam = new Section("20x50", 0.1, 0.2 * 0.125 / 12, 0.5 * 0.008 / 12, 0.001) { Bounds = new SectionBounds(-0.1, 0.1, -0.25, 0.25) };
        var id = 200;
        for (var i = 0; i < 9; i++)
            foreach (var to in new[] { i % 3 < 2 ? i + 1 : -1, i < 6 ? i + 3 : -1 }.Where(x => x > 0))
                m.AddMember(new Member(++id, m.GetNode(i + 1), m.GetNode(to + 1), beam, C40) { Design = new MemberDesign { Role = MemberRole.Beam } });
        m.SetPlate(new Plate(1, [new(0, 0, 0), new(12, 0, 0), new(12, 12, 0), new(0, 12, 0)], 0.25, C40, mesh) { LocalAxisX = new Vector3(1, 0, 0) });
        var r = Assert.Single(SlabChecks.Flexure(m, Solve(m, live)));
        Assert.True(r.MeshOk, $"{r.Error} {r.ShearUtilization}");
        Assert.True(pending == r.Pending.Any(p => p.Code == "LAJE_MALHA_GROSSA"), $"{r.ShearUtilization}");
    }

    private static StructuralModel LShape(double mesh, SlabSystem? system)
    {
        var m = new StructuralModel();
        Vector3[] outline = [new(0, 0, 0), new(6, 0, 0), new(6, 3, 0), new(3, 3, 0), new(3, 6, 0), new(0, 6, 0)];
        // Com Solve (só o peso próprio, 1,4): densidade que dá 10 kN/m² de cálculo.
        var concrete = new Material("C30", 27e6, system is null ? 10 / 1.4 / 0.12 : 25, 27e6 / 2.4) { Kind = MaterialKind.CastInPlaceConcrete };
        m.SetPlate(new Plate(1, outline, system?.TotalHeight ?? 0.12, concrete, mesh) { LocalAxisX = new Vector3(1, 0, 0), System = system });
        // Vigas muito rígidas e sem torção no contorno, apoiadas nos cantos: a linha de apoio não depende da malha.
        var edge = new Section("apoio", 1, 10, 10, 1e-6) { Bounds = new SectionBounds(-1e-3, 1e-3, -1e-3, 1e-3) };
        foreach (var (p, i) in outline.Select((p, i) => (p, i)))
            m.AddSupport(new Support(m.AddNode(i + 1, p.X, p.Y, 0), [true, true, true, false, false, false]));
        for (var i = 1; i <= outline.Length; i++)
            m.AddMember(new Member(100 + i, m.GetNode(i), m.GetNode(i % outline.Length + 1), edge, new Material("rígido", 200e6, 0, 80e6)));
        return m;
    }

    private static void Column(StructuralModel m, int id, double x, double y, double side = C)
    {
        var (top, foot) = (m.AddNode(id, x, y, 0), m.AddNode(100 + id, x, y, -3));
        m.AddSupport(Support.Fixed(foot));
        m.AddMember(new Member(100 + id, foot, top, new Section($"Ret {side * 100:0}x{side * 100:0}", side * side, side * side * side * side / 12, side * side * side * side / 12, 0.14 * side * side * side * side) { Bounds = new SectionBounds(-side / 2, side / 2, -side / 2, side / 2) }, C40)
            { Design = new MemberDesign { Role = MemberRole.Column } });
    }

    private static ResultSet Solve(StructuralModel m, double live)
    {
        var (g, q) = (new LoadCase("G", includeSelfWeight: true), new LoadCase("Q"));
        q.Add(new PlatePressure(1, -live));
        m.AddLoadCase(g);
        m.AddLoadCase(q);
        m.AddCombination("ELU", (g, 1.4), (q, 1.4));
        m.AddCombination(new LoadCombination("CQP", [(g, 1.0), (q, 0.4)]) { Kind = CombinationKind.ServiceQuasiPermanent });
        m.AddCombination(new LoadCombination("CF", [(g, 1.0), (q, 0.6)]) { Kind = CombinationKind.ServiceFrequent });
        return AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);
    }
}
