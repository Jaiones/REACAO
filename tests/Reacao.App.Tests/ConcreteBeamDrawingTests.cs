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

        // Faixas pelo cortante (estribo automático): um trecho cotado por faixa, contagem ⌊(fim − início)/s⌋.
        var bands = _s.Vm.ConcreteModule.StirrupBands;
        Assert.NotNull(bands);
        Assert.Equal(bands.Count > 1 ? bands.Count : 1, ConcreteElevationView.Zones(d, bands).Count);
        Assert.Equal("4 N9 c/13", ConcreteElevationView.Zones(d with { Result = d.Result with { Bars = [.. d.Result.Bars.Take(0), .. Enumerable.Repeat(d.Result.Bars[0], 8)] } },
            [(0, 0.52, 0.13), (0.52, 5.48, 0.16), (5.48, 6, 0.12)])[0].Text); // 52/13 = 4, como no Eberick
        Assert.Equal("32 N9 c/16", ConcreteElevationView.Zones(d with { Result = d.Result with { Bars = [.. Enumerable.Repeat(d.Result.Bars[0], 8)] } },
            [(0, 0.52, 0.13), (0.52, 5.64, 0.16), (5.64, 6, 0.12)])[1].Text);

        // Camada de cada posição, a mesma da saída para o Revit: na viga 20 × 50 as barras de baixo cabem na 1ª camada.
        var layers = _s.Vm.ConcreteModule.BarLayers;
        Assert.NotNull(layers);
        Assert.EndsWith(" (1c)", ConcreteElevationView.Callout(d.Result.Bars.First(b => b.Bottom), layers), StringComparison.Ordinal);
        Assert.Equal("2 N1 φ12.5 C=626 (1c/2c)", ConcreteElevationView.Callout(d.Result.Bars[0] with { Quantity = 2, Mark = "N1", Diameter = 0.0125, Length = 6.26 },
            new Dictionary<string, IReadOnlyList<int>> { ["N1"] = [1, 2] }));

        var view = new ConcreteElevationView { Detail = d, Bands = bands, Layers = layers };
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
