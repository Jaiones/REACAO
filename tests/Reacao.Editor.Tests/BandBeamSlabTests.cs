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

    // Com mais carga, o concreto só não basta e entram os estribos da faixa que cruzam o contorno (19.5.3.3); com estribo gravado fraco, nem eles.
    [Fact]
    public void The_stirrups_of_the_band_beam_count_as_punching_steel_up_to_a_limit()
    {
        PunchingRow Center(double q, StirrupSet? stirrups = null)
        {
            var m = Grid(1.6, 0.6, q);
            if (stirrups is not null)
                m.Reinforcements = [.. m.Members.Where(b => b.Design!.Role == MemberRole.Beam).Select(b => new MemberReinforcement(b.Id) { Stirrups = stirrups })];
            return SlabChecks.PunchingChecks(m, Run(m)).Single(r => r.Column == 5);
        }

        var (bare, tied, over) = (Center(8), Center(16), Center(36, new StirrupSet(0.0063, 0.25, 4)));
        Assert.Equal((PunchingCase.BandTied, true), (tied.Case, tied.Ok));
        Assert.True(tied.Result.TauSdC1 > bare.Result.TauRd1 && tied.Result.TauRd1 > tied.Result.TauSdC1);
        Assert.False(over.Ok);
        Assert.Contains("viga-faixa", over.Error);
        Assert.Null(over.Studs);
    }

    // Viga que não passa do pilar mais que d/2 de cada lado: quem governa é a cortante dela; a punção fica só na laje entre as vigas, com a cortante das cascas.
    [Theory]
    [InlineData(0.3)]
    [InlineData(0.9)]
    public void Under_an_ordinary_beam_only_the_slab_between_the_beams_is_checked(double width)
    {
        var m = Grid(width, 0.6);
        var rows = SlabChecks.PunchingChecks(m, Run(m));
        Assert.Equal(9, rows.Select(r => r.Column).Distinct().Count());
        Assert.All(rows, r => Assert.Equal((PunchingCase.Framed, true), (r.Case, r.Ok)));
        Assert.Equal([1, 2, 3, 4], SlabChecks.SlabsAtFramedColumns(m).Order());
        Assert.Empty(SlabChecks.SlabsAtFramedColumns(Grid(1.6, 0.6)));
        Assert.Empty(SlabChecks.ColumnsUnderBands(m));
        Assert.Equal(9, SlabChecks.ColumnsUnderBands(Grid(1.6, 0.6)).Count());
    }

    // Conferido à mão: entre-eixo 80, nervura 12 e mesa de 8 cm em C40, com ℓ0 = 0,68 m, d = 4 cm e q = 1,4·(2 + 8) = 14 kN/m². Força de 10 kN em 5 × 5 cm
    // (c = 2,82 cm): 14·[1,2·ln(2·68/(π·2,82)) + 1]/(4π) = 4,77 kN·m/m (Timoshenko e Woinowsky-Krieger, Theory of Plates and Shells, 2ª ed., art. 35),
    // mais 14·0,68²/12 = 0,54; no contorno a 2d, u = 0,703 m, 498 kPa contra 0,13·2·(0,825·40)^(1/3) = 834 kPa (NBR 6118:2023, 19.5.3.2).
    [Fact]
    public void The_flange_under_a_point_force_matches_the_hand_calculation()
    {
        (RibFlange? Flange, RibFlange? Other, bool Pending) At(double x, double y, double force, double moment = 0, double? second = null)
        {
            var m = Grid(0.3, 0.6);
            var live = m.LoadCases.First(c => c.Name == "Q");
            live.Add(new NodalLoad(m.AddNode(900, x, y, 0), Fz: -force, Mx: moment));
            if (second is { } at)
                live.Add(new NodalLoad(m.AddNode(901, x + at, y, 0), Fz: -force));
            var rows = SlabChecks.Ribbed(m, Run(m));
            return (rows[0].Flange, rows[1].Flange, rows[0].Pending.Any(p => p.Code == "MESA_CARGA_CONCENTRADA"));
        }

        var one = At(3.6, 3.6, 10);
        Assert.False(one.Pending);
        var flange = one.Flange!.Value;
        Assert.Equal(5.305, flange.Md, 0.01);
        Assert.Equal(3.30e-4, flange.As, 0.03e-4);
        Assert.Equal(14, flange.Point, 6);
        Assert.Equal(498.0 / 834, flange.Punching, 0.01);
        Assert.True(flange.Ok);
        Assert.Equal((0.54, 0), (Math.Round(one.Other!.Value.Md, 2), one.Other.Value.Point));
        // Outra força a 30 cm: manda a borda na nervura, 14·(1 + 0,837)/π = 8,19 kN·m/m, com cos²φ = 0,68²/(0,68² + 0,30²) = 0,837 (art. 51); fora do contorno da primeira, não fura junto.
        var two = At(3.6, 3.6, 10, second: 0.3).Flange!.Value;
        Assert.Equal(0.54 + 8.19, two.Md, 0.01);
        Assert.Equal(14, two.Point, 6);
        Assert.Equal(28, At(3.6, 3.6, 10, second: 0.1).Flange!.Value.Point, 6);
        Assert.False(At(3.6, 3.6, 30).Flange!.Value.Ok);
        Assert.True(At(3.6, 3.6, 10, moment: 1).Pending);
        Assert.Equal(0, At(0.4, 3.6, 30).Flange!.Value.Point); // na região maciça
    }

    // Faixa infinita de bordas engastadas com força no meio do vão: 0,168·P na borda (Timoshenko, Tabela 37, b/a = ∞); o coeficiente adotado cobre a força em qualquer posição.
    [Theory]
    [InlineData(0.4)]
    [InlineData(0.9)]
    public void The_point_force_coefficients_cover_the_clamped_strip(double span)
    {
        var (field, support) = ConcreteMemberDesigner.FlangePointMoment(span);
        Assert.InRange(support, 0.168, 1 / Math.PI + 1e-9);
        Assert.InRange(field, 0.28, 0.38);
        Assert.True(ConcreteMemberDesigner.FlangePointMoment(span, 2 * span).Field < 0.1 * field);
    }

    // Parede de 5 kN/m: 4·7·0,68/27 = 0,705 kN·m/m a mais, na pior posição (viga engastada com a força a ℓ0/3), e cortante de 14·0,34 + 7 = 11,8 kN/m contra 39,3 (19.4.1, com a armadura mínima de 17.3.5.2.1, 2,36 cm²/m). Paredes em cruz somam; dois trechos seguidos da mesma parede, não.
    [Fact]
    public void The_flange_under_a_wall_matches_the_hand_calculation()
    {
        RibFlange Wall(double y, bool cross = false, bool split = false)
        {
            var m = Grid(0.3, 0.6);
            var live = m.LoadCases.First(c => c.Name == "Q");
            live.Add(new PlateLineLoad(1, new(1.5, y, 0), new(split ? 3.6 : 6, y, 0), -5));
            if (split)
                live.Add(new PlateLineLoad(1, new(3.6, y, 0), new(6, y, 0), -5));
            if (cross)
                live.Add(new PlateLineLoad(1, new(3.6, 1.5, 0), new(3.6, 6, 0), -5));
            return ConcreteMemberDesigner.RibbedFlange(m, m.Plates.First())!.Value;
        }

        var wall = Wall(3.6);
        Assert.Equal(0.5395 + 0.705, wall.Md, 0.002);
        Assert.Equal(wall.Md, Wall(3.6, split: true).Md, 1e-9);
        Assert.Equal(11.76 / 39.3, wall.Shear, 0.002);
        Assert.Equal(0.5395 + 2 * 0.705, Wall(3.6, cross: true).Md, 0.02);
        Assert.Equal(0.5395, Wall(0.1).Md, 0.002); // em cima da viga de borda
    }

    // O passo do estribo da ponta vai até o contorno C' da punção: 25 cm de meio pilar mais 2d.
    [Fact]
    public void The_end_stirrups_of_a_band_beam_reach_the_punching_contour()
    {
        ConcreteBeamDetail Detail(double width)
        {
            var m = Grid(width, 0.6, q: 16);
            return ConcreteMemberDesigner.SavedBeamDetail(m, 10, new ResultDesignForces(Run(m)))!;
        }

        var band = Detail(1.6);
        var d = band.Height - band.Cover - 0.0063 - 0.010;
        Assert.Equal(0.25 + 2 * d, band.HungZone.Start, 1e-9);
        Assert.Equal(0, Detail(0.5).HungZone.Start, 1e-9);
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

    // Faixa de 0,66 × 14 m em balanço: as vigas das pontas curtas não mudam a direção em que ela trabalha (ℓ = 2 × o balanço, Tabela 13.3). A viga de 14 m
    // desce 30 mm e a ponta do balanço quase nada além dela: o limite é o do vão dos dois, √(1,32² + 14²)/250, e não o de 5,3 mm do balanço. Com carga que
    // gira a viga, o balanço sozinho passa dos 5,3 mm e segue no limite dele.
    [Theory]
    [InlineData(0.66, true, 0.0562484)]
    [InlineData(0.66, false, 0.0562484)]
    [InlineData(0.66, true, 2 * 0.66 / 250, 30)]
    [InlineData(4.0, true, null)] // mais que um quarto da distância entre as vigas: apoiada em três lados
    public void The_cantilever_strip_keeps_its_limit_with_beams_on_the_short_ends(double overhang, bool ends, double? limit, double live = 0)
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
        dead.Add(new PlatePressure(2, -live));
        m.AddLoadCase(dead);
        foreach (var (name, kind) in new[] { ("ELU", CombinationKind.UltimateNormal), ("QP", CombinationKind.ServiceQuasiPermanent), ("FREQ", CombinationKind.ServiceFrequent) })
            m.AddCombination(new LoadCombination(name, [(dead, kind == CombinationKind.UltimateNormal ? 1.4 : 1)]) { Kind = kind });
        Assert.Equal(overhang < 1, SlabChecks.Overhangs(m, m.Plates.Single(p => p.Id == 1)).Count > 0); // γn da Tabela 13.2, também com as vigas nas pontas curtas
        var row = SlabChecks.Serviceability(m, Run(m)).Single(r => r.Plate == 1);
        if (limit is { } expected)
        {
            Assert.Equal(expected, row.DeflectionLimit, 1e-6);
            Assert.Equal(live == 0, row.DeflectionOk);
            Assert.Null(row.SlabLimit);
        }
        else
            Assert.NotEqual(2 * overhang / 250, row.DeflectionLimit, 1e-6);
    }
}
