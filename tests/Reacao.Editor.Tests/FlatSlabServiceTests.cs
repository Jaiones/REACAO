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
}
