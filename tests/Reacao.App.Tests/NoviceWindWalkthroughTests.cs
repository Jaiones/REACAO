using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Reacao.App.Localization;
using Reacao.App.Services;
using Reacao.App.Settings;
using Reacao.App.ViewModels;
using Reacao.App.Views;
using Reacao.Core.Model;
using Reacao.OpenFoam;
using Xunit;

namespace Reacao.App.Tests;

// Novato no vento (coordenador, 26/12): galpão do gerador, vento pela NBR 6123, ver os coeficientes de cada pano, rodar o túnel
// virtual (OpenFOAM por um dublê, que devolve o Ce da norma com 20 % a mais na parede de barlavento), comparar e entender os
// avisos. Com REACAO_SCREENSHOTS, cada passo vira vento-*.png e as mensagens vão para vento-mensagens.txt.
public sealed class NoviceWindWalkthroughTests
{
    private static void Dispatch()
    {
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }

    private static void Pump(Task task, int seconds = 240)
    {
        var limit = DateTime.UtcNow.AddSeconds(seconds);
        while (!task.IsCompleted && DateTime.UtcNow < limit)
        {
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }

        Assert.True(task.IsCompleted, $"A tarefa não terminou em {seconds} s.");
        task.GetAwaiter().GetResult();
        Dispatch();
    }

    private static void Shot(Window w, MainWindowViewModel vm, string name, string extra = "")
    {
        var dir = Environment.GetEnvironmentVariable("REACAO_SCREENSHOTS");
        if (string.IsNullOrEmpty(dir))
            return;
        Directory.CreateDirectory(dir);
        Dispatch();
        w.CaptureRenderedFrame()?.Save(Path.Combine(dir, $"vento-{name}.png"), new PngBitmapEncoderOptions());
        File.AppendAllText(Path.Combine(dir, "vento-mensagens.txt"), $"{name}: {vm.Message}{Environment.NewLine}{extra}{Environment.NewLine}");
    }

    private sealed class Tunnel : IOpenFoamService
    {
        public bool CanContinue(string directory) => false;

        public Task<OpenFoamRun> ContinueAsync(OpenFoamInstallation installation, OpenFoamCase foamCase, string directory, int iterations,
            CancellationToken cancellationToken = default, IProgress<OpenFoamProgress>? progress = null) => throw new NotSupportedException();

        public Task<OpenFoamInstallation?> LocateAsync(string? configured, CancellationToken cancellationToken = default) =>
            Task.FromResult<OpenFoamInstallation?>(new OpenFoamInstallation("/opt/of/etc/bashrc", OpenFoamLine.OpenCfd, "v2506", OpenFoamHost.Native));

        public Task<OpenFoamRun> RunAsync(OpenFoamInstallation installation, OpenFoamCase foamCase, string directory,
            CancellationToken cancellationToken = default, IProgress<OpenFoamProgress>? progress = null)
        {
            progress?.Report(new OpenFoamProgress(foamCase.Solver, 0.5, "x") { Residuals = [(1, 1.0), (250, 0.01)] });
            var cps = foamCase.Panels.Select((p, i) => new PanelPressureCoefficient(p, foamCase.Direction, i == 0 ? 0.85 : -0.55, 0.02)).ToList();
            return Task.FromResult(new OpenFoamRun(cps, true, ["média"]));
        }
    }

    [AvaloniaFact]
    public void Shed_wind_by_the_code_then_in_the_virtual_tunnel()
    {
        var dir = Directory.CreateTempSubdirectory("reacao-vento-").FullName;
        var vm = new MainWindowViewModel(Localizer.Instance, new UserSettingsStore(Path.Combine(dir, "settings.json")), (App)Application.Current!);
        var w = new MainWindow { DataContext = vm, Width = 1600, Height = 1900 }; // alta: o painel do vento e a tabela do túnel inteiros na captura
        w.Show();
        Dispatch();
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "shed");
        Assert.True(g.Generate(), g.Summary);
        Assert.True(vm.Registry.Run("loads.wind"));
        Shot(w, vm, "01-assistente");
        var wind = vm.Wind!;
        wind.GenerateCommand.Execute(null);
        Shot(w, vm, "02-sem-v0", wind.Error);
        wind.V0 = "30";
        wind.GenerateCommand.Execute(null);
        Assert.Equal("", wind.Error);
        Shot(w, vm, "03-gerado", wind.Summary);
        // A barra diz que gerou e onde ler; o painel mostra o Ce de cada pano com o nome do pano (o gerador dá nome às faces).
        Assert.Contains("vento", vm.Message, StringComparison.OrdinalIgnoreCase);
        Assert.NotEmpty(wind.Coefficients);
        Assert.Contains(wind.Coefficients, r => r.Panel.Contains("Cobertura", StringComparison.Ordinal));
        Assert.Contains(wind.Coefficients, r => r.Panel.Contains("Parede", StringComparison.Ordinal));

        vm.OpenFoamBridge = new Tunnel();
        Assert.True(vm.Registry.Run("loads.windTunnel"));
        var foam = vm.OpenFoam!;
        Shot(w, vm, "04-tunel");
        Pump(foam.RunCommand.ExecuteAsync(null));
        Shot(w, vm, "05-tunel-rodado", foam.Status + Environment.NewLine + foam.Error + Environment.NewLine +
            string.Join(Environment.NewLine, foam.Results.Select(r => $"{r.Panel} {r.Direction} Cp {r.Cp} Ce {r.Ce} {r.Deviation} abaixo={r.BelowTable}")));
        Assert.NotEmpty(foam.Results);
        // O "Rodando a direção 4 de 4…" de um aviso atrasado não fica por cima do "Pronto".
        Assert.StartsWith("Pronto", foam.Status, StringComparison.Ordinal);
        Assert.All(foam.Results, r => Assert.NotEqual("", r.Where));
        Assert.True(foam.CanApply);
        foam.ApplyCommand.Execute(null);
        Shot(w, vm, "06-tunel-aplicado", foam.Status + Environment.NewLine + foam.Error);
        w.Close();
    }
}
