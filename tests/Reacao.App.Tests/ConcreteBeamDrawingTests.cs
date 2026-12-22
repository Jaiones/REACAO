using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Reacao.App.Modules.Concreto;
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
        var d = _s.Vm.ConcreteModule!.Detail!;

        var first = d.Result.Bars[0];
        Assert.Equal($"{first.Quantity} {first.Mark} φ{first.Diameter * 1000:0.0} C={Math.Round(first.Length * 100):0}".Replace(',', '.'),
            ConcreteElevationView.Callout(first));
        var (zone, callout) = ConcreteElevationView.Stirrups(d);
        var mark = $"N{d.Result.Bars.Count + 1}";
        Assert.StartsWith($"{d.Result.StirrupCount} {mark} c/", zone, StringComparison.Ordinal);
        Assert.Contains(" C=", callout, StringComparison.Ordinal);

        var view = new ConcreteElevationView { Detail = d };
        var w = new Window { Width = 900, Height = 600, Content = new ScrollViewer { Content = view } };
        w.Show();
        Assert.True(view.DesiredSize.Height >= 20 + d.Result.Bars.Count * 30 + 36); // uma linha por posição, sem cortar
        var shots = Environment.GetEnvironmentVariable("REACAO_SCREENSHOTS");
        if (!string.IsNullOrEmpty(shots) && w.CaptureRenderedFrame() is { } frame)
        {
            Directory.CreateDirectory(shots);
            frame.Save(Path.Combine(shots, "concreto-elevacao-viga.png"), new PngBitmapEncoderOptions());
        }

        w.Close();
    }
}
