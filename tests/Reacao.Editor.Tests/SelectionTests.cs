using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

// Seleção, apagar em cascata, atração e entrada de coordenadas: regras de edição e geometria elementar, sem cálculo
// de engenharia.

public class SelectionTests
{
    private static ModelDocument Frame() => ModelBridge.FromModel(SampleModels.Frame());

    [Fact]
    public void Toggle_filter_and_prune_work_on_ids()
    {
        var s = SelectionSet.Of([1, 2], [1]);
        var t = s.Toggle(SelectionSet.Of([2, 3]));
        Assert.Equal([1, 3], t.Nodes);
        Assert.Equal([1], t.Members);
        Assert.Empty(t.Filter(ElementKinds.Members).Nodes);
        Assert.Equal(4, t.Union(SelectionSet.Of(members: [7])).Count);

        var doc = ModelEdits.DeleteMembers([1]).Apply(Frame());
        var pruned = t.Prune(doc);
        Assert.Empty(pruned.Members);
        Assert.Equal([1, 3], pruned.Nodes);
    }

    [Fact]
    public void All_invert_and_same_section_follow_the_filter()
    {
        var doc = ModelEdits.SetSection([2], SampleModels.Wsmall).Apply(Frame());
        Assert.Equal(7, SelectionSet.All(doc).Count); // 4 nós e 3 barras (os apoios vão com os nós)
        Assert.Equal(3, SelectionSet.All(doc, ElementKinds.Members).Count);

        var inv = SelectionSet.Of([1], [1]).Invert(doc);
        Assert.Equal([2, 3, 4], inv.Nodes);
        Assert.Equal([2, 3], inv.Members);

        Assert.Equal([1, 3], SelectionSet.Of(members: [1]).SameSection(doc).Members);
        Assert.Equal([2], SelectionSet.Of(members: [2]).SameSection(doc).Members);
    }

    [Fact]
    public void Selected_supports_are_pruned_filtered_and_deleted_without_the_node()
    {
        var doc = Frame();
        var s = SelectionSet.Of(supports: [1, 4]);
        Assert.Equal(2, s.Count);
        Assert.True(s.Filter(ElementKinds.Nodes).IsEmpty);
        var after = ModelEdits.DeleteSelection(s.Union(SelectionSet.Of(supports: [2]))).Apply(doc);
        Assert.Empty(after.Supports);
        Assert.Equal(4, after.Nodes.Count); // os nós ficam
        Assert.Equal([4], s.Prune(ModelEdits.DeleteNodes([1]).Apply(doc)).Supports);
    }

    [Fact]
    public void Deleting_a_node_takes_its_members_supports_and_loads()
    {
        var doc = Frame();
        var after = ModelEdits.DeleteNodes([2]).Apply(doc);
        Assert.False(after.Nodes.ContainsKey(2));
        Assert.Equal([3], after.Members.Keys); // barras 1 e 2 chegavam ao nó 2
        Assert.Equal(2, after.Supports.Count);
        // As duas cargas do caso G eram na barra 2 e no nó 2.
        Assert.Empty(after.LoadCases[0].Loads);
        // O documento continua válido para o núcleo.
        Assert.Single(ModelBridge.ToModel(after).Members);

        var support = ModelEdits.DeleteNodes([1]).Apply(doc);
        Assert.False(support.Supports.ContainsKey(1));
    }

    [Fact]
    public void Deleting_a_selection_counts_its_elements_and_is_one_undo_step()
    {
        var h = new DocumentHistory(Frame());
        Assert.True(h.Execute(ModelEdits.DeleteSelection(SelectionSet.Of([4], [2]))));
        Assert.Equal([1, 2, 3], h.Current.Nodes.Keys);
        Assert.Equal([1], h.Current.Members.Keys);
        Assert.Equal(2, (int)h.UndoCommand!.Args[0]);
        h.Undo();
        Assert.Equal(4, h.Current.Nodes.Count);
        Assert.False(h.Execute(ModelEdits.DeleteSelection(SelectionSet.Of([99]))));
    }

    [Fact]
    public void Deleting_nodes_shrinks_constraints_and_drops_the_ones_left_with_one_node()
    {
        var m = SampleModels.Frame();
        m.AddDiaphragm("D1", m.GetNode(2), m.GetNode(3));
        var after = ModelEdits.DeleteNodes([3]).Apply(ModelBridge.FromModel(m));
        Assert.Empty(after.Diaphragms);
    }
}

public class RectSelectionTests
{
    private const double W = 800, H = 600;

    private static (Frame, Camera) FrontFrame()
    {
        var scene = SceneModel.Build(ModelBridge.FromModel(SampleModels.Frame()));
        var cam = new Camera();
        cam.SetOrientation(ViewOrientation.Front);
        cam.Fit(scene.Bounds, W, H);
        return (FrameBuilder.Build(scene, cam, W, H), cam);
    }

