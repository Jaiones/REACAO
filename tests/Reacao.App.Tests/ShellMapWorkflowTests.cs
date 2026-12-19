using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.App.Tests;

// 7.1c: o botão Mapas liga o mapa das cascas e as vistas pintam as faces pela escala.
public sealed class ShellMapWorkflowTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private static string Strip()
    {
        var m = new StructuralModel();
        var concrete = new Material("C30", 27e6, 0, 11.25e6);
        for (var i = 0; i <= 2; i++)
        {
            m.AddNode(2 * i + 1, i, 0, 0);
            m.AddNode(2 * i + 2, i, 1, 0);
        }

        for (var i = 0; i < 2; i++)
            m.AddShell(new ShellElement(i + 1, m.GetNode(2 * i + 1), m.GetNode(2 * i + 3), m.GetNode(2 * i + 4), m.GetNode(2 * i + 2), 0.2, concrete));
        foreach (var id in new[] { 1, 2 })
            m.AddSupport(new Support(m.GetNode(id), [true, true, true, true, true, true]));
        var lc = new LoadCase("P");
        lc.Add(new NodalLoad(m.GetNode(5), Fz: -5));
        lc.Add(new NodalLoad(m.GetNode(6), Fz: -5));
        m.AddLoadCase(lc);
        return ModelFile.ToJson(m);
    }

    [Fact]
    public void Maps_button_toggles_the_displacement_map_and_the_menu_picks_a_force()
    {
        _s.Vm.Session.OpenJson(Strip());
        _s.Vm.RunAnalysisNow();
        Assert.True(_s.Vm.Registry.Run("results.maps"));
        var map = _s.Vm.ResultsView.Overlay!.Map!;
        Assert.Equal(ShellMapQuantity.Displacement, map.Quantity);
        Assert.Equal(2, map.Faces.Count);

        var frame = FrameBuilder.Build(_s.Vm.ResultsView.Scene, new Camera(), 800, 600, new DisplayOptions { Results = _s.Vm.ResultsView.Overlay });
        Assert.Equal(2, frame.Body.OfType<MapFacePrim>().Count());
        Assert.DoesNotContain(frame.Body.OfType<FacePrim>(), f => f.Kind == FaceKind.Shell); // o mapa toma o lugar das cascas

        _s.Vm.ShellMapMenu().Single(i => i.Label == "Mapa: Mx").Run();
        Assert.Equal(ShellMapQuantity.Mx, _s.Vm.ResultsView.Overlay!.Map!.Quantity);
        Assert.True(_s.Vm.Registry.Run("results.maps")); // desliga
        Assert.Null(_s.Vm.ResultsView.Overlay!.Map);
    }
}
