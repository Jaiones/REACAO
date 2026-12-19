using Xunit;
using Reacao.Catalogs.Profiles;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Tests;

// Geometria de tela: os resultados esperados vêm da própria definição das vistas (Z para cima, docs/convencoes.md)
// e de geometria elementar; não há cálculo de engenharia aqui.

public class CameraTests
{
    private const double W = 800, H = 600;

    private static Camera Cam(ViewOrientation o, Projection p = Projection.Orthographic)
    {
        var c = new Camera { Projection = p, ViewHeight = 20 };
        c.SetOrientation(o);
        return c;
    }

    private static Vec2 P(Camera c, double x, double y, double z) => c.Project(new Vec3(x, y, z), W, H).Screen;

    [Fact]
    public void Top_view_shows_X_to_the_right_and_Y_up()
    {
        var c = Cam(ViewOrientation.Top);
        var o = P(c, 0, 0, 0);
        Assert.True(P(c, 1, 0, 0).X > o.X + 1);
        Assert.Equal(o.Y, P(c, 1, 0, 0).Y, 6);
        Assert.True(P(c, 0, 1, 0).Y < o.Y - 1);
        Assert.Equal(o.X, P(c, 0, 1, 0).X, 6);
    }

    [Fact]
    public void Front_view_shows_X_to_the_right_and_Z_up()
    {
        var c = Cam(ViewOrientation.Front);
        var o = P(c, 0, 0, 0);
        Assert.True(P(c, 1, 0, 0).X > o.X + 1);
        Assert.True(P(c, 0, 0, 1).Y < o.Y - 1);
        Assert.Equal(o.X, P(c, 0, 5, 0).X, 6);
        Assert.Equal(o.Y, P(c, 0, 5, 0).Y, 6);
    }

    [Fact]
    public void Right_view_shows_Y_to_the_right_and_Z_up()
    {
        var c = Cam(ViewOrientation.Right);
        var o = P(c, 0, 0, 0);
        Assert.True(P(c, 0, 1, 0).X > o.X + 1);
        Assert.True(P(c, 0, 0, 1).Y < o.Y - 1);
        Assert.Equal(o.X, P(c, 3, 0, 0).X, 6);
    }

    [Fact]
    public void Isometric_corner_has_equal_angles_to_the_three_axes()
    {
        var c = Cam(ViewOrientation.Isometric);
        var e = c.EyeDirection;
        Assert.Equal(1 / Math.Sqrt(3), e.X, 9);
        Assert.Equal(-1 / Math.Sqrt(3), e.Y, 9);
        Assert.Equal(1 / Math.Sqrt(3), e.Z, 9);
    }

    [Theory]
    [InlineData(Projection.Orthographic)]
    [InlineData(Projection.Perspective)]
    public void Unproject_returns_the_projected_point_on_its_plane(Projection projection)
    {
        var c = Cam(ViewOrientation.Isometric, projection);
        c.Target = new Vec3(3, 2, 1);
        var p = new Vec3(4.5, -2, 0);
        var s = c.Project(p, W, H).Screen;
        var back = c.Unproject(s, W, H, Vec3.Zero, Vec3.UnitZ);
        Assert.NotNull(back);
        Assert.Equal(p.X, back!.Value.X, 6);
        Assert.Equal(p.Y, back.Value.Y, 6);
        Assert.Equal(0, back.Value.Z, 6);
    }

    [Theory]
    [InlineData(Projection.Orthographic)]
    [InlineData(Projection.Perspective)]
    public void Fit_puts_every_corner_inside_the_viewport(Projection projection)
    {
        var c = Cam(ViewOrientation.Isometric, projection);
        var b = new Bounds3(new Vec3(-2, 0, 0), new Vec3(20, 18, 7.8));
        c.Fit(b, W, H);
        foreach (var corner in b.Corners())
        {
            var (s, _, visible) = c.Project(corner, W, H);
            Assert.True(visible);
            Assert.InRange(s.X, 0, W);
            Assert.InRange(s.Y, 0, H);
        }
    }

