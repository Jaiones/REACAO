using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

// 5.4e: snaps de centro, tangente e prolongamento, na planta. Geometria elementar (tangente de um ponto externo a um
// círculo: cos α = r/d), sem cálculo de engenharia.
public class SnapCenterTangentExtensionTests
{
    private const double W = 800, H = 600;

    private static (Frame F, SceneModel Scene, Camera Cam) Plan()
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 4, 0, 0);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), SampleModels.W, SampleModels.Steel));
        m.SetLoadPanel(new LoadPanel(1, [new(0, 4, 0), new(4, 4, 0), new(4, 8, 0), new(0, 8, 0)]));
        var scene = SceneModel.Build(ModelBridge.FromModel(m));
        var cam = new Camera();
        cam.SetOrientation(ViewOrientation.Top);
        cam.Fit(new Bounds3(new Vec3(-6, -6, 0), new Vec3(16, 10, 0)), W, H);
        var options = new DisplayOptions
        {
            ShowProfiles = false,
            Underlay = new UnderlayGeometry([], []) { Circles = [new UnderlayCircle(new Vec3(10, 0, 0), 2)] },
        };
        return (FrameBuilder.Build(scene, cam, W, H, options), scene, cam);
    }

    private static SnapResult Resolve(Vec3 near, Vec3? previous = null)
    {
        var (f, scene, cam) = Plan();
        var at = cam.Project(near, W, H).Screen + new Vec2(2, 1);
        return Snapper.Resolve(at, f, scene, cam, WorkPlane.Horizontal(0), new SnapOptions { Grid = false }, previous)!.Value;
    }

    [Fact]
    public void Center_of_a_dwg_circle_and_of_a_load_panel()
    {
        var c = Resolve(new Vec3(10, 0, 0));
        Assert.Equal(SnapKind.Center, c.Kind);
        Assert.Equal(new Vec3(10, 0, 0), c.Point);
        var p = Resolve(new Vec3(2, 6, 0));
        Assert.Equal(SnapKind.Center, p.Kind);
        Assert.Equal(new Vec3(2, 6, 0), p.Point);
    }

    [Fact]
    public void Tangent_from_the_previous_point()
    {
        // De (10, 6) ao círculo de centro (10, 0) e r = 2: d = 6, φ = 90° e α = acos(2/6) = 70,53°; os pontos de
        // tangência ficam nos ângulos φ ± α, medidos no centro.
        var alpha = Math.Acos(2.0 / 6);
        var expected = new Vec3(10 + 2 * Math.Cos(Math.PI / 2 - alpha), 2 * Math.Sin(Math.PI / 2 - alpha), 0);
        var t = Resolve(expected, previous: new Vec3(10, 6, 0));
        Assert.Equal(SnapKind.Tangent, t.Kind);
        Assert.Equal(expected.X, t.Point.X, 9);
        Assert.Equal(expected.Y, t.Point.Y, 9);
        Assert.Equal(0, Vec3.Dot(t.Point - new Vec3(10, 0, 0), t.Point - new Vec3(10, 6, 0)), 9); // raio ⟂ tangente
    }

    [Fact]
    public void Extension_beyond_the_member_end_up_to_one_length()
    {
        var e = Resolve(new Vec3(6.5, 0, 0));
        Assert.Equal(SnapKind.Extension, e.Kind);
        Assert.Equal(0, e.Point.Y, 6);
        Assert.InRange(e.Point.X, 6.3, 6.7);
        Assert.Equal(SnapKind.Free, Resolve(new Vec3(-5, 0, 0)).Kind); // além de um comprimento: nada
    }
}
