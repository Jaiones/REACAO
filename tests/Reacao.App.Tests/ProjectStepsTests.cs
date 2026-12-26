using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Reacao.App.Localization;
using Reacao.App.Settings;
using Reacao.App.ViewModels;
using Reacao.App.Views;
using Xunit;

namespace Reacao.App.Tests;

// "O que falta" (pedido do coordenador, 26/12): as etapas acompanham o modelo e o botão de cada uma abre a tela certa.
public sealed class ProjectStepsTests
{
    private static void Pump(Task task)
    {
        var limit = DateTime.UtcNow.AddSeconds(240);
        while (!task.IsCompleted && DateTime.UtcNow < limit)
        {
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }

        task.GetAwaiter().GetResult();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void Steps_follow_the_shed_from_empty_to_checked()
    {
        var dir = Path.Combine(Path.GetTempPath(), "reacao-ui-" + Guid.NewGuid().ToString("N"));
        var vm = new MainWindowViewModel(Localizer.Instance, new UserSettingsStore(Path.Combine(dir, "settings.json")), (App)Application.Current!);
        var w = new MainWindow { DataContext = vm, Width = 1600, Height = 940 };
        w.Show();
        vm.Registry.Run("file.new");
        Assert.True(vm.Registry.Run("analysis.steps"));
        var s = vm.ProjectSteps!;
        Assert.Same(s, vm.Dock.Views!.ActiveDockable);
        bool Done(string title) => s.Rows.Single(r => r.Title == title).Done;
        Assert.Equal(9, s.Rows.Count);
        Assert.False(Done("Estrutura"));
        Assert.Equal("Faltam 8 de 8 etapas antes do memorial.", s.Summary);
        Shot(w, "etapas-01-vazio");

        // O botão da estrutura abre os geradores.
        s.Rows.Single(r => r.Title == "Estrutura").Go.Execute(null);
        var g = vm.Generators!;
        Assert.Same(g, vm.Dock.Views!.ActiveDockable);
        g.Kind = g.Kinds.Single(k => k.Key == "shed");
        (g.ShedSpanText, g.ShedBaysText, g.ShedEaveText, g.ShedRidgeText) = ("10", "4x5", "5", "5,5");
        Assert.True(g.Generate(), g.Summary);
        Assert.True(Done("Estrutura") && Done("Apoios") && Done("Cargas")); // o gerador lança a sobrecarga da cobertura
        Assert.False(Done("Cálculo"));

        Pump(vm.RunAnalysisAsync());
        Assert.True(Done("Cálculo") && Done("Combinações (NBR 8681)"));
        Assert.False(Done("Verificação"));
        Pump(vm.OpenMemberChecksAsync());
        s.Refresh();
        // Verificação aberta não é aprovada enquanto houver barra que não atende, com pendência ou não verificada, e a etapa diz
        // quantas. Com os padrões da galeria nenhuma reprova (GalleryDefaultsTests).
        var failing = vm.MemberChecks!.Rows.Count(r => r.Result.Status == Reacao.Codes.Design.CheckStatus.Fails);
        Assert.False(Done("Verificação"));
        Assert.Contains($", {failing} não atendem,", s.Rows.Single(r => r.Title == "Verificação").Detail);
        Assert.False(Done("Dados da obra"));
        vm.Registry.Run("analysis.steps");
        Shot(w, "etapas-02-galpao");
        w.Close();
    }

    private static void Shot(Window w, string name)
    {
        var dir = Environment.GetEnvironmentVariable("REACAO_SCREENSHOTS");
        if (string.IsNullOrEmpty(dir))
            return;
        Directory.CreateDirectory(dir);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        w.CaptureRenderedFrame()?.Save(Path.Combine(dir, name + ".png"), new PngBitmapEncoderOptions());
    }
}