    [Fact]
    public void Zoom_keeps_the_point_under_the_cursor_still()
    {
        var c = Cam(ViewOrientation.Top);
        var cursor = new Vec2(620, 140);
        var before = c.Unproject(cursor, W, H, Vec3.Zero, Vec3.UnitZ)!.Value;
        c.Zoom(0.5, cursor, W, H);
        var after = c.Unproject(cursor, W, H, Vec3.Zero, Vec3.UnitZ)!.Value;
        Assert.Equal(10, c.ViewHeight, 9);
        Assert.Equal(before.X, after.X, 9);
        Assert.Equal(before.Y, after.Y, 9);
    }

    [Fact]
    public void Pan_drags_the_drawing_with_the_mouse()
    {
        var c = Cam(ViewOrientation.Front);
        var p = new Vec3(2, 0, 3);
        var before = c.Project(p, W, H).Screen;
        c.Pan(40, -25, H);
        var after = c.Project(p, W, H).Screen;
        Assert.Equal(before.X + 40, after.X, 9);
        Assert.Equal(before.Y - 25, after.Y, 9);
    }

    [Fact]
    public void Orbit_stops_at_the_poles()
    {
        var c = Cam(ViewOrientation.Isometric);
        c.Orbit(0, 10000);
        Assert.Equal(Math.PI / 2, c.Pitch, 9);
        c.Orbit(0, -20000);
        Assert.Equal(-Math.PI / 2, c.Pitch, 9);
    }
}

public class ProfileOutlineTests
{
    [Fact]
    public void W_profile_outline_matches_the_catalog_dimensions_and_is_centered()
    {
        var p = ProfileCatalogs.FindAll("W 360 x 32,9").First();
        var o = ProfileOutline.FromCatalog(p)!;
        Assert.Equal(p["d"] * 1e-3, o.Height, 9);
        Assert.Equal(p["bf"] * 1e-3, o.Width, 9);
        // Sem as concordâncias de laminação a área fica um pouco abaixo da calculada pelo catálogo.
        Assert.InRange(o.Area / p.Properties.Area, 0.95, 1.0);
        AssertCentered(o);
    }

    [Fact]
    public void Channel_outline_is_moved_to_its_centroid()
    {
        var p = ProfileCatalogs.All.SelectMany(c => c.Profiles).First(x => x.Shape == ProfileShape.ColdFormedLippedChannel);
        var o = ProfileOutline.FromCatalog(p)!;
        AssertCentered(o);
        // O centroide do U fica mais perto da alma: a mesa vai mais longe para um lado do que para o outro.
        var us = o.Loops[0].Points.Select(q => q.U).ToList();
        Assert.True(us.Max() > -us.Min());
    }

    [Fact]
    public void Tube_has_a_hole_and_the_ring_area()
    {
        var p = ProfileCatalogs.All.SelectMany(c => c.Profiles).First(x => x.Shape == ProfileShape.CircularTube);
        var o = ProfileOutline.FromCatalog(p)!;
        Assert.Equal(2, o.Loops.Count);
        Assert.True(o.Loops[1].IsHole);
        Assert.True(ProfileOutline.SignedArea(o.Loops[0].Points) > 0);
        Assert.True(ProfileOutline.SignedArea(o.Loops[1].Points) < 0);
        double d = p["d"] * 1e-3, t = p["t"] * 1e-3;
        var ring = Math.PI / 4 * (d * d - (d - 2 * t) * (d - 2 * t));
        Assert.InRange(o.Area / ring, 0.98, 1.0); // polígono de 24 lados inscrito
    }

    [Fact]
    public void Every_catalog_profile_gets_an_outline_close_to_its_area()
    {
        var failures = new List<string>();
        foreach (var p in ProfileCatalogs.All.SelectMany(c => c.Profiles))
        {
            var o = ProfileOutline.FromCatalog(p);
            if (o is null)
            {
                failures.Add($"{p.Designation}: sem contorno");
                continue;
            }

            var ratio = o.Area / p.Properties.Area;
            // O trilho vira um I de mesas retas (sem as faces inclinadas do boleto e do patim): folga maior.
            var tol = p.Shape == ProfileShape.Rail ? 0.25 : 0.15;
            if (ratio < 1 - tol || ratio > 1 + tol)
                failures.Add($"{p.Designation} ({p.Shape}): {ratio:0.000}");
        }

        Assert.True(failures.Count == 0, string.Join("\n", failures.Take(20)));
    }