    private static Vec2 P(Camera c, double x, double z) => c.Project(new Vec3(x, 0, z), W, H).Screen;

    [Fact]
    public void Window_takes_only_what_is_fully_inside()
    {
        var (f, c) = FrontFrame();
        // Retângulo em volta da coluna da esquerda (x = 0, z de 0 a 3), sem chegar à viga inteira.
        var s = f.SelectInRect(P(c, -0.5, -0.5), P(c, 1, 3.5), crossing: false);
        Assert.Equal([1, 2], s.Nodes);
        Assert.Equal([1], s.Members);
    }

    [Fact]
    public void Crossing_also_takes_what_touches_the_rectangle()
    {
        var (f, c) = FrontFrame();
        var s = f.SelectInRect(P(c, 2, 2.5), P(c, 3, 3.5), crossing: true);
        Assert.Empty(s.Nodes);
        Assert.Equal([2], s.Members); // a viga passa pelo retângulo; nenhum nó dentro

        var window = f.SelectInRect(P(c, 2, 2.5), P(c, 3, 3.5), crossing: false);
        Assert.True(window.IsEmpty);
    }

    [Fact]
    public void Filter_limits_the_kinds()
    {
        var (f, c) = FrontFrame();
        var s = f.SelectInRect(P(c, -1, -1), P(c, 6, 4), crossing: false, ElementKinds.Nodes);
        Assert.Equal(4, s.Nodes.Count);
        Assert.Empty(s.Members);
    }

    [Theory]
    [InlineData(0, 5, 10, 5, true)]    // atravessa
    [InlineData(-5, -5, -1, -1, false)] // fora
    [InlineData(2, 2, 3, 3, true)]     // dentro
    [InlineData(-1, 22, 22, -1, false)] // diagonal que passa do lado
    public void Segment_rectangle_test(double ax, double ay, double bx, double by, bool hits) =>
        Assert.Equal(hits, Frame.SegmentHitsRect(new Vec2(ax, ay), new Vec2(bx, by), 0, 0, 10, 10));
}

public class SnapperTests
{
    private const double W = 800, H = 600;

    private static (Frame, Camera, SceneModel) Front()
    {
        var scene = SceneModel.Build(ModelBridge.FromModel(SampleModels.Frame()));
        var cam = new Camera();
        cam.SetOrientation(ViewOrientation.Front);
        cam.Fit(scene.Bounds, W, H);
        var options = new DisplayOptions { GridPlane = WorkPlane.FrontAt(0) };
        return (FrameBuilder.Build(scene, cam, W, H, options), cam, scene);
    }

    private static Vec2 P(Camera c, double x, double z) => c.Project(new Vec3(x, 0, z), W, H).Screen;

    [Fact]
    public void Node_wins_then_midpoint_then_grid_then_free()
    {
        var (f, c, s) = Front();
        var plane = WorkPlane.FrontAt(0);
        var o = new SnapOptions();

        var node = Snapper.Resolve(P(c, 5, 3) + new Vec2(4, -3), f, s, c, plane, o)!.Value;
        Assert.Equal(SnapKind.Node, node.Kind);
        Assert.Equal(3, node.ElementId);

        var mid = Snapper.Resolve(P(c, 2.5, 3) + new Vec2(3, 3), f, s, c, plane, o)!.Value;
        Assert.Equal(SnapKind.Midpoint, mid.Kind);
        Assert.Equal(new Vec3(2.5, 0, 3), mid.Point);

        var grid = Snapper.Resolve(P(c, 1.03, 1.02), f, s, c, plane, o)!.Value;
        Assert.Equal(SnapKind.Grid, grid.Kind);
        Assert.Equal(1.0, grid.Point.X, 9);
        Assert.Equal(1.0, grid.Point.Z, 9);

        var free = Snapper.Resolve(P(c, 1.03, 1.02), f, s, c, plane, o with { Snap = false })!.Value;
        Assert.Equal(SnapKind.Free, free.Kind);
        Assert.Equal(1.03, free.Point.X, 6);
        Assert.Equal(0, free.Point.Y, 9);
    }

    [Fact]
    public void Perpendicular_from_the_previous_point_then_nearest_point_on_the_member()
    {
        var (f, c, s) = Front();
        var plane = WorkPlane.FrontAt(0);
        var o = new SnapOptions { Grid = false };

        // De (2; 0; 0) até a viga em z = 3: o pé da perpendicular.
        var perp = Snapper.Resolve(P(c, 2, 3) + new Vec2(2, 2), f, s, c, plane, o, previous: new Vec3(2, 0, 0))!.Value;
        Assert.Equal(SnapKind.Perpendicular, perp.Kind);
        Assert.Equal(2, perp.Point.X, 9);
        Assert.Equal(3, perp.Point.Z, 9);

        // Sem ponto anterior: o ponto da viga mais perto do cursor.
        var near = Snapper.Resolve(P(c, 4, 3) + new Vec2(0, 4), f, s, c, plane, o)!.Value;
        Assert.Equal(SnapKind.Nearest, near.Kind);
        Assert.Equal(4, near.Point.X, 6);
        Assert.Equal(3, near.Point.Z, 9);
    }

