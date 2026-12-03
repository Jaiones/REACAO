using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

// Gerador de eixos e níveis (item 12 da avaliação) e o desenho dos eixos.
public class ReferenceGeneratorTests
{
    [Fact]
    public void Spacings_accept_repetitions_and_decimal_comma()
    {
        var (s, e) = ReferenceGenerator.ParseSpacings("3x6 5 2x4,5");
        Assert.Null(e);
        Assert.Equal([6, 6, 6, 5, 4.5, 4.5], s);
        Assert.Equal([0, 6, 12, 18, 23, 27.5, 32], ReferenceGenerator.Positions(0, s!));
        Assert.Empty(ReferenceGenerator.ParseSpacings("").Spacings!);
        Assert.NotNull(ReferenceGenerator.ParseSpacings("3x").Error);
        Assert.NotNull(ReferenceGenerator.ParseSpacings("-2").Error);
    }

    [Fact]
    public void Names_follow_the_style()
    {
        Assert.Equal(["A", "B", "Z", "AA", "AB"], new[] { 0, 1, 25, 26, 27 }.Select(i => ReferenceGenerator.Name(NamingStyle.Letters, i, "A")));
        Assert.Equal("D", ReferenceGenerator.Name(NamingStyle.Letters, 1, "C"));
        Assert.Equal("12", ReferenceGenerator.Name(NamingStyle.Numbers, 2, "10"));
        Assert.Equal("Pav 3", ReferenceGenerator.Name(NamingStyle.Prefixed, 2, "1", "Pav "));
        var levels = ReferenceGenerator.Levels([0, 3, 6], NamingStyle.Prefixed, "1", "Pav ", "Térreo");
        Assert.Equal(["Térreo", "Pav 2", "Pav 3"], levels.Select(l => l.Name));
    }

    [Fact]
    public void Edit_replaces_axes_and_levels_and_rejects_repeated_names()
    {
        var h = new DocumentHistory(ModelBridge.FromModel(SampleModels.Frame()));
        var axes = ReferenceGenerator.Axes(true, [0, 5], -1, 1, NamingStyle.Numbers, "1");
        Assert.True(h.Execute(ReferenceGenerator.SetReferences(axes, [new Level("Topo", 3), new Level("Base", 0)])));
        Assert.Equal(["Base", "Topo"], h.Current.Levels.Select(l => l.Name)); // em ordem de cota
        Assert.Equal("Topo", ReferenceGenerator.LevelAt(h.Current, 3));
        Assert.Throws<InvalidOperationException>(() =>
            h.Execute(ReferenceGenerator.SetReferences([new GridAxis("1", 0, 0, 0, 1), new GridAxis("1", 1, 0, 1, 1)], [])));
        Assert.True(h.Undo());
        Assert.Empty(h.Current.GridAxes);
    }

    [Fact]
    public void Axes_are_drawn_and_their_crossings_attract_the_cursor()
    {
        var d = ModelBridge.FromModel(SampleModels.Frame()) with
        {
            GridAxes = [new GridAxis("1", 0, -2, 0, 2), new GridAxis("2", 5, -2, 5, 2), new GridAxis("A", -1, 1.5, 6, 1.5)],
        };
        var scene = SceneModel.Build(d);
        var cam = new Camera();
        cam.SetOrientation(ViewOrientation.Top);
        cam.Fit(new Bounds3(new Vec3(-2, -3, 0), new Vec3(7, 3, 3)), 800, 600);
        var f = FrameBuilder.Build(scene, cam, 800, 600);
        Assert.Equal(3, f.GridAxes.Count);
        Assert.Equal(2, f.AxisCrossings.Count); // 1×A e 2×A

        var c = f.AxisCrossings.Single(x => Math.Abs(x.World.X - 5) < 1e-9);
        var r = Snapper.Resolve(c.Screen + new Vec2(2, 1), f, scene, cam, WorkPlane.Horizontal(0), new SnapOptions { Snap = true })!.Value;
        Assert.Equal(SnapKind.Grid, r.Kind);
        Assert.Equal(5, r.Point.X, 6);
        Assert.Equal(1.5, r.Point.Y, 6);
    }
}
