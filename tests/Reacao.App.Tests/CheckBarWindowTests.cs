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

// A faixa de verificação na janela de verdade (Avalonia.Headless com Skia): exemplo do galpão calculado, verificação do aço
// aberta embaixo, sem o quadro de dados gerais da barra. Com REACAO_SCREENSHOTS, grava a captura.
public class CheckBarWindowTests
{
    private static void Pump(Task task)
    {
        var limit = DateTime.UtcNow.AddSeconds(120);
        while (!task.IsCompleted && DateTime.UtcNow < limit)
        {
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }

        Assert.True(task.IsCompleted, "A tarefa não terminou em 120 s.");
        task.GetAwaiter().GetResult();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }

    [AvaloniaFact]
    public void Steel_checks_open_in_the_bottom_strip_over_the_messages()
    {
        var dir = Path.Combine(Path.GetTempPath(), "reacao-ui-" + Guid.NewGuid().ToString("N"));
        var vm = new MainWindowViewModel(Localizer.Instance, new UserSettingsStore(Path.Combine(dir, "settings.json")), (App)Application.Current!);
        var w = new MainWindow { DataContext = vm, Width = 1700, Height = 1000 };
        w.Show();
        Pump(vm.OpenExampleAsync(MainWindowViewModel.FullExample));
        Pump(vm.RunAnalysisAsync());
        vm.Ribbon.Select(Commands.RibbonTab.Results);
        Pump(vm.OpenMemberChecksAsync());
        var checks = vm.MemberChecks!;
        checks.Selected = checks.Rows[0];
        Pump(Task.CompletedTask);

        var shots = Environment.GetEnvironmentVariable("REACAO_SCREENSHOTS");
        if (!string.IsNullOrEmpty(shots))
        {
            Directory.CreateDirectory(shots);
            w.CaptureRenderedFrame()!.Save(Path.Combine(shots, "verificacao-faixa.png"), new PngBitmapEncoderOptions());
        }

        var texts = w.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "").ToList();
        Assert.Contains(texts, t => t.StartsWith("Verificações", StringComparison.Ordinal));
        var pane = w.GetVisualDescendants().OfType<Reacao.App.Views.Panes.MemberChecksView>().Single();
        var paneTexts = pane.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "").ToList();
        Assert.DoesNotContain("Comprimento", paneTexts); // sem o quadro de dados gerais
        Assert.Contains(paneTexts, t => t.Contains("≤", StringComparison.Ordinal)); // critério com os números
        Assert.Same(checks, vm.Dock.Bottom!.ActiveDockable);

        w.Close();
    }
}