    [Fact]
    public void Catalog_source_finds_by_section_name_and_ignores_unknown_names()
    {
        var known = CatalogOutlineSource.Instance.Find(new Section("W 360 x 32,9", 1, 1, 1, 1));
        var unknown = CatalogOutlineSource.Instance.Find(new Section("Seção inventada", 1, 1, 1, 1));
        Assert.NotNull(known);
        Assert.False(known.IsEquivalent);
        Assert.True(unknown!.IsEquivalent); // seção inventada: retângulo equivalente pelas propriedades
    }

    private static void AssertCentered(ProfileOutline o)
    {
        double a = 0, su = 0, sv = 0;
        foreach (var l in o.Loops)
        {
            var pts = l.Points;
            for (var i = 0; i < pts.Count; i++)
            {
                var p = pts[i];
                var q = pts[(i + 1) % pts.Count];
                var c = p.U * q.V - q.U * p.V;
                a += c;
                su += (p.U + q.U) * c;
                sv += (p.V + q.V) * c;
            }
        }

        Assert.Equal(0, su / (3 * a), 9);
        Assert.Equal(0, sv / (3 * a), 9);
    }
}

public class SceneAndFrameTests
{
    private const double W = 800, H = 600;

    private static ModelDocument FrameDoc() => ModelBridge.FromModel(SampleModels.Frame());

    [Fact]
    public void Scene_uses_the_core_local_axes_and_classifies_supports()
    {
        var model = SampleModels.Frame();
        var scene = SceneModel.Build(ModelBridge.FromModel(model));
        Assert.Equal(4, scene.Nodes.Count);
        Assert.Equal(3, scene.Members.Count);
        foreach (var sm in scene.Members)
        {
            var axes = model.GetMember(sm.Id).LocalAxes();
            Assert.Equal(axes[1, 0], sm.LocalY.X, 12);
            Assert.Equal(axes[1, 1], sm.LocalY.Y, 12); // no pórtico em XZ é a única componente não nula de y
            Assert.Equal(axes[2, 1], sm.LocalZ.Y, 12);
            Assert.Equal(axes[1, 2], sm.LocalY.Z, 12);
            Assert.Equal(axes[2, 0], sm.LocalZ.X, 12);
            Assert.Equal(axes[2, 2], sm.LocalZ.Z, 12);
            Assert.NotNull(sm.Outline); // "W 310 x 32,7" está no catálogo
        }

        Assert.All(scene.Supports, s => Assert.Equal(SupportKind.Fixed, s.Kind));
        Assert.Equal(new Vec3(0, 0, 0), scene.Bounds.Min);
        Assert.Equal(new Vec3(5, 0, 3), scene.Bounds.Max);
    }

    [Fact]
    public void Scene_follows_moved_nodes_through_their_numbers()
    {
        var doc = ModelEdits.MoveNodes([2], 0, 0, 1).Apply(FrameDoc());
        var beam = SceneModel.Build(doc).Members.Single(m => m.Id == 2);
        Assert.Equal(4, beam.Start.Z, 12);
        Assert.Equal(3, beam.End.Z, 12);
    }

    [Fact]
    public void Support_kinds_follow_the_restraints()
    {
        var n = new Node(1, 0, 0, 0);
        Assert.Equal(SupportKind.Fixed, SceneModel.KindOf(Support.Fixed(n)));
        Assert.Equal(SupportKind.Pinned, SceneModel.KindOf(Support.Pinned(n)));
        Assert.Equal(SupportKind.Roller, SceneModel.KindOf(Support.RollerZ(n)));
        Assert.Equal(SupportKind.Spring, SceneModel.KindOf(new Support(n, new bool[6], [0, 0, 1000, 0, 0, 0])));
    }

    [Fact]
    public void Painter_order_goes_from_back_to_front()
    {
        var cam = new Camera();
        cam.SetOrientation(ViewOrientation.Isometric);
        var scene = SceneModel.Build(FrameDoc());
        cam.Fit(scene.Bounds, W, H);
        var frame = FrameBuilder.Build(scene, cam, W, H);
        Assert.NotEmpty(frame.Body);
        Assert.All(frame.Body.Zip(frame.Body.Skip(1)), pair => Assert.True(pair.First.Depth >= pair.Second.Depth));
        Assert.All(frame.Body, b => Assert.IsType<FacePrim>(b));
    }

