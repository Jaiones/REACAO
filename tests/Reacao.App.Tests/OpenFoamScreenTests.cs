using Reacao.App.Services;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.OpenFoam;
using Xunit;

namespace Reacao.App.Tests;

// F.6: tela do túnel virtual. O OpenFOAM entra por um dublê; o caso de verdade sai do OpenFoamCaseBuilder (galpão do 5.1d).
public sealed class OpenFoamScreenTests : IDisposable
{
    private readonly Shell _s = new();
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "reacao-openfoam-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        _s.Dispose();
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, true);
    }

    private sealed class FakeBridge : IOpenFoamService
    {
        public List<double> Ran { get; } = [];

        public bool AllStable { get; init; }

        public Task<OpenFoamInstallation?> LocateAsync(string? configured, CancellationToken cancellationToken = default) =>
            Task.FromResult<OpenFoamInstallation?>(new OpenFoamInstallation("/opt/of/etc/bashrc", OpenFoamLine.OpenCfd, "v2506", OpenFoamHost.Native));

        public Task<OpenFoamRun> RunAsync(OpenFoamInstallation installation, OpenFoamCase foamCase, string directory,
            CancellationToken cancellationToken = default, IProgress<OpenFoamProgress>? progress = null)
        {
            Ran.Add(foamCase.Direction);
            var cps = foamCase.Panels.Select(p => new PanelPressureCoefficient(p, foamCase.Direction, p == 1 ? 0.77 : -0.4, 0.01)).ToList();
            return Task.FromResult(new OpenFoamRun(cps, AllStable || foamCase.Direction == 0, ["média"]));
        }
    }

    private static string ShedWithWind()
    {
        var model = ModelFile.FromJson(WindAssistantTests.Shed());
        model.Wind = new WindSettings { V0 = 30, Category = "III", S3Group = 3, Cpi = [0.2], Directions = [0, 90] };
        return ModelFile.ToJson(model);
    }

    [Fact]
    public async Task Runs_each_direction_and_lists_the_cp_of_each_panel()
    {
        var bridge = new FakeBridge();
        _s.Vm.OpenFoamBridge = bridge;
        _s.Vm.Session.OpenJson(ShedWithWind());
        Assert.True(_s.Vm.Registry.Run("loads.openfoam"));
        var f = _s.Vm.OpenFoam!;
        Assert.True(f.IsReady);
        Assert.Equal(new double[] { 0, 90 }, f.Directions.Select(d => d.Angle));

        f.CaseFolder = _dir;
        f.Path = "/opt/of";
        await f.RunCommand.ExecuteAsync(null);
        Assert.Equal("", f.Error);
        Assert.Equal(new double[] { 0, 90 }, bridge.Ran);
        Assert.Equal(12, f.Results.Count);
        var first = f.Results[0];
        Assert.Equal((1, "0°", "+0,77", true), (first.Panel, first.Direction, first.Cp, first.Stable));
        Assert.False(f.Results.Last().Stable);
        Assert.Contains("v2506", f.InstallationText);
        Assert.Equal("/opt/of", _s.Store.Load().OpenFoamPath); // caminho é da máquina, vai para as preferências
    }

    [Fact]
    public void Writes_the_cases_by_direction_and_explains_what_is_missing()
    {
        _s.Vm.Session.OpenJson(WindAssistantTests.Shed()); // sem dados de vento
        _s.Vm.OpenOpenFoam();
        var f = _s.Vm.OpenFoam!;
        f.CaseFolder = _dir;
        Assert.False(f.IsReady);
        f.GenerateCommand.Execute(null);
        Assert.NotEmpty(f.Error);

        _s.Vm.Session.OpenJson(ShedWithWind());
        _s.Vm.OpenOpenFoam();
        f = _s.Vm.OpenFoam!;
        f.CaseFolder = _dir;
        f.Directions[1].IsChecked = false;
        f.GenerateCommand.Execute(null);
        Assert.Equal("", f.Error);
        Assert.True(File.Exists(Path.Combine(_dir, "dir_000", "system", "blockMeshDict")));
        Assert.False(Directory.Exists(Path.Combine(_dir, "dir_090")));
        Assert.Contains("Vk(h", f.Messages);
    }

    [Fact]
    public async Task Stable_runs_become_wind_cases_and_an_unstable_one_is_refused()
    {
        var bridge = new FakeBridge();
        _s.Vm.OpenFoamBridge = bridge;
        _s.Vm.Session.OpenJson(ShedWithWind());
        _s.Vm.OpenOpenFoam();
        var f = _s.Vm.OpenFoam!;
        f.CaseFolder = _dir;
        Assert.False(f.CanApply);
        await f.RunCommand.ExecuteAsync(null);
        Assert.True(f.CanApply);
        f.ApplyCommand.Execute(null);
        Assert.Contains("variando", f.Error); // 90° instável: nada muda
        Assert.DoesNotContain(_s.Vm.Session.Document.LoadCases, c => c.WindOrigin is not null);

        _s.Vm.OpenFoamBridge = new FakeBridge { AllStable = true };
        await f.RunCommand.ExecuteAsync(null);
        f.ApplyCommand.Execute(null);
        Assert.Equal("", f.Error);
        var wind = _s.Vm.Session.Document.LoadCases.Where(c => c.WindOrigin is not null).ToList();
        Assert.Equal(2, wind.Count); // 0° e 90°, um Cpi
        Assert.All(wind, c => Assert.Contains("OpenFOAM", c.Description));
        Assert.Contains(f.Messages.Split(Environment.NewLine), m => m.StartsWith("OPENFOAM", StringComparison.Ordinal));
        _s.Vm.Session.History.Undo();
        Assert.DoesNotContain(_s.Vm.Session.Document.LoadCases, c => c.WindOrigin is not null);
    }

    [Fact]
    public async Task Works_in_an_internal_temporary_folder_cleaned_at_each_run()
    {
        _s.Vm.OpenFoamBridge = new FakeBridge();
        _s.Vm.Session.OpenJson(ShedWithWind());
        _s.Vm.OpenOpenFoam();
        var f = _s.Vm.OpenFoam!;
        Assert.StartsWith(Path.Combine(Path.GetTempPath(), "Reacao", "OpenFoam"), f.CaseFolder); // sem pasta para o usuário escolher
        var old = Path.Combine(f.CaseFolder, "dir_999");
        Directory.CreateDirectory(old);
        await f.RunCommand.ExecuteAsync(null);
        Assert.Equal("", f.Error);
        Assert.False(Directory.Exists(old));
    }
}
