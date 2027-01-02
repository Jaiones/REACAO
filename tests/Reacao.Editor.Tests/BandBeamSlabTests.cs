using Reacao.Catalogs;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Concrete;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

// Nervurada em duas direções de 2 × 2 vãos sobre vigas e pilares: a punção sob a viga-faixa, a força na mesa e o pano todo maciço.
public sealed class BandBeamSlabTests
{
    private const double L = 7.5;

    private static StructuralModel Grid(double width, double height, double q = 8, bool flooded = false, double column = 0.5)
    {
        var m = new StructuralModel();
        var concrete = Reacao.Catalogs.Materials.Concrete.FromFck(40).ToCoreMaterial();
        var (beam, square) = (new RectangleSection(width, height).ToCoreSection(), new RectangleSection(column, column).ToCoreSection());
        var (id, top) = (0, new Node[3, 3]);
        for (var i = 0; i < 3; i++)
            for (var j = 0; j < 3; j++)
            {
                var foot = m.AddNode(100 + 3 * i + j, i * L, j * L, -3);
                top[i, j] = m.AddNode(1 + 3 * i + j, i * L, j * L, 0);
                m.AddSupport(Support.Fixed(foot));
                m.AddMember(new Member(++id, foot, top[i, j], square, concrete) { Design = new MemberDesign { Role = MemberRole.Column } });
            }

        void Beam(Node a, Node b) => m.AddMember(new Member(++id, a, b, beam, concrete) { Design = new MemberDesign { Role = MemberRole.Beam } });
        for (var i = 0; i < 3; i++)
            for (var j = 0; j < 2; j++)
            {
                Beam(top[i, j], top[i, j + 1]);
                Beam(top[j, i], top[j + 1, i]);
            }

        var (live, w) = (new LoadCase("Q") { Nature = LoadNature.Variable }, width / 2 + 0.5);
        for (var i = 0; i < 2; i++)
            for (var j = 0; j < 2; j++)
            {
                var (x, y, plate) = (i * L, j * L, 1 + 2 * i + j);
                SlabRegion Solid(double x0, double y0, double x1, double y1) => new(SlabRegionKind.Solid, [new(x0, y0, 0), new(x1, y0, 0), new(x1, y1, 0), new(x0, y1, 0)]) { Thickness = 0.38 };
                m.SetPlate(new Plate(plate, [new(x, y, 0), new(x + L, y, 0), new(x + L, y + L, 0), new(x, y + L, 0)], 0.38, concrete, 0.5)
                {
                    LocalAxisX = new Vector3(1, 0, 0),
                    System = new SlabSystem(SlabType.Ribbed) { TwoWay = true, RibSpacing = 0.8, RibWidth = 0.12, TotalHeight = 0.38, Topping = 0.08 },
                    Regions = flooded && plate == 1 ? [Solid(x, y, x + L, y + L)]
                        : [Solid(x, y, x + w, y + L), Solid(x + L - w, y, x + L, y + L), Solid(x, y, x + L, y + w), Solid(x, y + L - w, x + L, y + L)],
                });
                live.Add(new PlatePressure(plate, -q));
            }

        var dead = new LoadCase("PP", true) { Nature = LoadNature.Permanent };
        m.AddLoadCase(dead);
        m.AddLoadCase(live);
        m.AddCombination(new LoadCombination("ELU", [(dead, 1.4), (live, 1.4)]) { Kind = CombinationKind.UltimateNormal });
        return m;
    }

