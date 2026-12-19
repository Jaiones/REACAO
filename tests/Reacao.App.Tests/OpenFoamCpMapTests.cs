using Reacao.Core.Model;
using Reacao.Editor.Results;
using Reacao.OpenFoam;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Cp do túnel virtual pintado sobre os panos nas vistas do modelo (opção "Cp no modelo" da tela do OpenFOAM).</summary>
public sealed class OpenFoamCpMapTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public void Cp_on_model_paints_the_load_panels_in_the_views_and_turns_off()
    {
        _s.Vm.Session.OpenJson(OpenFoamFlowScreenTests.ShedWithWind());
        _s.Vm.OpenOpenFoam();
        var f = _s.Vm.OpenFoam!;
        // Galpão 40 × 20 m do teste do vento: fachada y = 0 (pano 1) a barlavento e água y de 0 a 10 (pano 5).
        var plane = new FlowPlane("h", [new(-5, -5, 3), new(45, 25, 3), new(-5, 25, 3), new(45, -5, 3)],
            [new(10, 0, 0), new(10, 0, 0), new(10, 0, 0), new(10, 0, 0)]);
        f.Flow = new FlowField(90, plane, plane, new SurfacePressure([new(20, 0, 3), new(20, 5, 7)], [0.8, -1.1]));
        Assert.Null(_s.Vm.ResultsView.WindMap);

        f.ShowCpOnModel = true;
        var map = _s.Vm.ResultsView.WindMap!;
        Assert.Equal(ShellMapQuantity.Cp, map.Quantity);
        Assert.Equal((-1.1, 0.8), (map.Min, map.Max));
        Assert.Equal(new[] { 1, 5 }, map.Faces.Select(x => x.ShellId).Distinct().Order());
        var frame = _s.Vm.Views[0].BuildFrame(1000, 700);
        Assert.Same(map, frame.Map);
        Assert.NotEmpty(frame.Body.OfType<Reacao.Editor.Scene.MapFacePrim>());

        f.ShowCpOnModel = false;
        Assert.Null(_s.Vm.ResultsView.WindMap);
        Assert.Null(_s.Vm.Views[0].BuildFrame(1000, 700).Map);
    }
}
