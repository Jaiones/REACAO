using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

// Escala de cores da deformada e sonda ao passar o mouse sobre ela (sem cálculo novo: os deslocamentos são os do motor).
public class DeformedColorTests
{
    [Fact]
    public void Color_scale_goes_from_blue_to_red()
    {
        Assert.Equal(0xFF2B4BD8u, ColorScale.Of(0));
        Assert.Equal(0xFFE5383Bu, ColorScale.Of(1));
        Assert.Equal(0xFF3CC84Au, ColorScale.Of(0.5));
        Assert.Equal(ColorScale.Of(1), ColorScale.Of(7)); // fora da faixa fica no extremo
        Assert.Equal([0, 2.5, 5, 7.5, 10], ColorScale.Ticks(10));
    }

    [Fact]
    public void Deformed_shape_carries_the_real_displacements_and_can_be_probed()
    {
        var doc = ModelBridge.FromModel(SampleModels.Frame());
        var set = AnalysisRunner.Run(doc, 1, TestContext.Current.CancellationToken);
        var state = set.States[0];
        var scene = SceneModel.Build(doc);
        var scale = ResultSampler.AutoDeformedScale(scene, state);
        var overlay = ResultSampler.Build(scene, state, scale, DiagramQuantity.None, false);

        var beam = overlay.Deformed.Single(d => d.MemberId == 2);
        Assert.Equal(ResultSampler.DeformedSamples + 1, beam.Displacements.Count);
        // Deslocamento real no meio da viga = o do motor, sem o exagero do desenho.
        var mid = ResultSampler.DisplacementAt(state, 2, 2.5)!.Value;
        Assert.Equal(mid.Z, beam.Displacements[ResultSampler.DeformedSamples / 2].Z, 12);
        Assert.Equal(overlay.Deformed.SelectMany(d => d.Displacements).Max(u => u.Length), overlay.MaxDisplacement, 12);

        var cam = new Camera();
        cam.SetOrientation(ViewOrientation.Front);
        cam.Fit(scene.Bounds, 800, 600);
        var f = FrameBuilder.Build(scene, cam, 800, 600, new DisplayOptions { Results = overlay });
        Assert.Equal(overlay.MaxDisplacement, f.DeformedMax);
        var trace = f.DeformedTraces.Single(t => t.MemberId == 2);
        var p = trace.Points[ResultSampler.DeformedSamples / 2];

        // Cursor em cima do meio da viga deformada: a barra 2 e a fração 0,5.
        var hit = FrameBuilder.PickDeformed(f, p + new Vec2(0, 2))!.Value;
        Assert.Equal(2, hit.MemberId);
        Assert.Equal(0.5, hit.T, 2);
        Assert.Null(FrameBuilder.PickDeformed(f, p + new Vec2(0, 40)));
    }
}