    private static ResultSet Run(StructuralModel m) => AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);

    // Faixa de 160 × 60 em pilar de 50 × 50: antes não saía linha nenhuma. À mão, com d da faixa dentro da cruz das vigas e o da laje de 38 nos quatro cantos.
    [Fact]
    public void Punching_is_checked_under_a_band_beam()
    {
        var m = Grid(1.6, 0.6);
        var rows = SlabChecks.PunchingChecks(m, Run(m));
        Assert.Equal(9, rows.Count);
        var center = rows.Single(r => r.Column == 5);
        Assert.Equal((PunchingPosition.Interior, PunchingCase.Band, null), (center.Position, center.Case, center.Error));
        var cover = ConcreteCriteria.For(m, m.GetMember(10)).NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn);
        var slab = ConcreteCriteria.ForSlab(m, m.Plates.First()).NominalCover(ConcreteKind.Reinforced, CoverElement.Slab);
        var (d, thin) = (0.6 - cover - 0.0163, 0.38 - slab - 0.010);
        // Em cada canto do contorno, o arco de raio 2d com x e y além de 0,80 m fica fora das vigas.
        var r = 2 * d;
        var outside = 4 * r * (Math.Acos(0.55 / r) - Math.Asin(0.55 / r));
        var perimeter = 2.0 + 2 * Math.PI * r;
        Assert.Equal(center.Fsd / ((perimeter - outside) * d + outside * thin), center.Result.TauSdC1, 0.01 * center.Result.TauSdC1);
        Assert.Equal(center.Fsd / (2.0 * d), center.Result.TauSdC, 1e-6 * center.Result.TauSdC);
        Assert.InRange(center.Utilization, 0.5, 1);
    }

    // Com mais carga, o concreto só não basta e entram os estribos da faixa que cruzam o contorno (19.5.3.3); com mais ainda, nem eles.
    [Fact]
    public void The_stirrups_of_the_band_beam_count_as_punching_steel_up_to_a_limit()
    {
        PunchingRow Center(double q)
        {
            var m = Grid(1.6, 0.6, q);
            return SlabChecks.PunchingChecks(m, Run(m)).Single(r => r.Column == 5);
        }

        var (bare, tied, over) = (Center(8), Center(16), Center(45));
        Assert.Equal((PunchingCase.BandTied, true), (tied.Case, tied.Ok));
        Assert.True(tied.Result.TauSdC1 > bare.Result.TauRd1 && tied.Result.TauRd1 > tied.Result.TauSdC1);
        Assert.False(over.Ok);
        Assert.Contains("viga-faixa", over.Error);
        Assert.Null(over.Studs);
    }

    // Viga que não passa do pilar mais que d/2 de cada lado: quem governa é a cortante dela, e não há linha de punção.
    [Theory]
    [InlineData(0.3)]
    [InlineData(0.9)]
    public void An_ordinary_beam_has_no_punching_row(double width)
    {
        var m = Grid(width, 0.6);
        Assert.Empty(SlabChecks.PunchingChecks(m, Run(m)));
        Assert.Empty(SlabChecks.ColumnsUnderBands(m));
        Assert.Equal(9, SlabChecks.ColumnsUnderBands(Grid(1.6, 0.6)).Count());
    }

    [Fact]
    public void A_point_force_on_the_flange_of_the_ribbed_slab_is_pending()
    {
        bool Pending(double x, double y)
        {
            var m = Grid(0.3, 0.6);
            m.LoadCases.First(c => c.Name == "Q").Add(new NodalLoad(m.AddNode(900, x, y, 0), Fz: -30));
            var rows = SlabChecks.Ribbed(m, Run(m));
            Assert.All(rows.Skip(1), r => Assert.DoesNotContain(r.Pending, p => p.Code == "MESA_CARGA_CONCENTRADA"));
            return rows[0].Pending.Any(p => p.Code == "MESA_CARGA_CONCENTRADA");
        }

        Assert.True(Pending(3.6, 3.6));
        Assert.False(Pending(0.4, 3.6)); // na região maciça
    }

    [Fact]
    public void A_ribbed_slab_all_covered_by_the_solid_region_is_checked_as_solid()
    {
        var m = Grid(0.3, 0.6, flooded: true);
        var (full, usual) = SlabChecks.Ribbed(m, Run(m)) is var rows ? (rows[0], rows[1]) : default;
        Assert.Null(full.Error);
        Assert.True(full.Ok);
        Assert.Equal((0, 0), (full.MdPositive, full.MdNegative));
        Assert.Null(full.Flange);
        Assert.Null(full.AswPerS);
        Assert.InRange(full.SolidMd / usual.SolidMd, 0.7, 1.3);
        Assert.True(full.SolidAs > 0 && full.SolidAsBottom > 0);
    }

    // Faixa de 0,66 × 14 m em balanço: as vigas das pontas curtas não mudam a direção em que ela trabalha, e o limite segue ℓ = 2 × o balanço (Tabela 13.3).
    [Theory]
    [InlineData(0.66, true, 2 * 0.66 / 250)]
    [InlineData(0.66, false, 2 * 0.66 / 250)]
    [InlineData(4.0, true, null)] // mais que um quarto da distância entre as vigas: apoiada em três lados
    public void The_cantilever_strip_keeps_its_limit_with_beams_on_the_short_ends(double overhang, bool ends, double? limit)
    {
        var (m, id, node) = (new StructuralModel(), 0, 0);
        var concrete = Reacao.Catalogs.Materials.Concrete.FromFck(40).ToCoreMaterial();
        var (beam, column) = (new RectangleSection(0.3, 1.15).ToCoreSection(), new RectangleSection(0.3, 0.7).ToCoreSection());
        var length = overhang > 1 ? 7.0 : 14.0;
        Node At(double x, double y, double z) => m.Nodes.FirstOrDefault(n => Math.Abs(n.X - x) + Math.Abs(n.Y - y) + Math.Abs(n.Z - z) < 1e-9) ?? m.AddNode(++node, x, y, z);
        foreach (var (x, y) in new[] { (0.0, 0.0), (0, length), (-5, 0), (-5, length), (6, 0), (6, length) })
        {
            m.AddSupport(Support.Fixed(At(x, y, -5)));
            m.AddMember(new Member(++id, At(x, y, -5), At(x, y, 0), column, concrete) { Design = new MemberDesign { Role = MemberRole.Column } });
        }

        void Beam(double x0, double y0, double x1, double y1) => m.AddMember(new Member(++id, At(x0, y0, 0), At(x1, y1, 0), beam, concrete) { Design = new MemberDesign { Role = MemberRole.Beam } });
        Beam(0, 0, 0, length);
        Beam(6, 0, 6, length);
        Beam(0, 0, 6, 0);
        Beam(0, length, 6, length);
        if (ends)
        {
            Beam(-5, 0, 0, 0);
            Beam(-5, length, 0, length);
        }

        Plate Slab(int plate, double x0, double x1) => new(plate, [new(x0, 0, 0), new(x1, 0, 0), new(x1, length, 0), new(x0, length, 0)], 0.25, concrete, 0.33) { LocalAxisX = new Vector3(1, 0, 0) };
        m.SetPlate(Slab(1, -overhang, 0));
        m.SetPlate(Slab(2, 0, 6));
        var dead = new LoadCase("PP", true) { Nature = LoadNature.Permanent };
        m.AddLoadCase(dead);
        foreach (var (name, kind) in new[] { ("ELU", CombinationKind.UltimateNormal), ("QP", CombinationKind.ServiceQuasiPermanent), ("FREQ", CombinationKind.ServiceFrequent) })
            m.AddCombination(new LoadCombination(name, [(dead, kind == CombinationKind.UltimateNormal ? 1.4 : 1)]) { Kind = kind });
        var row = SlabChecks.Serviceability(m, Run(m)).Single(r => r.Plate == 1);
        if (limit is { } expected)
        {
            Assert.Equal(expected, row.DeflectionLimit, 9);
            Assert.Null(row.SlabLimit);
        }
        else
            Assert.NotEqual(2 * overhang / 250, row.DeflectionLimit, 1e-6);
    }
}
