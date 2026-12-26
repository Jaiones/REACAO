using Reacao.Editor.Results;
using Xunit;

namespace Reacao.App.Tests;

// Escala de cores da deformada e sonda sobre o pórtico deformado (pedido do João em 03/12).
public sealed class DeformedProbeTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Hovering_the_deformed_frame_shows_the_displacement_of_that_point()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.RunAnalysisNow();
        var v = _s.Vm.ActiveView!;
        Assert.True(v.Results!.ColorScale);
        var f = v.BuildFrame(1200, 800);
        Assert.True(f.DeformedMax > 0);
        Assert.NotEmpty(f.DeformedTraces);

        // Cursor sobre o ponto de maior deslocamento da deformada.
        var trace = f.DeformedTraces.MaxBy(t => t.Magnitudes.Max())!;
        var i = Array.IndexOf(trace.Magnitudes, trace.Magnitudes.Max());
        v.PointerMoved(trace.Points[i], f);

        Assert.NotNull(v.DeformedProbe);
        Assert.Equal(trace.MemberId, v.DeformedProbe!.Value.MemberId);
        Assert.StartsWith($"Barra {trace.MemberId} · x = ", v.HoverText, StringComparison.Ordinal);
        Assert.Contains("|u| = ", v.HoverText);
        Assert.Contains(" mm", v.HoverText);
        var u = v.Results.DisplacementMagnitude(trace.MemberId, v.DeformedProbe.Value.X)!.Value;
        Assert.Equal(trace.Magnitudes[i], u, 4);

        // Longe da deformada, a sonda sai.
        v.PointerMoved(new Reacao.Editor.Scene.Vec2(3, 3), f);
        Assert.Null(v.DeformedProbe);
        Assert.Same(f, v.BuildFrame(1200, 800)); // passar o mouse não refaz o quadro

        // Sem a escala de cores, a deformada volta à cor única; a sonda continua.
        v.Results.ColorScale = false;
        Assert.False(v.Results.ColorScale);
        v.PointerMoved(trace.Points[i], f);
        Assert.NotNull(v.DeformedProbe);
    }
}
