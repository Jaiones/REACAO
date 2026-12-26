using Avalonia.Headless;
using Reacao.App.ViewModels;
using Xunit;

namespace Reacao.App.Tests;

// Tela baixa (coordenador, 26/12): a faixa de comandos recolhe sozinha abaixo de 640 pontos de altura, abre por cima ao
// clicar numa aba e fecha ao rodar um comando; depois do botão do usuário, a altura não decide mais.
public sealed class RibbonCollapseTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public void Band_collapses_on_a_short_window_and_peeks_from_the_tabs()
    {
        var r = _s.Vm.Ribbon;
        r.FitHeight(900);
        Assert.True(r.IsBandVisible);
        r.FitHeight(580); // 1366 × 768 a 125 %
        Assert.True(r.IsCollapsed);
        Assert.False(r.IsBandVisible);

        var loads = r.Tabs.First(t => t.Tab == Reacao.App.Commands.RibbonTab.Loads);
        r.SelectTabCommand.Execute(loads);
        Assert.True(r.IsBandVisible); // abre por cima
        r.SelectTabCommand.Execute(loads);
        Assert.False(r.IsBandVisible); // mesma aba de novo fecha
        r.SelectTabCommand.Execute(loads);
        Assert.True(_s.Vm.Registry.Run("file.new"));
        Assert.False(r.IsPeeking); // qualquer comando fecha

        r.FitHeight(900);
        Assert.True(r.IsBandVisible);

        r.ToggleCollapsedCommand.Execute(null);
        Assert.True(r.IsCollapsed);
        r.FitHeight(1200); // escolha do usuário vale
        Assert.True(r.IsCollapsed);
    }
}

public sealed class RibbonCollapseWindowTests
{
    [Avalonia.Headless.XUnit.AvaloniaFact]
    public async Task Short_window_starts_with_the_band_collapsed()
    {
        var dir = Directory.CreateTempSubdirectory("reacao-faixa-").FullName;
        var vm = new MainWindowViewModel(Reacao.App.Localization.Localizer.Instance,
            new Reacao.App.Settings.UserSettingsStore(Path.Combine(dir, "settings.json")), (App)Avalonia.Application.Current!);
        var w = new Reacao.App.Views.MainWindow { DataContext = vm, Width = 1093, Height = 582 };
        w.Show();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        await vm.OpenExampleAsync();
        Assert.True(vm.Ribbon.IsCollapsed);
        var shots = Environment.GetEnvironmentVariable("REACAO_SCREENSHOTS");
        if (!string.IsNullOrEmpty(shots))
        {
            Directory.CreateDirectory(shots);
            Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            w.CaptureRenderedFrame()?.Save(Path.Combine(shots, "faixa-recolhida.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
            vm.Ribbon.SelectTabCommand.Execute(vm.Ribbon.Tabs[3]);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            w.CaptureRenderedFrame()?.Save(Path.Combine(shots, "faixa-aberta-pela-aba.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        }

        w.Height = 900;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.False(vm.Ribbon.IsCollapsed);
        w.Close();
    }
}
