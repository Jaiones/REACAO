using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Reacao.App.Localization;
using Reacao.App.Settings;
using Reacao.App.ViewModels;
using Reacao.App.Views;
using Reacao.App.Views.Controls;
using Reacao.Codes.Nbr;
using Xunit;

namespace Reacao.App.Tests;

// Tela de vento com mapa, situação do terreno, aberturas e figuras de ajuda.
public sealed class WindHelpTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private Reacao.App.ViewModels.Panes.WindViewModel Open()
    {
        _s.Vm.Session.OpenJson(WindAssistantTests.Shed());
        Assert.True(_s.Vm.Registry.Run("loads.wind"));
        return _s.Vm.Wind!;
    }

    [Theory]
    [InlineData(-49.12, -5.37, "PA")] // Marabá
    [InlineData(-46.63, -23.55, "SP")] // São Paulo
    [InlineData(-51.23, -30.03, "RS")] // Porto Alegre
    [InlineData(-47.88, -15.79, "DF")] // Brasília
    [InlineData(-30.0, -10.0, null)] // Atlântico
    public void Map_finds_the_state_of_a_point(double lon, double lat, string? uf) => Assert.Equal(uf, BrazilMap.StateAt(lon, lat));

    // Prédio montado pela tela (02/01/2027): o V0 chega vazio e o usuário precisa saber onde clicar. A lista de capitais
    // marca o ponto e lê o V0 como o clique; toda capital cai dentro das isopletas (o contorno dos estados, grosseiro no
    // litoral, deixa Belém, Salvador, Rio e outras fora: o nome vem da lista).
    [Fact]
    public void Every_capital_marks_its_state_and_reads_v0()
    {
        var w = Open();
        Assert.Equal("", w.V0 ?? "");
        Assert.Equal(27, w.Capitals.Count);
        foreach (var c in w.Capitals)
        {
            w.Capital = c;
            Assert.Equal(c.Value, w.MapMarker);
            Assert.StartsWith(c.Label + ", latitude", w.MapPlace, StringComparison.Ordinal);
            var v0 = Nbr6123.Edition2023.BasicSpeedAt(c.Value.Lon, c.Value.Lat);
            Assert.True(v0 is not null, c.Label);
            Assert.Equal(v0!.Value.ToString("0.#", _s.L.Culture), w.V0);
        }
    }

    [Fact]
    public void Click_on_the_map_marks_the_place()
    {
        var w = Open();
        w.PickMapCommand.Execute((-49.12, -5.37));
        Assert.Equal((-49.12, -5.37), w.MapMarker);
        var v0 = Nbr6123.Edition2023.BasicSpeedAt(-49.12, -5.37)!.Value;
        Assert.Equal(v0.ToString("0.#", _s.L.Culture), w.V0);
        Assert.Equal($"PA, latitude -5,37°, longitude -49,12° · V0 ≈ {w.V0} m/s pelo mapa (confira na norma)", w.MapPlace);
        w.PickMapCommand.Execute((-30.0, -10.0));
        Assert.Equal(_s.L["wind.map.outside"], w.MapPlace);
        Assert.Equal(v0.ToString("0.#", _s.L.Culture), w.V0); // fora do mapa não mexe no V0

        // Edição de 1988 sem mapa digitalizado: marca o local e deixa o V0 digitado.
        w.Edition = w.Editions.Single(e => e.Value == "NBR6123:1988");
        w.V0 = "33";
        w.PickMapCommand.Execute((-49.12, -5.37));
        Assert.Equal("33", w.V0);
        Assert.Equal("PA, latitude -5,37°, longitude -49,12°", w.MapPlace);
    }

    [Fact]
    public void Slope_computes_s1_and_typing_another_value_switches_to_custom()
    {
        var w = Open();
        Assert.Equal("flat", w.S1Mode!.Value); // S1 = 1 gravado
        w.S1Mode = w.S1Modes.Single(m => m.Value == "slope");
        Assert.True(w.IsSlope);
        w.SlopeZ = "10";
        w.SlopeD = "40";
        w.SlopeTheta = "20";
        var expected = Nbr6123.Edition2023.S1Slope(10, 40, 20).Value;
        Assert.Equal(expected.ToString("0.###", _s.L.Culture), w.S1);
        Assert.True(expected > 1);

        w.S1Mode = w.S1Modes.Single(m => m.Value == "valley");
        Assert.Equal(Nbr6123.Edition2023.S1ProtectedValley().Value.ToString("0.###", _s.L.Culture), w.S1);
        w.S1 = "1,1";
        Assert.Equal("custom", w.S1Mode!.Value);
        Assert.Equal("s1.custom", w.S1Figure);
    }

    [Fact]
    public void Openings_fill_the_cpi_and_typed_values_are_recognized()
    {
        var w = Open();
        Assert.Equal("two", w.CpiPreset!.Value); // padrão 0,2; -0,3
        w.CpiPreset = w.CpiPresets.Single(p => p.Value == "four");
        Assert.Equal("-0,3; 0,0", w.Cpi);
        Assert.Equal("cpi.four", w.CpiFigure);
        w.Cpi = "0,8; -0,3";
        Assert.Equal("custom", w.CpiPreset!.Value);
        w.Cpi = "0,2; -0,3";
        Assert.Equal("two", w.CpiPreset!.Value);
    }

    [Fact]
    public void Each_option_has_its_figure_and_help()
    {
        var w = Open();
        foreach (var c in w.Categories)
        {
            w.Category = c;
            Assert.Equal("category." + c.Value, w.CategoryFigure);
            Assert.NotEqual("wind.help.category." + c.Value, w.CategoryHelp);
        }

        foreach (var c in w.Classes)
        {
            w.BuildingClass = c;
            Assert.NotEqual("wind.help.class." + (c.Value ?? "auto"), w.ClassHelp);
        }

        foreach (var m in w.S1Modes)
        {
            w.S1Mode = m;
            Assert.NotEqual("wind.help.s1." + m.Value, w.S1Help);
        }
    }
}

