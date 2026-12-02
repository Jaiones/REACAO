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
using Xunit;

namespace Reacao.App.Tests;

/// <summary>
/// A janela de verdade, sem tela (Avalonia.Headless com Skia). Se a variável REACAO_SCREENSHOTS apontar uma pasta,
/// as capturas são gravadas lá em PNG.
/// </summary>
public class HeadlessWindowTests
{
    private static (MainWindow window, MainWindowViewModel vm, string dir) Open(UserSettings? settings = null)
    {
        var dir = Path.Combine(Path.GetTempPath(), "reacao-ui-" + Guid.NewGuid().ToString("N"));
        var store = new UserSettingsStore(Path.Combine(dir, "settings.json"));
        if (settings is not null)
            store.Save(settings);
        var vm = new MainWindowViewModel(Localizer.Instance, store, (App)Application.Current!);
        var window = new MainWindow { DataContext = vm, Width = 1600, Height = 940 };
        window.Show();
        Dispatch();
        return (window, vm, dir);
    }

    private static void Dispatch()
    {
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }

    private static WriteableBitmap Capture(Window w, string? name)
    {
        Dispatch();
        var frame = w.CaptureRenderedFrame() ?? throw new InvalidOperationException("Sem quadro");
        var dir = Environment.GetEnvironmentVariable("REACAO_SCREENSHOTS");
        if (!string.IsNullOrEmpty(dir) && name is not null)
        {
            Directory.CreateDirectory(dir);
            frame.Save(Path.Combine(dir, name + ".png"), new PngBitmapEncoderOptions());
        }
        return frame;
    }

    private static IEnumerable<string> Texts(Visual root) =>
        root.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "");

    private static unsafe uint Pixel(WriteableBitmap bmp, int x, int y)
    {
        using var fb = bmp.Lock();
        return *(uint*)((byte*)fb.Address + y * fb.RowBytes + x * 4);
    }

    [AvaloniaFact]
    public void Window_opens_with_ribbon_panes_and_status_bar()
    {
        var (w, vm, _) = Open(new UserSettings());
        vm.Ribbon.Select(Commands.RibbonTab.Results);
        Capture(w, "janela-resultados-escuro");
        var texts = Texts(w).ToList();
        var missing = new[] { "Reação", "Arquivo", "Modelo", "Cargas", "Análise", "Resultados", "Vista",
                     "Diagramas", "Sonda", "Aço NBR 8800", "v0.4", "Projeto", "Propriedades", "Nada selecionado",
                     "ELEMENTOS", "Grade", "Snap", "Sem resultados", "PT-BR" }.Except(texts).ToList();
        Assert.True(missing.Count == 0, "Textos ausentes: " + string.Join(", ", missing));
        w.Close();
    }

    [AvaloniaFact]
    public void Language_switch_updates_the_window_live()
    {
        var (w, vm, _) = Open(new UserSettings());
        vm.Registry.Run("app.language");
        Dispatch();
        var texts = Texts(w).ToList();
        Assert.Contains("Analysis", texts);
        Assert.Contains("Properties", texts);
        Assert.Contains("Nothing selected", texts);
        Assert.DoesNotContain("Análise", texts);
        Capture(w, "janela-modelo-en");
        vm.Registry.Run("app.language");
        Dispatch();
        Assert.Contains("Análise", Texts(w));
        w.Close();
    }

    [AvaloniaFact]
    public void Theme_switch_changes_the_background()
    {
        var (w, vm, _) = Open(new UserSettings());
        var dark = Pixel(Capture(w, null), 5, 60);
        vm.Registry.Run("app.theme");
        var light = Pixel(Capture(w, "janela-modelo-claro"), 5, 60);
        Assert.NotEqual(dark, light);
        vm.Registry.Run("app.theme");
        Assert.Equal(Avalonia.Styling.ThemeVariant.Dark, Application.Current!.RequestedThemeVariant);
        w.Close();
    }

    [AvaloniaFact]
    public void Hiding_future_features_removes_the_version_badges()
    {
        var (w, vm, _) = Open(new UserSettings());
        vm.Ribbon.Select(Commands.RibbonTab.Results);
        Dispatch();
        Assert.Contains("v0.4", Texts(w));
        vm.Registry.Run("app.futureFeatures");
        Dispatch();
        Assert.DoesNotContain("v0.4", Texts(w));
        w.Close();
    }
}
