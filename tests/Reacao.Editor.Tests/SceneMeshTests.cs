using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Vista OpenGL (pedido do João, 19/12: peças sumindo atrás das malhas). A malha 3D da cena, a triangulação das tampas,
/// a matriz da câmera e o clique pela malha (pega o que está na frente).
/// </summary>
public sealed class SceneMeshTests
{
    private static double Area(IReadOnlyList<(double U, double V)> p, IReadOnlyList<int> t)
    {
        var a = 0.0;
        for (var i = 0; i < t.Count; i += 3)
        {
            var (x0, y0) = p[t[i]];
            var (x1, y1) = p[t[i + 1]];
            var (x2, y2) = p[t[i + 2]];
            a += ((x1 - x0) * (y2 - y0) - (y1 - y0) * (x2 - x0)) / 2;
        }

        return a;
    }

    [Fact]
    public void Square_with_hole_triangulates_to_the_ring_area()
    {
        // Tubo quadrado 2 × 2 com furo 1 × 1: área 4 − 1 = 3, todos os triângulos no mesmo sentido (anti-horário).
        (double, double)[] outer = [(-1, -1), (1, -1), (1, 1), (-1, 1)];
        (double, double)[] hole = [(-0.5, -0.5), (-0.5, 0.5), (0.5, 0.5), (0.5, -0.5)];
        var (pts, tris) = Triangulator.Triangulate(outer, [hole]);
        Assert.Equal(3, Area(pts, tris), 9);
        for (var i = 0; i < tris.Count; i += 3)
            Assert.True(Area(pts, [tris[i], tris[i + 1], tris[i + 2]]) > 0);
    }

    [Fact]
    public void Concave_I_shape_triangulates_to_its_area()
    {
        // Perfil I de chapas: mesas 2 × 0,2 e alma 0,2 × 1,6 → 0,4 + 0,4 + 0,32 = 1,12 (sentido horário de propósito).
        (double, double)[] i =
        [
            (-1, 1), (1, 1), (1, 0.8), (0.1, 0.8), (0.1, -0.8), (1, -0.8), (1, -1), (-1, -1), (-1, -0.8), (-0.1, -0.8),
            (-0.1, 0.8), (-1, 0.8),
        ];
        var (pts, tris) = Triangulator.Triangulate(i);
        Assert.Equal(1.12, Area(pts, tris), 9);
        Assert.Equal((i.Length - 2) * 3, tris.Count);
    }

    [Theory]
    [InlineData(Projection.Orthographic)]
    [InlineData(Projection.Perspective)]
    public void View_projection_matches_the_painter_projection(Projection projection)
    {
        var cam = new Camera { Projection = projection, Target = new Vec3(3, 2, 1), ViewHeight = 12 };
        cam.SetOrientation(ViewOrientation.Isometric);
        cam.Orbit(37, -11);
        var origin = new Vec3(10, -4, 2);
        var bounds = new Bounds3(new Vec3(-2, -3, -1), new Vec3(8, 7, 5));
        var m = cam.ViewProjection(800, 600, origin, bounds);
        foreach (var p in new[] { new Vec3(0, 0, 0), new Vec3(5, 4, 3), new Vec3(-1, 6, 4.5), new Vec3(7.5, -2, 0.5) })
        {
            var q = p - origin;
            double X(int row) => m[row] * q.X + m[4 + row] * q.Y + m[8 + row] * q.Z + m[12 + row];
            var w = X(3);
            var (screen, _, visible) = cam.Project(p, 800, 600);
            Assert.True(visible);
            Assert.Equal(screen.X, 400 + X(0) / w * 400, 2);
            Assert.Equal(screen.Y, 300 - X(1) / w * 300, 2);
            Assert.InRange(X(2) / w, -1, 1); // dentro da faixa de profundidade
        }
    }

