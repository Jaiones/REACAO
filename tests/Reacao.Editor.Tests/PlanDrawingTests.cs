using System.Collections.Immutable;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Planta e lajes como no Eberick (pedido do João, 28/12): nomes, cargas das vigas, pilar que morre e a laje desenhada
/// pelo tipo, com o sentido. As posições esperadas saem da geometria, à mão.
/// </summary>
public sealed class PlanDrawingTests
{
    private static readonly Material C25 = new("C25", 24e6, 10e6, 25) { Kind = MaterialKind.CastInPlaceConcrete };

    private static Plate Slab(SlabSystem? system) =>
        new(1, [new(0, 0, 3), new(4, 0, 3), new(4, 3, 3), new(0, 3, 3)], 0.14, C25, 0.5) { System = system };

    private static SlabSystem Lattice => new(SlabType.Lattice)
    {
        Direction = new Vector3(1, 0, 0), RibSpacing = 0.5, RibWidth = 0.09, TotalHeight = 0.14, Topping = 0.05, Product = "TR 08644",
    };

    [Fact]
    public void Lattice_slab_has_a_rib_every_spacing_along_its_direction_below_the_topping()
    {
        var d = SlabDrawing.Of(Slab(Lattice))!;
        Assert.Equal(6, d.Ribs.Count); // 3 m / 0,5 m, a primeira a 0,25 m da borda
        Assert.Equal([0.25, 0.75, 1.25, 1.75, 2.25, 2.75], d.Ribs.Select(r => Math.Round(r.A.Y, 6)));
        Assert.All(d.Ribs, r => Assert.Equal(4, (r.B - r.A).Length, 9));
        // Plano dos nós no meio: topo em 3,07; a nervura vai de 3,02 a 2,93.
        Assert.All(d.Ribs, r => Assert.Equal(3.02, r.A.Z, 9));
        Assert.Equal(2.93, d.Faces.SelectMany(f => f).Min(p => p.Z), 9);
        Assert.Equal(Vec3.UnitX, Assert.Single(d.Directions));
    }

    [Theory]
    [InlineData(PlateAlignment.Top, false, 3.0)]
    [InlineData(PlateAlignment.Bottom, false, 3.14)]
    [InlineData(PlateAlignment.Top, true, 3.14)] // contorno horário: a normal aponta para baixo
    public void Slab_body_follows_the_alignment(PlateAlignment alignment, bool clockwise, double top)
    {
        var plate = Slab(Lattice) with { Alignment = alignment };
        if (clockwise)
            plate = plate with { Outline = plate.Outline.Reverse().ToList() };
        var d = SlabDrawing.Of(plate)!;
        Assert.Equal(top, 3 + d.ToTop.Z, 9);
        Assert.All(d.Ribs, r => Assert.Equal(top - 0.05, r.A.Z, 9));
    }

    [Fact]
    public void Ribs_stop_at_openings_and_solid_regions()
    {
        IReadOnlyList<Vector3> Box(double x0, double x1) => [new(x0, 1, 3), new(x1, 1, 3), new(x1, 2, 3), new(x0, 2, 3)];
        var d = SlabDrawing.Of(Slab(Lattice) with { Openings = [Box(1, 2)], Regions = [new SlabRegion(SlabRegionKind.Solid, Box(3, 4)) { Thickness = 0.14 }] })!;
        var cut = d.Ribs.Where(r => r.A.Y is > 1 and < 2).ToList();
        Assert.Equal([(0, 1), (2, 3), (0, 1), (2, 3)], cut.Select(r => ((int)Math.Round(r.A.X), (int)Math.Round(r.B.X))));
        Assert.Equal(0.09, Assert.Single(d.Blocks).Height, 9);
    }

    [Fact]
    public void Each_type_shows_its_own_shape()
    {
        var waffle = SlabDrawing.Of(Slab(new SlabSystem(SlabType.Ribbed) { TwoWay = true, RibSpacing = 1, RibWidth = 0.1, TotalHeight = 0.25, Topping = 0.05 }))!;
        Assert.Equal((3 + 4, 2), (waffle.Ribs.Count, waffle.Directions.Count));

        var hollow = SlabDrawing.Of(Slab(new SlabSystem(SlabType.HollowCore) { Direction = new Vector3(0, 1, 0), Product = "TATU 12", Topping = 0.05 }))!;
        Assert.Equal(0.17, hollow.Height, 9);
        Assert.Equal(3, hollow.Ribs.Count); // painéis de 1,245 m em 4 m
        Assert.All(hollow.Ribs, r => Assert.Equal(3, (r.B - r.A).Length, 9));

        var deck = SlabDrawing.Of(Slab(new SlabSystem(SlabType.SteelDeck) { Direction = new Vector3(1, 0, 0), Product = "MBP-SD-67", Topping = 0.083 }))!;
        Assert.Equal((0.178, 0.115, 0.067), (Math.Round(deck.Ribs[0].TopWidth, 6), Math.Round(deck.Ribs[0].BottomWidth, 6), Math.Round(deck.Ribs[0].Height, 6)));

        var cable = new SlabTendon("X1", [new(0, 1, 3), new(2, 1, 3), new(4, 1, 3)], [0, -0.04, 0], 150, "Protensão");
        var post = SlabDrawing.Of(Slab(new SlabSystem(SlabType.PostTensioned)) with { Tendons = [cable] })!;
        Assert.Empty(post.Ribs);
        Assert.Equal(2.96, Assert.Single(post.Tendons)[1].Z, 9);

        var solid = SlabDrawing.Of(Slab(null))!;
        Assert.Equal((0.14, 0.14, 2), (solid.Height, solid.Layer, solid.Directions.Count));
        Assert.Empty(solid.Faces);
    }

