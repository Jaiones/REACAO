using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// 3D leve nas treliças (tela de 08/12, item 2): concordâncias em poucas cordas e barras pequenas na tela como caixa.
/// Num galpão de 984 barras de cantoneira, o quadro caiu de 28 mil faces (~130 ms) para ~3 mil (~12 ms).
/// </summary>
public sealed class ProfileDrawingTests
{
    private static CatalogProfile First(ProfileShape shape) => ProfileCatalogs.All.SelectMany(c => c.Profiles).First(p => p.Shape == shape);

    private static double Area(IReadOnlyList<(double U, double V)> p) =>
        0.5 * Math.Abs(p.Select((a, i) => a.U * p[(i + 1) % p.Count].V - p[(i + 1) % p.Count].U * a.V).Sum());

    [Fact]
    public void Fillets_become_a_few_chords_keeping_the_shape()
    {
        foreach (var (shape, max) in new[] { (ProfileShape.Angle, 20), (ProfileShape.ParallelFlangeI, 28) })
        {
            var o = ProfileOutline.FromCatalog(First(shape))!;
            var full = o.Loops[0].Points;
            var draw = o.DrawLoops[0].Points;
            Assert.True(draw.Count <= max, $"{shape}: {draw.Count} pontos");
            Assert.True(full.Count > draw.Count);
            Assert.True(Math.Abs(Area(full) - Area(draw)) < Area(full) * 0.03, $"{shape}: área {Area(full)} → {Area(draw)}");
        }
    }

    [Fact]
    public void Far_truss_members_are_drawn_as_boxes()
    {
        var l = First(ProfileShape.Angle).ToCoreSection();
        var m = new StructuralModel();
        for (var i = 0; i <= 40; i++)
            m.AddNode(i + 1, i, 0, 0);
        for (var i = 1; i <= 40; i++)
            m.AddMember(new Member(i, m.GetNode(i), m.GetNode(i + 1), l, SampleModels.Steel));
        var scene = SceneModel.Build(ModelBridge.FromModel(m));
        var cam = new Camera();
        cam.SetOrientation(ViewOrientation.Isometric);
        cam.Fit(scene.Bounds, 800, 600);
        var far = FrameBuilder.Build(scene, cam, 800, 600).Body.OfType<FacePrim>().Count();
        Assert.True(far <= 40 * 3, $"{far} faces");

        cam.ViewHeight = 0.3; // de perto: o contorno (simplificado) volta
        var near = FrameBuilder.Build(scene, cam, 800, 600).Body.OfType<FacePrim>().Where(f => f.Points.Length > 0).ToList();
        Assert.Contains(near, f => f.Holes is null && f.Points.Length > 4); // tampa com o contorno da cantoneira
    }
}