    private static SceneModel BeamAndWall()
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 3);
        m.AddNode(2, 8, 0, 3);
        var concrete = SampleModels.Concrete with { Kind = MaterialKind.CastInPlaceConcrete };
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), new Section("V 20x50", 0.1, 2.08e-3, 3.3e-4, 1e-3), concrete));
        // Parede atrás da viga (y = 2), toda a altura.
        m.AddNode(3, -1, 2, 0);
        m.AddNode(4, 9, 2, 0);
        m.AddNode(5, 9, 2, 6);
        m.AddNode(6, -1, 2, 6);
        m.AddShell(new ShellElement(7, m.GetNode(3), m.GetNode(4), m.GetNode(5), m.GetNode(6), 0.1, concrete));
        return SceneModel.Build(ModelBridge.FromModel(m));
    }

    [Fact]
    public void Concrete_beam_becomes_a_closed_prism_with_its_edges()
    {
        var mesh = SceneMesh.Build(BeamAndWall());
        var beam = Assert.Single(mesh.Groups, g => g.Kind == FaceKind.Member);
        Assert.True(beam.Concrete);
        Assert.Equal(1, beam.Id);
        Assert.Equal((4 * 2 + 2 * 2) * 3, beam.Count); // quatro lados e duas tampas, dois triângulos cada
        Assert.Equal((4 + 4 + 4 + 4) * 6, mesh.Edges.Length); // viga: quatro quinas ao longo e as duas tampas; parede: o contorno
        Assert.Single(mesh.Groups, g => g.Kind == FaceKind.Shell && g.Id == 7);
        for (var v = 0; v < mesh.VertexCount; v++)
        {
            var n = new Vec3(mesh.Triangles[v * 6 + 3], mesh.Triangles[v * 6 + 4], mesh.Triangles[v * 6 + 5]);
            Assert.Equal(1, n.Length, 5);
        }
    }

    [Fact]
    public void Pick_returns_what_is_in_front()
    {
        var mesh = SceneMesh.Build(BeamAndWall());
        // Olhando de −Y para +Y no meio da viga: a viga (y ≈ 0,1) está na frente da parede (y = 2).
        var hit = mesh.Pick(new Vec3(4, -10, 3), Vec3.UnitY);
        Assert.Equal((FaceKind.Member, 1), (hit!.Value.Kind, hit.Value.Id));
        Assert.True(hit.Value.Distance is > 9.7 and < 10);
        // Acima da viga, o raio passa direto para a parede.
        Assert.Equal((FaceKind.Shell, 7), (mesh.Pick(new Vec3(4, -10, 5), Vec3.UnitY)!.Value.Kind, mesh.Pick(new Vec3(4, -10, 5), Vec3.UnitY)!.Value.Id));
        Assert.Null(mesh.Pick(new Vec3(4, -10, 8), Vec3.UnitY));
    }

    [Fact]
    public void Saved_foundations_are_drawn_as_concrete_boxes_below_the_column_node()
    {
        var d = Reacao.Editor.Editing.ModelEdits.AddNode(2, 3, 1, 1).Apply(ModelDocument.Empty());
        d = Reacao.Editor.Editing.ModelEdits.AddNode(8, 3, 1, 2).Apply(d);
        // Sapata 2 × 1,6 × 0,6 girada 90°, centro 0,1 m em +Y; bloco de 4 estacas φ 0,4 no nó 2.
        var footing = new Foundation(1, FoundationKind.Footing, [new FoundationColumn(1, 0.4, 0.2)], 2.0, 1.6, 0.6, 0.05, 25000)
            { Rotation = Math.PI / 2, OffsetY = 0.1, SoilPressure = 300 };
        var cap = new Foundation(2, FoundationKind.PileCap, [new FoundationColumn(2, 0.4, 0.2)], 2.0, 2.0, 0.8, 0.05, 25000)
            { Piles = [new(-0.6, -0.6), new(0.6, -0.6), new(0.6, 0.6), new(-0.6, 0.6)], PileDiameter = 0.4, PileCapacity = 600 };
        d = d with { Foundations = [footing, cap] };

        var scene = SceneModel.Build(d);
        var box = scene.FoundationFaces.Where(f => f.SolidId == 1).ToList();
        Assert.Equal(6, box.Count);
        var pts = box.SelectMany(f => f.Corners).ToList();
        // Girada 90°: a (2 m) em Y, b (1,6 m) em X; topo na cota do nó, fundo h abaixo.
        Assert.Equal((1.2, 2.8, 2.1, 4.1, 0.4, 1.0), (pts.Min(p => p.X), pts.Max(p => p.X), pts.Min(p => p.Y), pts.Max(p => p.Y), pts.Min(p => p.Z), pts.Max(p => p.Z)),
            new TupleComparer());
        // Cantos anti-horários vistos de fora: a normal de cada face aponta para longe do centro da caixa.
        var center = new Vec3(2, 3.1, 0.7);
        Assert.All(box, f => Assert.True(Vec3.Dot(Vec3.Cross(f.Corners[1] - f.Corners[0], f.Corners[2] - f.Corners[0]), f.Corners[0] - center) > 0));

        // Bloco: caixa + 4 estacas de 8 lados (topo, fundo e 8 laterais cada).
        Assert.Equal(6 + 4 * 10, scene.FoundationFaces.Count(f => f.SolidId == 2));
        Assert.Equal(1 - 0.8 - SceneModel.PileStub, scene.FoundationFaces.Where(f => f.SolidId == 2).SelectMany(f => f.Corners).Min(p => p.Z), 9);

        // Na malha 3D vão como concreto e não respondem ao clique: o raio de cima passa pela sapata.
        var mesh = SceneMesh.Build(scene);
        Assert.Equal(new[] { 1, 2 }, mesh.Groups.Where(g => g.Kind == FaceKind.Foundation).Select(g => g.Id).Distinct());
        Assert.All(mesh.Groups.Where(g => g.Kind == FaceKind.Foundation), g => Assert.True(g.Concrete));
        Assert.Null(mesh.Pick(new Vec3(2, 3.1, 10), -Vec3.UnitZ));
    }

    [Fact]
    public void Sloped_footing_is_drawn_with_its_ramps()
    {
        // 2,0 × 1,6 com h0 = 0,3 na borda e h = 0,6 no pilar 0,4 × 0,2, folga de 0,05: topo de 0,5 × 0,3 na cota do nó.
        var footing = new Foundation(1, FoundationKind.Footing, [new FoundationColumn(1, 0.4, 0.2)], 2.0, 1.6, 0.6, 0.05, 25000)
            { SoilPressure = 300, EdgeHeight = 0.3, TopMargin = 0.05 };
        var d = Reacao.Editor.Editing.ModelEdits.AddNode(0, 0, 0, 1).Apply(ModelDocument.Empty()) with { Foundations = [footing] };
        var faces = SceneModel.Build(d).FoundationFaces;
        var pts = faces.SelectMany(f => f.Corners).ToList();
        Assert.Equal(-0.6, pts.Min(p => p.Z), 9);
        var top = pts.Where(p => p.Z > -1e-9).ToList();
        Assert.Equal((0.25, 0.15), (Math.Round(top.Max(p => p.X), 9), Math.Round(top.Max(p => p.Y), 9)));
        Assert.Contains(pts, p => Math.Abs(p.X - 1) < 1e-9 && Math.Abs(p.Z + 0.3) < 1e-9);
        var center = new Vec3(0, 0, -0.4);
        Assert.All(faces, f => Assert.True(Vec3.Dot(Vec3.Cross(f.Corners[1] - f.Corners[0], f.Corners[2] - f.Corners[0]), f.Corners[0] - center) > 0));
    }

    private sealed class TupleComparer : IEqualityComparer<(double, double, double, double, double, double)>
    {
        public bool Equals((double, double, double, double, double, double) a, (double, double, double, double, double, double) b) =>
            new[] { a.Item1 - b.Item1, a.Item2 - b.Item2, a.Item3 - b.Item3, a.Item4 - b.Item4, a.Item5 - b.Item5, a.Item6 - b.Item6 }.All(x => Math.Abs(x) < 1e-9);

        public int GetHashCode((double, double, double, double, double, double) t) => 0;
    }

    [Fact]
    public void Gpu_frame_skips_member_faces_and_picks_through_the_mesh()
    {
        var scene = BeamAndWall();
        var cam = new Camera();
        cam.SetOrientation(ViewOrientation.Front);
        cam.Fit(scene.Bounds, 800, 600);
        var frame = FrameBuilder.Build(scene, cam, 800, 600, new DisplayOptions { GpuBodies = true });
        Assert.DoesNotContain(frame.Body, b => b is FacePrim { Kind: FaceKind.Member });
        Assert.All(frame.Grid, l => Assert.NotNull(l.World));

        var mesh = SceneMesh.Build(scene);
        frame.SurfacePick = p =>
        {
            var (o, d) = cam.Ray(p, 800, 600);
            return mesh.Pick(o, d) is { } h ? new PickHit(h.Kind == FaceKind.Member ? PickKind.Member : PickKind.Shell, h.Id) : null;
        };
        // Um pouco abaixo do eixo da viga (fora da tolerância do eixo), ainda na face dela.
        var at = cam.Project(new Vec3(4, 0, 2.8), 800, 600).Screen;
        Assert.Equal(new PickHit(PickKind.Member, 1), frame.Pick(at));
        Assert.Equal(new PickHit(PickKind.Shell, 7), frame.Pick(cam.Project(new Vec3(4, 2, 5), 800, 600).Screen));
    }

    [Fact]
    public void Concave_plate_from_polygons_covers_its_area()
    {
        // Chapa em L no plano XZ (6 cantos, côncava): 2 × 1 + 1 × 1 = 3 m².
        Vec3[] l = [new(0, 0, 0), new(2, 0, 0), new(2, 0, 1), new(1, 0, 1), new(1, 0, 2), new(0, 0, 2)];
        var mesh = SceneMesh.FromPolygons([(5, l)], [new MeshLine(0, LineKind.Member, new Vec3(0, -1, 0), new Vec3(0, -3, 0))]);
        var g = Assert.Single(mesh.Groups);
        Assert.Equal(5, g.Id);
        var area = 0.0;
        Vec3 P(int k) => new(mesh.Triangles[k * 6], mesh.Triangles[k * 6 + 1], mesh.Triangles[k * 6 + 2]);
        for (var v = g.First; v < g.First + g.Count; v += 3)
            area += Vec3.Cross(P(v + 1) - P(v), P(v + 2) - P(v)).Length / 2;
        Assert.Equal(3, area, 6);
        Assert.Single(mesh.Lines);
        Assert.True(mesh.Bounds.Min.Y <= -3); // a caixa inclui as barras
        Assert.Equal(5, mesh.Pick(new Vec3(1.5, -5, 0.5), Vec3.UnitY)!.Value.Id);
        Assert.Null(mesh.Pick(new Vec3(1.5, -5, 1.5), Vec3.UnitY)); // no recorte do L
    }
}
