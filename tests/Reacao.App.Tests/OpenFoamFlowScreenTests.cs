using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Reacao.App.Localization;
using Reacao.App.Services;
using Reacao.App.Settings;
using Reacao.App.ViewModels;
using Reacao.App.Views;
using Reacao.App.Views.Controls;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.OpenFoam;
using Xunit;

namespace Reacao.App.Tests;

// Vista do escoamento do túnel virtual. O dublê grava os campos só na direção 0° (a de 90° imita uma rodada antiga).
public sealed class OpenFoamFlowScreenTests : IDisposable
{
    private readonly Shell _s = new();
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "reacao-openfoam-flow-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        _s.Dispose();
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, true);
    }

    internal sealed class FlowBridge : IOpenFoamService
    {
        public bool CanContinue(string directory) => false;

        public Task<OpenFoamRun> ContinueAsync(OpenFoamInstallation installation, OpenFoamCase foamCase, string directory, int iterations,
            CancellationToken cancellationToken = default, IProgress<OpenFoamProgress>? progress = null) => throw new NotSupportedException();

        public Task<OpenFoamInstallation?> LocateAsync(string? configured, CancellationToken cancellationToken = default) =>
            Task.FromResult<OpenFoamInstallation?>(new OpenFoamInstallation("/opt/of/etc/bashrc", OpenFoamLine.OpenCfd, "v2506", OpenFoamHost.Native));

        public Task<OpenFoamRun> RunAsync(OpenFoamInstallation installation, OpenFoamCase foamCase, string directory,
            CancellationToken cancellationToken = default, IProgress<OpenFoamProgress>? progress = null)
        {
            if (foamCase.Direction == 0)
                WriteFields(directory);
            var cps = foamCase.Panels.Select(p => new PanelPressureCoefficient(p, foamCase.Direction, 0.7, 0.01)).ToList();
            return Task.FromResult(new OpenFoamRun(cps, true, []));
        }

        // Grade de 20 × 10 em volta da edificação, vento de 10 m/s em x que desvia em y perto do centro.
        private static void WriteFields(string directory)
        {
            var d = Path.Combine(directory, "postProcessing", "visualizacao", "300");
            Directory.CreateDirectory(d);
            var u = new StringBuilder("# U  FACE_DATA 200\n# x y z  U_x U_y U_z\n");
            for (var i = 0; i < 20; i++)
                for (var j = 0; j < 10; j++)
                {
                    double x = -40 + 4 * i, y = -20 + 4 * j;
                    var vy = 3 * Math.Exp(-(x * x + y * y) / 200) * Math.Sign(y);
                    u.Append(CultureInfo.InvariantCulture, $"{x} {y} 3 10 {vy} 0\n");
                }

            File.WriteAllText(Path.Combine(d, "U_planoHorizontal.raw"), u.ToString());
            File.WriteAllText(Path.Combine(d, "U_planoVertical.raw"), u.ToString().Replace(" 3 10 ", " 3 10 "));
            File.WriteAllText(Path.Combine(d, "U_edificacao.raw"), "# U  FACE_DATA 2\n# x y z  U_x U_y U_z\n-10 0 3 0 0 0\n10 0 3 0 0 0\n");
            File.WriteAllText(Path.Combine(d, "p_edificacao.raw"), "# p  FACE_DATA 2\n# x y z  p\n-10 0 3 30\n10 0 3 -20\n");
        }
    }

    internal static string ShedWithWind()
    {
        var model = ModelFile.FromJson(WindAssistantTests.Shed());
        model.Wind = new WindSettings { V0 = 30, Category = "III", S3Group = 3, Cpi = [0.2], Directions = [0, 90] };
        return ModelFile.ToJson(model);
    }

    [Fact]
    public async Task Each_run_direction_shows_its_flow_and_an_old_run_asks_to_run_again()
    {
        _s.Vm.OpenFoamBridge = new FlowBridge();
        _s.Vm.Session.OpenJson(ShedWithWind());
        _s.Vm.OpenOpenFoam();
        var f = _s.Vm.OpenFoam!;
        f.CaseFolder = _dir;
        Assert.Null(f.FlowDirection);
        await f.RunCommand.ExecuteAsync(null);

        Assert.Equal(new[] { "0°", "90°" }, f.FlowDirections.Select(d => d.Label));
        Assert.Equal("0°", f.FlowDirection!.Label);
        Assert.True(f.HasFlow);
        Assert.Equal(200, f.Flow!.Horizontal.Points.Count);
        Assert.Equal(2, f.Flow.Building.Cp.Count);
        Assert.False(f.IsSection);
        Assert.StartsWith("Velocidade de 0 a 10,", f.FlowLegend);
        // A legenda dá a faixa de Cp dos pontos nas faces, para a cor dos pontos ter valor.
        var cp = f.Flow.Building.Cp;
        Assert.Contains($"vermelho até {cp.Max().ToString("+0.00;-0.00;0.00", new System.Globalization.CultureInfo("pt-BR"))}", f.FlowLegend);
        Assert.Contains($"azul até {cp.Min().ToString("+0.00;-0.00;0.00", new System.Globalization.CultureInfo("pt-BR"))}", f.FlowLegend);

        f.FlowView = f.FlowViews[1];
        Assert.True(f.IsSection);

        f.FlowDirection = f.FlowDirections[1];
        Assert.False(f.HasFlow);
        Assert.Equal(_s.L["openfoam.flow.missing"], f.FlowError);
    }

    // Pedido do João: nada de pasta para o usuário; o resultado vai para o arquivo (formato 22) e volta ao abrir.
    [Fact]
    public async Task Run_is_stored_in_the_project_file_and_the_work_folder_stays_to_continue()
    {
        _s.Vm.OpenFoamBridge = new FlowBridge();
        _s.Vm.Session.OpenJson(ShedWithWind());
        _s.Vm.OpenOpenFoam();
        var f = _s.Vm.OpenFoam!;
        f.CaseFolder = _dir;
        await f.RunCommand.ExecuteAsync(null);

        Assert.True(Directory.Exists(_dir)); // fica até a próxima rodada, para "Continuar cálculo"
        var tunnel = _s.Vm.Session.Document.WindTunnel;
        Assert.Equal(new[] { 0.0, 90 }, tunnel.Select(t => t.Direction));
        Assert.Equal("OpenCfd v2506", tunnel[0].Version);
        Assert.NotNull(tunnel[0].Horizontal);
        Assert.Null(tunnel[1].Horizontal); // o dublê só escreve campos a 0°

        var path = Path.Combine(Path.GetTempPath(), "reacao-tunel-" + Guid.NewGuid().ToString("N") + ".reacao");
        try
        {
            _s.Vm.Session.Save(path);
            using var other = new Shell();
            other.Vm.Session.OpenJson(File.ReadAllText(path));
            other.Vm.OpenOpenFoam();
            var g = other.Vm.OpenFoam!;
            Assert.Equal(f.Results.Select(r => (r.Panel, r.Direction, r.Cp)), g.Results.Select(r => (r.Panel, r.Direction, r.Cp)));
            Assert.Equal(new[] { "0°", "90°" }, g.FlowDirections.Select(d => d.Label));
            Assert.True(g.HasFlow);
            Assert.Equal(2, g.Flow!.Building.Cp.Count);

            // Os casos de vento saem do Cp guardado, sem rodar de novo.
            Assert.True(g.CanApply);
            g.ApplyCommand.Execute(null);
            Assert.Equal("", g.Error);
            // Sem o caso alternativo "(OpenFOAM, tabela)", que o falso provoca a 0° (sinal contrário ao da tabela no barlavento).
            var wind = other.Vm.Session.Document.LoadCases.Where(c => c.WindOrigin is not null).ToList();
            Assert.Equal(new[] { 0.0, 90 }, wind.Where(c => c.Name.EndsWith("(OpenFOAM)", StringComparison.Ordinal)).Select(c => c.WindOrigin!.Direction));
            Assert.All(wind, c => Assert.Contains("OpenFOAM v2506 (OpenCfd)", c.Description));
        }
        finally
        {
            File.Delete(path);
        }

        _s.Vm.Session.History.Undo(); // cada direção é um passo
        Assert.Equal(new[] { 0.0 }, _s.Vm.Session.Document.WindTunnel.Select(t => t.Direction));
        Assert.Equal(new[] { "0°" }, f.FlowDirections.Select(d => d.Label));
    }

    [AvaloniaFact]
    public void Flow_view_draws_the_arrows()
    {
        var dir = Path.Combine(Path.GetTempPath(), "reacao-ui-" + Guid.NewGuid().ToString("N"));
        var vm = new MainWindowViewModel(Localizer.Instance, new UserSettingsStore(Path.Combine(dir, "settings.json")), (App)Application.Current!);
        vm.OpenFoamBridge = new FlowBridge();
        var window = new MainWindow { DataContext = vm, Width = 1600, Height = 1100 };
        window.Show();
        vm.Session.OpenJson(ShedWithWind());
        vm.OpenOpenFoam();
        var f = vm.OpenFoam!;
        f.CaseFolder = Path.Combine(dir, "casos");
        var run = f.RunCommand.ExecuteAsync(null);
        while (!run.IsCompleted)
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        foreach (var sv in window.GetVisualDescendants().OfType<ScrollViewer>().Where(x => x.Content is StackPanel))
            sv.Offset = new Vector(0, 10000);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();

        var shots = Environment.GetEnvironmentVariable("REACAO_SCREENSHOTS");
        if (!string.IsNullOrEmpty(shots) && window.CaptureRenderedFrame() is { } frame)
        {
            Directory.CreateDirectory(shots);
            frame.Save(Path.Combine(shots, "tunel-escoamento.png"), new PngBitmapEncoderOptions());
        }

        var view = Assert.Single(window.GetVisualDescendants().OfType<WindFlowView>());
        Assert.True(view.IsEffectivelyVisible);
        Assert.NotNull(view.Field);
        window.Close();
        if (Directory.Exists(dir))
            Directory.Delete(dir, true);
    }
}
