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

// Tela pequena (pedido do coordenador, 26/12): 1366 × 768 a 100 %, 125 % e 150 % do Windows dão, tirando a barra de
// tarefas, cerca de 1366 × 728, 1093 × 582 e 911 × 480 pontos. Com REACAO_SCREENSHOTS, cada aba e cada módulo vira imagem.
public sealed class SmallScreenTests
{
    private static void Dispatch()
    {
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }

    private static void Shot(Window w, string name)
    {
        var dir = Environment.GetEnvironmentVariable("REACAO_SCREENSHOTS");
        if (string.IsNullOrEmpty(dir))
            return;
        Directory.CreateDirectory(dir);
        Dispatch();
        w.CaptureRenderedFrame()?.Save(Path.Combine(dir, $"tela-{name}.png"), new PngBitmapEncoderOptions());
    }

    [AvaloniaTheory]
    [InlineData(1366, 728)]
    [InlineData(1093, 582)]
    [InlineData(911, 480)]
    public async Task Main_window_and_modules_fit_a_small_screen(int width, int height)
    {
        var dir = Directory.CreateTempSubdirectory("reacao-tela-").FullName;
        var vm = new MainWindowViewModel(Localizer.Instance, new UserSettingsStore(Path.Combine(dir, "settings.json")), (App)Application.Current!);
        var w = new MainWindow { DataContext = vm, Width = width, Height = height };
        w.Show();
        Dispatch();
        Assert.True(w.MinWidth <= width && w.MinHeight <= height, "A janela não encolhe até a tela.");
        await vm.OpenExampleAsync();
        vm.RunAnalysisNow();
        foreach (var tab in vm.Ribbon.Tabs.ToList())
        {
            vm.Ribbon.Select(tab.Tab);
            Shot(w, $"{width}-faixa-{tab.Tab}");
        }

        Assert.True(vm.Registry.Run("design.steel"));
        await (vm.LastOperation ?? Task.CompletedTask);
        Shot(w, $"{width}-verificacao");
        foreach (var (id, name) in new[] { ("model.connections", "ligacoes"), ("model.foundations", "fundacoes"), ("design.concreteElement", "concreto") })
        {
            Assert.True(vm.Registry.Run(id));
            Dispatch();
            var module = w.OwnedWindows.Last();
            module.Width = Math.Min(module.Width, width);
            module.Height = Math.Min(module.Height, height);
            Assert.True(module.MinWidth <= width && module.MinHeight <= height, $"A janela de {name} não encolhe até a tela.");
            Shot(module, $"{width}-{name}");
            module.Close();
        }

        w.Close();
    }
}