    [Fact]
    public void Column_seen_from_above_shows_only_its_top_cap()
    {
        var cam = new Camera();
        cam.SetOrientation(ViewOrientation.Top);
        var scene = SceneModel.Build(FrameDoc());
        cam.Fit(scene.Bounds, W, H);
        var column = FrameBuilder.Build(scene, cam, W, H).Body.OfType<FacePrim>().Where(f => f.Id == 1).ToList();
        // As faces laterais ficam de quina e são descartadas; sobra a tampa de cima (o perfil em planta).
        Assert.Single(column);
    }

    [Fact]
    public void Plan_of_one_level_shows_the_cut_section_of_the_columns()
    {
        var cam = new Camera();
        cam.SetOrientation(ViewOrientation.Top);
        var scene = SceneModel.Build(FrameDoc());
        cam.Fit(scene.Bounds, W, H);
        var column = scene.Members.Single(m => m.Id == 1);
        var area = (Vec2[] p) => Math.Abs(p.Select((a, i) => a.X * p[(i + 1) % p.Length].Y - p[(i + 1) % p.Length].X * a.Y).Sum()) / 2;

        // Planta no pé do pilar (avaliação de 05/12, item 7) e a meia altura: o perfil aparece cortado, clicável.
        foreach (var z in new[] { column.Start.Z, (column.Start.Z + column.End.Z) / 2 })
        {
            var frame = FrameBuilder.Build(scene, cam, W, H, new DisplayOptions { Range = ViewRange.At(Vec3.UnitZ, z) });
            var cut = Assert.Single(frame.Body.OfType<FacePrim>(), f => f.Id == 1);
            Assert.True(area(cut.Points.ToArray()) > 1);
        }

        // Sem perfis na tela, nada de corte.
        var lines = FrameBuilder.Build(scene, cam, W, H, new DisplayOptions { Range = ViewRange.At(Vec3.UnitZ, column.Start.Z), ShowProfiles = false });
        Assert.DoesNotContain(lines.Body.OfType<FacePrim>(), f => f.Id == 1);
    }

    [Fact]
    public void Levels_are_drawn_with_name_in_elevations_but_not_in_plans()
    {
        var doc = FrameDoc() with { Levels = [new Level("Térreo", 0), new Level("Cobertura", 4)] };
        var scene = SceneModel.Build(doc);
        var cam = new Camera();
        cam.SetOrientation(ViewOrientation.Front);
        cam.Fit(scene.Bounds, W, H);
        var elevation = FrameBuilder.Build(scene, cam, W, H, new DisplayOptions { GridPlane = WorkPlane.FrontAt(0) });
        Assert.Equal(["Térreo", "Cobertura"], elevation.Levels.Select(l => l.Name));
        var (low, high) = (elevation.Levels[0], elevation.Levels[1]);
        Assert.Equal(low.A.Y, low.B.Y, 6); // horizontal na tela
        Assert.True(high.A.Y < low.A.Y); // a cobertura fica acima do térreo

        cam.SetOrientation(ViewOrientation.Top);
        Assert.Empty(FrameBuilder.Build(scene, cam, W, H, new DisplayOptions { GridPlane = WorkPlane.Horizontal(0) }).Levels);
    }

    [Fact]
    public void Without_profiles_members_are_lines()
    {
        var cam = new Camera();
        cam.SetOrientation(ViewOrientation.Front);
        var scene = SceneModel.Build(FrameDoc());
        cam.Fit(scene.Bounds, W, H);
        var frame = FrameBuilder.Build(scene, cam, W, H, new DisplayOptions { ShowProfiles = false });
        Assert.Equal(3, frame.Body.OfType<LinePrim>().Count(l => l.Kind == LineKind.Member));
    }

