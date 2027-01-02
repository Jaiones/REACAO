using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Reacao.App.Modules.Concreto;
using Reacao.Codes.Concrete;
using Xunit;

namespace Reacao.App.Tests;

// Elevação da viga no padrão de detalhamento usual (Eberick, imagem do João em 22/12): chamadas das barras, faixa de
// estribos cotada e estribo desdobrado. Viga biapoiada 20 × 50 de 6 m do ConcreteModuleTests.
public sealed class ConcreteBeamDrawingTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [AvaloniaFact]
    public void Beam_elevation_shows_callouts_stirrup_zone_and_unfolded_stirrup()
    {
        _s.Vm.Session.OpenJson(ConcreteModuleTests.Model());
        _s.Vm.RunAnalysisNow();
        _s.Vm.OpenConcreteElement(1);
        var run = _s.Vm.ConcreteModule!.BeamRun!;
        Assert.Equal([1], run.Spans.Select(x => x.Member));

        var bar = run.Bars[0] with { Bar = run.Bars[0].Bar with { Quantity = 2, Mark = "N1", Diameter = 0.0125, Length = 6.26 }, Layers = [1, 2] };
        Assert.Equal("2 N1 φ12.5 C=626 (1c/2c)", ConcreteElevationView.Callout(bar));
        Assert.Equal("2 N1 φ12.5 C=626 (U)", ConcreteElevationView.Callout(bar with { Side = true, Layers = [], Loop = true }));
        Assert.Equal("4 N5 c/13", ConcreteElevationView.Callout(new BeamRunStirrups(1, 0, 0.52, 0.13, false, [("N5", 4)])));
        Assert.Equal("4 N5 + 4 N6 c/13", ConcreteElevationView.Callout(new BeamRunStirrups(1, 0, 0.52, 0.13, false, [("N5", 4), ("N6", 4)])));
        Assert.Equal("40 N5 φ5.0 C=127", ConcreteElevationView.Callout(new BeamStirrupShape("N5", 0.005, 40, 0.15, 0.45, 1.27)));

        var view = new ConcreteElevationView { Run = run, Selected = 1 };
        var w = new Window { Width = 900, Height = 600, Content = new ScrollViewer { Content = view } };
        w.Show();
        Assert.True(view.DesiredSize.Height >= 20 + 2 * 30 + 36); // ao menos uma linha de barras em cada face
        var shots = Environment.GetEnvironmentVariable("REACAO_SCREENSHOTS");
        if (!string.IsNullOrEmpty(shots) && w.CaptureRenderedFrame() is { } frame)
        {
            Directory.CreateDirectory(shots);
            frame.Save(Path.Combine(shots, "concreto-elevacao-viga.png"), new PngBitmapEncoderOptions());
        }

        w.Close();
    }
}