public class WindHelpViewTests
{
    [AvaloniaFact]
    public void Wind_view_draws_map_and_figures()
    {
        var dir = Path.Combine(Path.GetTempPath(), "reacao-ui-" + Guid.NewGuid().ToString("N"));
        var vm = new MainWindowViewModel(Localizer.Instance, new UserSettingsStore(Path.Combine(dir, "settings.json")), (App)Application.Current!);
        var window = new MainWindow { DataContext = vm, Width = 1600, Height = 1100 };
        window.Show();
        vm.Session.OpenJson(WindAssistantTests.Shed());
        vm.Registry.Run("loads.wind");
        var w = vm.Wind!;
        w.PickMapCommand.Execute((-49.12, -5.37));
        w.S1Mode = w.S1Modes.Single(m => m.Value == "slope");
        w.SlopeZ = "10";
        w.SlopeD = "40";
        w.SlopeTheta = "20";
        w.Category = w.Categories.Single(c => c.Value == "IV");
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();

        var shots = Environment.GetEnvironmentVariable("REACAO_SCREENSHOTS");
        if (!string.IsNullOrEmpty(shots) && window.CaptureRenderedFrame() is { } frame)
        {
            Directory.CreateDirectory(shots);
            frame.Save(Path.Combine(shots, "vento-ajuda.png"), new PngBitmapEncoderOptions());
        }

        Assert.Single(window.GetVisualDescendants().OfType<BrazilMapView>());
        Assert.Equal(4, window.GetVisualDescendants().OfType<WindFigure>().Count());
        var texts = window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "").ToList();
        Assert.Contains(texts, t => t.StartsWith("PA, latitude -5,37°, longitude -49,12° · V0 ≈", StringComparison.Ordinal));
        Assert.Equal(BrazilMap.Isopleths.Count, Reacao.Codes.Wind.WindIsopleths.Edition2023.Isopleths.Count);
        Assert.NotEmpty(BrazilMap.Isopleths);
        Assert.Contains("Desnível d do talude (m)", texts);
        window.Close();
    }
}