    [Fact]
    public void Wrong_spacing_does_not_flood_the_view()
    {
        Assert.Empty(SlabDrawing.Of(Slab(Lattice with { RibSpacing = 1e-5, RibWidth = 1e-6 }))!.Ribs);
        // Sem os dados da nervura, a laje sai como maciça, como no cálculo.
        Assert.Empty(SlabDrawing.Of(Slab(Lattice with { RibSpacing = null }))!.Ribs);
    }

    private static Section Concrete(string name, double b, double h) => new(name, b * h, b * h * h * h / 12, h * b * b * b / 12, b * b * b * h / 4);

    /// <summary>
    /// Dois pilares; o P1 segue e o segundo morre em 3 m; viga em dois trechos com 4 + 1 kN/m, e uma ponta em balanço.
    /// </summary>
    private static ModelDocument Frame()
    {
        var model = new StructuralModel();
        var beam = Concrete("Ret 15x40", 0.15, 0.40);
        var column = Concrete("Ret 20x30", 0.20, 0.30);
        Node N(int id, double x, double z) => model.AddNode(id, x, 0, z);
        var (a, b, a3, m3, b3, a6, c3) = (N(1, 0, 0), N(2, 4, 0), N(3, 0, 3), N(4, 2, 3), N(5, 4, 3), N(6, 0, 6), N(7, 5, 3));
        model.AddMember(new Member(1, a, a3, column, C25));
        model.AddMember(new Member(2, b, b3, column, C25));
        model.AddMember(new Member(3, a3, a6, column, C25));
        var left = model.AddMember(new Member(4, a3, m3, beam, C25));
        var right = model.AddMember(new Member(5, b3, m3, beam, C25)); // lançada ao contrário
        model.AddMember(new Member(6, b3, c3, beam, C25));
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.Fixed(b));
        var wall = new LoadCase("Parede") { Nature = LoadNature.Permanent };
        var use = new LoadCase("Uso") { Nature = LoadNature.Variable };
        var wind = new LoadCase("Vento") { Nature = LoadNature.Wind };
        foreach (var m in new[] { left, right })
        {
            wall.Add(new MemberUniformLoad(m, LoadDirection.GlobalZ, -4));
            use.Add(new MemberDistributedLoad(m, LoadDirection.GlobalZ, -2, -2, 0, 1)); // metade do trecho de 2 m
            wind.Add(new MemberUniformLoad(m, LoadDirection.GlobalZ, 9));
        }

        foreach (var c in new[] { wall, use, wind })
            model.AddLoadCase(c);
        var d = ModelBridge.FromModel(model);
        return d with { Pieces = [new MemberPiece("V101", [4, 5])], MemberGroups = [new MemberGroup("P1", [1, 3])] };
    }

    private static Frame Plan(ModelDocument d)
    {
        var camera = new Camera();
        camera.SetOrientation(ViewOrientation.Top);
        var scene = SceneModel.Build(d);
        camera.Fit(scene.Bounds, 800, 600);
        return FrameBuilder.Build(scene, camera, 800, 600, new DisplayOptions { ShowPieceNames = true, Range = ViewRange.At(Vec3.UnitZ, 3) });
    }

    [Fact]
    public void Plan_names_the_beam_once_with_its_load_and_marks_the_column_that_ends()
    {
        var f = Plan(Frame());
        Assert.Equal(2, f.BeamLabels.Count);
        var beam = f.BeamLabels.Single(b => b.Name == "V101");
        Assert.Equal(("15x40", 4.0, 1.0), (beam.Section, Math.Round(beam.Permanent, 9), Math.Round(beam.Variable, 9)));
        Assert.Equal(0, beam.Angle, 6);
        var cantilever = f.BeamLabels.Single(b => b.Name == "V6");
        Assert.Equal(0, cantilever.Permanent);
        Assert.Equal([("P1", ColumnState.Continues), ("P2", ColumnState.Ends)], f.ColumnLabels.OrderBy(c => c.Name).Select(c => (c.Name, c.State)));
    }

    [Fact]
    public void Names_come_only_when_asked()
    {
        var scene = SceneModel.Build(Frame());
        var f = FrameBuilder.Build(scene, new Camera(), 800, 600, new DisplayOptions { Range = ViewRange.At(Vec3.UnitZ, 3) });
        Assert.Empty(f.BeamLabels);
        Assert.Empty(f.ColumnLabels);
    }

    [Fact]
    public void Clicking_a_rib_picks_the_slab()
    {
        var d = Frame();
        d = d with { Plates = d.Plates.SetItem(1, Slab(Lattice)) };
        var mesh = SceneMesh.Build(SceneModel.Build(d));
        Assert.Equal((FaceKind.Slab, 1), mesh.Pick(new Vec3(2, 0.25, 0), Vec3.UnitZ) is { } hit ? (hit.Kind, hit.Id) : default);
        Assert.DoesNotContain(SceneMesh.Build(SceneModel.Build(d), new DisplayOptions { ShowProfiles = false }).Groups, g => g.Kind == FaceKind.Slab);
    }

    /// <summary>Viga em pedaços com o nome dado sozinho ("P5") não pode se ler como o pilar P5.</summary>
    [Fact]
    public void Beam_piece_with_the_default_name_is_not_read_as_a_column()
    {
        var d = Frame() with { Pieces = [new MemberPiece("P5", [4, 5])] };
        Assert.All(SceneModel.Build(d).Members.Where(m => m.Id is 4 or 5), m => Assert.Equal("V4", m.Label));
    }
}