    [Fact]
    public void View_range_turns_the_rest_into_ghosts_that_do_not_answer_clicks()
    {
        var cam = new Camera();
        cam.SetOrientation(ViewOrientation.Front);
        var scene = SceneModel.Build(FrameDoc());
        cam.Fit(scene.Bounds, W, H);
        // Nível Z = 3: só a viga fica inteira dentro.
        var options = new DisplayOptions { Range = ViewRange.At(Vec3.UnitZ, 3), ShowProfiles = false };
        var frame = FrameBuilder.Build(scene, cam, W, H, options);
        Assert.Equal(2, frame.Body.OfType<LinePrim>().Count(l => l.Kind == LineKind.Ghost));
        var column = frame.Body.OfType<LinePrim>().First(l => l.Id == 1);
        var middle = (column.A + column.B) * 0.5;
        Assert.Null(frame.Pick(middle));
        Assert.Empty(frame.Supports);

        var hidden = FrameBuilder.Build(scene, cam, W, H, options with { ShowGhosts = false });
        Assert.Single(hidden.Body);
    }

    [Fact]
    public void Pick_prefers_nodes_and_then_the_nearest_member()
    {
        var cam = new Camera();
        cam.SetOrientation(ViewOrientation.Front);
        var scene = SceneModel.Build(FrameDoc());
        cam.Fit(scene.Bounds, W, H);
        var frame = FrameBuilder.Build(scene, cam, W, H);
        var n2 = cam.Project(new Vec3(0, 0, 3), W, H).Screen;
        Assert.Equal(new PickHit(PickKind.Node, 2), frame.Pick(n2 + new Vec2(2, 2)));
        var beamMid = cam.Project(new Vec3(2.5, 0, 3), W, H).Screen;
        Assert.Equal(new PickHit(PickKind.Member, 2), frame.Pick(beamMid + new Vec2(0, 3)));
        Assert.Null(frame.Pick(new Vec2(2, 2)));
    }

    [Fact]
    public void Support_symbol_points_down_in_elevation_and_has_no_direction_in_plan()
    {
        var scene = SceneModel.Build(FrameDoc());
        var front = new Camera();
        front.SetOrientation(ViewOrientation.Front);
        front.Fit(scene.Bounds, W, H);
        var s = FrameBuilder.Build(scene, front, W, H).Supports;
        Assert.Equal(2, s.Count);
        Assert.All(s, x => Assert.Equal(new Vec2(0, 1), new Vec2(Math.Round(x.Down.X, 9), Math.Round(x.Down.Y, 9))));

        var top = new Camera();
        top.SetOrientation(ViewOrientation.Top);
        top.Fit(scene.Bounds, W, H);
        Assert.All(FrameBuilder.Build(scene, top, W, H).Supports, x => Assert.Equal(0, x.Down.Length, 9));
    }

    [Fact]
    public void Grid_uses_a_round_step_and_disappears_when_seen_edge_on()
    {
        var scene = SceneModel.Build(FrameDoc());
        var iso = new Camera();
        iso.SetOrientation(ViewOrientation.Isometric);
        iso.Fit(scene.Bounds, W, H);
        var frame = FrameBuilder.Build(scene, iso, W, H);
        Assert.NotEmpty(frame.Grid);
        Assert.Contains(frame.GridStep, new[] { 0.1, 0.2, 0.5, 1.0 });

        var front = new Camera();
        front.SetOrientation(ViewOrientation.Front);
        Assert.Empty(FrameBuilder.Build(scene, front, W, H).Grid); // grade horizontal vista de quina
        Assert.NotEmpty(FrameBuilder.Build(scene, front, W, H, new DisplayOptions { GridPlane = WorkPlane.FrontAt(0) }).Grid);
    }

    [Theory]
    [InlineData(20, 1.0)]
    [InlineData(100, 5.0)]
    [InlineData(7, 0.5)]
    [InlineData(0.3, 0.02)]
    public void Nice_step_is_1_2_or_5_times_a_power_of_ten(double extent, double expected) =>
        Assert.Equal(expected, FrameBuilder.NiceStep(extent), 9);

    [Fact]
    public void Node_numbers_are_labels_only_when_asked()
    {
        var cam = new Camera();
        cam.SetOrientation(ViewOrientation.Front);
        var scene = SceneModel.Build(FrameDoc());
        Assert.Empty(FrameBuilder.Build(scene, cam, W, H).Labels);
        var labels = FrameBuilder.Build(scene, cam, W, H, new DisplayOptions { ShowNodeNumbers = true }).Labels;
        Assert.Equal(["1", "2", "3", "4"], labels.Select(l => l.Text));
    }

