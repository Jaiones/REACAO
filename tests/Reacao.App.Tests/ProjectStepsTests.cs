using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Reacao.App.Localization;
using Reacao.App.Settings;
using Reacao.App.ViewModels;
using Reacao.App.ViewModels.Panes;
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
        // Com o peso das telhas (#1840) o galpão de 10 x 20 m atende inteiro: a etapa fica aprovada.
        var failing = vm.MemberChecks!.Rows.Count(r => r.Result.Status == Reacao.Codes.Design.CheckStatus.Fails);
        var open = vm.MemberChecks.Rows.Any(r => r.Result.Status != Reacao.Codes.Design.CheckStatus.Ok);
        Assert.Equal(!open, Done("Verificação"));
        if (open)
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

    // Pano escolhido para o vento que nenhum caso carrega (pedido do coordenador e do Vento, 26/12): a etapa fica pendente.
    [Fact]
    public void Panel_without_wind_keeps_the_wind_step_open()
    {
        static Reacao.Core.Model.StructuralModel Model(bool loaded)
        {
            var m = new Reacao.Core.Model.StructuralModel();
            var steel = new Reacao.Core.Model.Material("Aço", 200e6, 0.3, 78.5);
            var section = new Reacao.Core.Model.Section("P", 0.01, 1e-4, 1e-4, 1e-6);
            var n = new[] { m.AddNode(1, 0, 0, 3), m.AddNode(2, 4, 0, 3), m.AddNode(3, 4, 4, 3), m.AddNode(4, 0, 4, 3) };
            for (var i = 0; i < 4; i++)
                m.AddMember(new Reacao.Core.Model.Member(i + 1, n[i], n[(i + 1) % 4], section, steel));
            m.SetLoadPanel(new Reacao.Core.Model.LoadPanel(7, n.Select(p => new Reacao.Core.Model.Vector3(p.X, p.Y, p.Z)).ToList()));
            var wind = new Reacao.Core.Model.LoadCase("Vento 0°") { WindOrigin = new Reacao.Core.Model.WindCaseOrigin(0, 0.2) };
            if (loaded)
                wind.Add(new Reacao.Core.Model.PanelLoad(7, -0.5));
            else
                wind.Add(new Reacao.Core.Model.NodalLoad(n[0], 1, 0, 0));
            m.AddLoadCase(wind);
            return m;
        }

        ProjectStepRow Wind(bool loaded)
        {
            var d = Reacao.Editor.Document.ModelBridge.FromModel(Model(loaded));
            var s = new Reacao.App.ViewModels.Panes.ProjectStepsViewModel(Localizer.Instance, () => d, () => ResultsState.None, () => null, _ => true);
            return s.Rows.Single(r => r.Title == "Vento (NBR 6123)");
        }

        var bare = Wind(loaded: false);
        Assert.False(bare.Done);
        Assert.Equal("Pano(s) P7 sem vento: informe a pressão à mão ou rode o túnel virtual.", bare.Detail);
        Assert.True(Wind(loaded: true).Done);
    }
}