    [Fact]
    public void Crossing_members_meet_in_the_middle_but_not_at_shared_ends()
    {
        SceneMember M(int id, Vec3 a, Vec3 b) => new(id, 0, 0, a, b, new Vec3(0, 1, 0), new Vec3(0, 0, 1), "", null);
        var x = Snapper.Intersection(M(1, new(0, 0, 0), new(4, 0, 4)), M(2, new(0, 0, 4), new(4, 0, 0)));
        Assert.Equal(new Vec3(2, 0, 2), x);
        Assert.Null(Snapper.Intersection(M(1, new(0, 0, 0), new(4, 0, 4)), M(2, new(4, 0, 4), new(8, 0, 0)))); // ponta comum
        Assert.Null(Snapper.Intersection(M(1, new(0, 0, 0), new(4, 0, 0)), M(2, new(0, 1, 0), new(4, 1, 0)))); // paralelas
        Assert.Null(Snapper.Intersection(M(1, new(0, 0, 0), new(4, 0, 0)), M(2, new(2, 1, -1), new(2, 1, 1)))); // reversas
    }

    [Fact]
    public void Ortho_keeps_the_dominant_direction_but_nodes_still_attract()
    {
        var (f, c, s) = Front();
        var plane = WorkPlane.FrontAt(0);
        var o = new SnapOptions { Ortho = true };
        var r = Snapper.Resolve(P(c, 2.2, 0.4), f, s, c, plane, o, previous: new Vec3(0, 0, 0))!.Value;
        Assert.Equal(SnapKind.Ortho, r.Kind);
        Assert.Equal(2.2, r.Point.X, 6);
        Assert.Equal(0, r.Point.Z, 9);

        var n = Snapper.Resolve(P(c, 5, 3), f, s, c, plane, o, previous: new Vec3(0, 0, 0))!.Value;
        Assert.Equal(SnapKind.Node, n.Kind);
    }
}

public class CoordinateInputTests
{
    private static readonly WorkPlane Plan = WorkPlane.Horizontal(3);
    private static readonly WorkPlane Front = WorkPlane.FrontAt(6);

    [Theory]
    [InlineData("1,5; 2; 3", 1.5, 2, 3)]
    [InlineData("1.5 2 3", 1.5, 2, 3)]
    [InlineData("1.5,2,3", 1.5, 2, 3)]
    [InlineData("  -2 ; 0,25 ; −1 ", -2, 0.25, -1)]
    public void Three_values_are_global_coordinates(string text, double x, double y, double z) =>
        Assert.Equal(new Vec3(x, y, z), CoordinateInput.Parse(text, Plan, null).Point);

    [Fact]
    public void Two_values_are_on_the_work_plane()
    {
        Assert.Equal(new Vec3(4, 5, 3), CoordinateInput.Parse("4; 5", Plan, null).Point);
        Assert.Equal(new Vec3(4, 6, 5), CoordinateInput.Parse("4; 5", Front, null).Point); // X e Z no pórtico Y = 6
    }

    [Fact]
    public void Relative_and_polar_start_at_the_previous_point()
    {
        var prev = new Vec3(1, 1, 3);
        Assert.Equal(new Vec3(3, 1, 3), CoordinateInput.Parse("@2; 0", Plan, prev).Point);
        Assert.Equal(new Vec3(1, 1, 4), CoordinateInput.Parse("@0;0;1", Plan, prev).Point);
        var polar = CoordinateInput.Parse("@2<90", Plan, prev).Point!.Value;
        Assert.Equal(1, polar.X, 9);
        Assert.Equal(3, polar.Y, 9);
        var abs = CoordinateInput.Parse("5<0", Front, null).Point!.Value;
        Assert.Equal(new Vec3(5, 6, 0), new Vec3(Math.Round(abs.X, 9), abs.Y, Math.Round(abs.Z, 9)));
    }

    [Theory]
    [InlineData("", "coord.error.empty")]
    [InlineData("a; 2", "coord.error.number")]
    [InlineData("1; 2; 3; 4", "coord.error.count")]
    [InlineData("@1; 2", "coord.error.noPrevious")]
    [InlineData("@3<45", "coord.error.noPrevious")]
    public void Errors_have_message_keys(string text, string key) =>
        Assert.Equal(key, CoordinateInput.Parse(text, Plan, null).ErrorKey);
}