    [Fact]
    public void Levels_and_frames_come_from_the_node_coordinates()
    {
        var doc = FrameDoc();
        Assert.Equal([0.0, 3.0], WorkPlanes.Distinct(doc, 2));
        Assert.Equal([0.0, 5.0], WorkPlanes.Distinct(doc, 0));
        Assert.Equal([0.0], WorkPlanes.Distinct(doc, 1));
    }
}

public class ViewCubeTests
{
    private const double W = 800, H = 600;

    private static readonly Vec2 C = new(100, 100);
    private const double Size = 60;

    private static Camera Cam(ViewOrientation o)
    {
        var c = new Camera();
        c.SetOrientation(o);
        return c;
    }

    [Fact]
    public void Isometric_shows_top_front_and_right()
    {
        var faces = ViewCube.Faces(Cam(ViewOrientation.Isometric), C, Size).Select(f => f.Orientation.NameKey).ToHashSet();
        Assert.Equal(new HashSet<string> { "orient.top", "orient.front", "orient.right" }, faces);
    }

    [Fact]
    public void Top_view_shows_only_the_top_face()
    {
        var faces = ViewCube.Faces(Cam(ViewOrientation.Top), C, Size);
        Assert.Single(faces);
        Assert.Equal("orient.top", faces[0].Orientation.NameKey);
    }

    [Fact]
    public void Clicking_a_face_gives_its_view_and_a_corner_its_isometric()
    {
        var cam = Cam(ViewOrientation.Isometric);
        var front = ViewCube.Faces(cam, C, Size).Single(f => f.Orientation.NameKey == "orient.front");
        Assert.Equal("orient.front", ViewCube.HitTest(cam, C, Size, front.Center)?.NameKey);

        var corner = ViewCube.Corners(cam, C, Size).Single(c => c.Orientation.NameKey == "orient.iso.+--");
        Assert.Equal("orient.iso.+--", ViewCube.HitTest(cam, C, Size, corner.Point + new Vec2(1, 1))?.NameKey);

        Assert.Null(ViewCube.HitTest(cam, C, Size, new Vec2(0, 0)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ortho_in_3d_locks_to_the_vertical_from_the_last_point(bool perspective)
    {
        var cam = new Camera { Projection = perspective ? Projection.Perspective : Projection.Orthographic };
        cam.SetOrientation(ViewOrientation.Isometric);
        cam.Fit(new Bounds3(new Vec3(-5, -5, 0), new Vec3(5, 5, 6)), W, H);
        var origin = new Vec3(0, 0, 0);
        var top = cam.Project(new Vec3(0, 0, 4), W, H).Screen;

        // Mouse um pouco ao lado da imagem do ponto a 4 m de altura: o orto prende ao eixo Z.
        var r = Snapper.ConstrainToAxes(origin, top + new Vec2(3, 0), cam, W, H)!.Value;
        Assert.Equal(SnapKind.Ortho, r.Kind);
        Assert.Equal(0, r.Point.X, 6);
        Assert.Equal(0, r.Point.Y, 6);
        Assert.InRange(r.Point.Z, 3.0, 5.0);

        // Na direção de X, prende ao eixo X.
        var x = cam.Project(new Vec3(3, 0, 0), W, H).Screen;
        var rx = Snapper.ConstrainToAxes(origin, x, cam, W, H)!.Value;
        Assert.Equal(0, rx.Point.Y, 6);
        Assert.Equal(0, rx.Point.Z, 6);
        Assert.InRange(rx.Point.X, 2.0, 4.0);

        // Em planta o eixo Z fica de ponta e não é oferecido.
        cam.SetOrientation(ViewOrientation.Top);
        var plan = Snapper.ConstrainToAxes(origin, cam.Project(new Vec3(0.2, 3, 0), W, H).Screen, cam, W, H)!.Value;
        Assert.Equal(0, plan.Point.Z, 6);
        Assert.Equal(0, plan.Point.X, 6);
    }
}
