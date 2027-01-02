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

        public List<int> EndTimes { get; } = [];

        public bool AllStable { get; init; }

        public double? FailAt { get; set; }

        /// <summary>Mensagens da direção que não estabiliza (a 0° tudo estabiliza).</summary>
        public string[] Unstable { get; init; } = ["média"];

        public List<(double Direction, int Iterations)> Continued { get; } = [];

        public HashSet<string> Finished { get; } = [];

        public bool CanContinue(string directory) => Finished.Contains(directory);

        public Task<OpenFoamRun> ContinueAsync(OpenFoamInstallation installation, OpenFoamCase foamCase, string directory, int iterations,
            CancellationToken cancellationToken = default, IProgress<OpenFoamProgress>? progress = null)
        {
            Continued.Add((foamCase.Direction, iterations));
            var cps = foamCase.Panels.Select(p => new PanelPressureCoefficient(p, foamCase.Direction, p == 1 ? 0.75 : -0.4, 0.01)).ToList();
            return Task.FromResult(new OpenFoamRun(cps, true, ["média"]));
        }

        public Task<OpenFoamInstallation?> LocateAsync(string? configured, CancellationToken cancellationToken = default) =>
            Task.FromResult<OpenFoamInstallation?>(new OpenFoamInstallation("/opt/of/etc/bashrc", OpenFoamLine.OpenCfd, "v2506", OpenFoamHost.Native));

        public Task<OpenFoamRun> RunAsync(OpenFoamInstallation installation, OpenFoamCase foamCase, string directory,
            CancellationToken cancellationToken = default, IProgress<OpenFoamProgress>? progress = null)
        {
            if (foamCase.Direction == FailAt)
                throw new InvalidOperationException("simpleFoam falhou (código 136).");
            Ran.Add(foamCase.Direction);
            Finished.Add(directory);
            EndTimes.Add(OpenFoamRunner.EndTime(foamCase));
            // Resíduo do solver como o runner informa: duas iterações, para o gráfico.
            progress?.Report(new OpenFoamProgress(foamCase.Solver, 0.5, "x") { Residuals = [(1, 1.0), (250, 0.01)] });
            // Sem os vizinhos (pasta "_sem"), o pano 2 perde o abrigo e a sucção sobe.
            var bare = directory.EndsWith("_sem", StringComparison.Ordinal);
            var cps = foamCase.Panels.Select(p => new PanelPressureCoefficient(p, foamCase.Direction, p == 1 ? 0.77 : p == 2 && bare ? -0.9 : -0.4, 0.01)).ToList();
            var stable = AllStable || foamCase.Direction == 0;
            return Task.FromResult(new OpenFoamRun(cps, stable, stable ? ["média"] : Unstable));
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

    /// <summary>Direção que não estabiliza: "não convergiu" só nos panos que a leitura do Cp apontou.</summary>
    [Fact]
    public async Task Only_the_panels_still_varying_are_marked_not_converged()
    {
        _s.Vm.OpenFoamBridge = new FakeBridge { Unstable = ["Pano 2: Cp ainda variando (erro da média 0.05 nas últimas 120 iterações).", "média"] };
        _s.Vm.Session.OpenJson(ShedWithWind());
        Assert.True(_s.Vm.Registry.Run("loads.openfoam"));
        var f = _s.Vm.OpenFoam!;
        f.CaseFolder = _dir;
        f.Path = "/opt/of";
        await f.RunCommand.ExecuteAsync(null);
        var at90 = f.Results.Where(r => r.Direction == "90°").ToList();
        Assert.Equal([2], at90.Where(r => !r.Stable).Select(r => r.Panel));
        Assert.All(f.Results.Where(r => r.Direction == "0°"), r => Assert.True(r.Stable));
    }

    // Rodada interrompida no meio: a direção já gravada sai da seleção e "Rodar" continua com as que faltam.
    [Fact]
    public async Task A_failed_round_keeps_what_was_saved_and_continues_with_the_rest()
    {
        var bridge = new FakeBridge { FailAt = 90 };
        _s.Vm.OpenFoamBridge = bridge;
        _s.Vm.Session.OpenJson(ShedWithWind());
        _s.Vm.OpenOpenFoam();
        var f = _s.Vm.OpenFoam!;
        f.CaseFolder = _dir;
        await f.RunCommand.ExecuteAsync(null);
        Assert.Contains("código 136", f.Error);
        Assert.Contains("1 de 2", f.Status);
        Assert.Equal([false, true], f.Directions.Select(d => d.IsChecked));
        Assert.Equal([0.0], _s.Vm.Session.Document.WindTunnel!.Select(t => t.Direction));

        bridge.FailAt = null;
        await f.RunCommand.ExecuteAsync(null);
        Assert.Equal("", f.Error);
        Assert.Equal([0.0, 90.0], bridge.Ran);
        Assert.Equal([0.0, 90.0], _s.Vm.Session.Document.WindTunnel!.Select(t => t.Direction).Order());
    }

    // Ideias do manual do RWIND (João, 20/12): mais iterações quando o Cp ainda varia e o gráfico do resíduo.
    [Fact]
    public async Task Chosen_iterations_reach_the_case_and_residuals_reach_the_chart()
    {
        var bridge = new FakeBridge();
        _s.Vm.OpenFoamBridge = bridge;
        _s.Vm.Session.OpenJson(ShedWithWind());
        _s.Vm.OpenOpenFoam();
        var f = _s.Vm.OpenFoam!;
        f.CaseFolder = _dir;
        f.Iterations = f.IterationChoices.Single(c => c.Value == 2000);
        await f.RunCommand.ExecuteAsync(null);
        Assert.Equal([2000, 2000], bridge.EndTimes);
        // Progress<T> entrega depois, no contexto da tela ou numa linha do pool: espera chegar, sem prazo apertado.
        for (var i = 0; i < 100 && !f.HasResiduals; i++)
            await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.True(f.HasResiduals);
        // Resíduo 0,01 a 2/5 da altura (escala log de 1 a 1e-5); iteração 1000 de 2000 no meio da largura.
        Assert.Equal(new Avalonia.Point(240, 48), Reacao.App.ViewModels.Panes.OpenFoamViewModel.ResidualPoint(1000, 0.01, 2000));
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
        // 0° e 90°, um Cpi, e o alternativo de 0°: o pano 3 (barlavento, Ce +0,70) tem −0,40 do falso, carga maior e de
        // sinal contrário com Cpi +0,2, e leva o Ce da tabela no caso "(OpenFOAM, tabela)".
        Assert.Equal(["Vento 0° Cpi +0.2 (OpenFOAM)", "Vento 0° Cpi +0.2 (OpenFOAM, tabela)", "Vento 90° Cpi +0.2 (OpenFOAM)"], wind.Select(c => c.Name));
        Assert.All(wind, c => Assert.Contains("OpenFOAM", c.Description));
        // Como no vento da norma (#716): as combinações da NBR 8681 são refeitas com os casos do túnel.
        Assert.Contains(_s.Vm.Session.Document.Combinations, k => k.Terms.Any(t => wind.Any(w => w.Key == t.CaseKey)));
        Assert.Contains(f.Messages.Split(Environment.NewLine), m => m.StartsWith("OPENFOAM", StringComparison.Ordinal));
        _s.Vm.Session.History.Undo();
        Assert.DoesNotContain(_s.Vm.Session.Document.LoadCases, c => c.WindOrigin is not null);
    }

    /// <summary>A tabela da tela traz o Ce da NBR 6123 ao lado do Cp e marca o pano em que o túnel dá carga menor.</summary>
    [Fact]
    public async Task Results_show_the_code_Ce_beside_the_Cp()
    {
        _s.Vm.OpenFoamBridge = new FakeBridge { AllStable = true };
        _s.Vm.Session.OpenJson(ShedWithWind());
        _s.Vm.OpenOpenFoam();
        var f = _s.Vm.OpenFoam!;
        f.CaseFolder = _dir;
        await f.RunCommand.ExecuteAsync(null);
        Assert.NotEmpty(f.Results);
        Assert.All(f.Results, r => Assert.Matches(@"^[+-]\d,\d\d$", r.Ce));
        // O falso dá −0,40 em todo pano menos o 1; a cobertura do galpão a 90° tem Ce de sucção maior que isso na tabela.
        Assert.Contains(f.Results, r => r.BelowTable);
        // Sinal trocado também marca: o pano 3 (barlavento a 0°, Ce +0,70) com −0,40 perde a pressão da tabela.
        Assert.Contains(f.Results, r => r.BelowTable && r.Panel == 3 && r.Direction == "0°");
        Assert.DoesNotContain(f.Results, r => r.BelowTable && r.Cp == r.Ce);
    }

    /// <summary>
    /// Tabela como piso, ligada por padrão: o pano 5 (cobertura a 0°, Ce −0,45) com −0,40 do falso fica com o Ce, a
    /// descrição do caso diz o pano e a mensagem troca o aviso de carga menor. Desligada, os casos voltam ao túnel puro, e
    /// um projeto com casos assim não religa a opção sozinho.
    /// </summary>
    [Fact]
    public async Task Table_floor_is_on_by_default_and_names_the_panels()
    {
        _s.Vm.OpenFoamBridge = new FakeBridge { AllStable = true };
        _s.Vm.Session.OpenJson(ShedWithWind());
        _s.Vm.OpenOpenFoam();
        var f = _s.Vm.OpenFoam!;
        f.CaseFolder = _dir;
        Assert.True(f.TableFloor);
        await f.RunCommand.ExecuteAsync(null);
        f.ApplyCommand.Execute(null);
        Assert.Equal("", f.Error);
        var at0 = _s.Vm.Session.Document.LoadCases.Single(c => c.WindOrigin is { Direction: 0 } && c.Name.EndsWith("(OpenFOAM)", StringComparison.Ordinal));
        Assert.Matches(@"no lugar do túnel nos panos: (\d+, )*5[,.]", at0.Description);
        Assert.Contains(f.Messages.Split(Environment.NewLine), m => m.StartsWith("CE_DA_TABELA: vento 0°, pano 5:", StringComparison.Ordinal));
        Assert.True(f.TableFloor);

        f.TableFloor = false;
        f.ApplyCommand.Execute(null);
        Assert.DoesNotContain(_s.Vm.Session.Document.LoadCases, c => c.Description.Contains("no lugar do túnel", StringComparison.Ordinal));
        Assert.Contains(f.Messages.Split(Environment.NewLine), m => m.StartsWith("CARGA_MENOR_QUE_A_TABELA: vento 0°, pano 5:", StringComparison.Ordinal));
        Assert.False(f.TableFloor);
    }

    /// <summary>Só 0° foi ao túnel: 90° segue com os casos da tabela, em vez de o vento dessa direção sumir.</summary>
    [Fact]
    public async Task Directions_not_run_keep_the_table_cases()
    {
        _s.Vm.OpenFoamBridge = new FakeBridge { AllStable = true };
        _s.Vm.Session.OpenJson(ShedWithWind());
        _s.Vm.OpenOpenFoam();
        var f = _s.Vm.OpenFoam!;
        f.CaseFolder = _dir;
        f.Directions.Single(d => d.Angle == 90).IsChecked = false;
        await f.RunCommand.ExecuteAsync(null);
        f.ApplyCommand.Execute(null);
        Assert.Equal("", f.Error);
        var wind = _s.Vm.Session.Document.LoadCases.Where(c => c.WindOrigin is not null).ToList();
        Assert.Contains(wind, c => c.WindOrigin!.Direction == 0 && c.Description.Contains("OpenFOAM"));
        Assert.Contains(wind, c => c.WindOrigin!.Direction == 90 && !c.Description.Contains("OpenFOAM"));
        Assert.Equal([0.0, 90], _s.Vm.Session.Document.Wind!.Directions);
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

    /// <summary>
    /// Águas recuadas 0,25 m das paredes de beiral (como o galpão IBLab): a tela avisa antes de rodar; fechar só no túnel
    /// não mexe nos panos do documento e fica nas mensagens gravadas de cada direção.
    /// </summary>
    [Fact]
    public async Task Gaps_are_warned_before_running_and_closing_is_recorded()
    {
        var model = ModelFile.FromJson(ShedWithWind());
        Vector3 P(double x, double y, double z) => new(x, y, z);
        model.SetLoadPanel(new LoadPanel(5, [P(0, 0.25, 6.05), P(40, 0.25, 6.05), P(40, 10, 8), P(0, 10, 8)]));
        model.SetLoadPanel(new LoadPanel(6, [P(0, 10, 8), P(40, 10, 8), P(40, 19.75, 6.05), P(0, 19.75, 6.05)]));
        _s.Vm.OpenFoamBridge = new FakeBridge { AllStable = true };
        _s.Vm.Session.OpenJson(ModelFile.ToJson(model));
        Assert.True(_s.Vm.Registry.Run("loads.openfoam"));
        var f = _s.Vm.OpenFoam!;
        Assert.Contains("pano 5 a 0,255 m do pano 1", f.GapWarning);

        f.CaseFolder = _dir;
        f.Path = "/opt/of";
        Assert.True(f.CloseGaps); // fresta achada: a caixa já vem marcada
        Assert.Equal("", f.FreeWarning); // fechada a fresta, a casca fecha
        f.CloseGaps = false;
        Assert.StartsWith("Panos soltos no túnel", f.FreeWarning, StringComparison.Ordinal);
        f.CloseGaps = true;
        await f.RunCommand.ExecuteAsync(null);

        var tunnel = _s.Vm.Session.Document.WindTunnel;
        Assert.All(tunnel, t => Assert.StartsWith("Frestas fechadas só na geometria do túnel", t.Messages![0], StringComparison.Ordinal));
        Assert.Contains("0°: Frestas fechadas", f.Messages);
        Assert.Equal(0.25, _s.Vm.Session.Document.LoadPanels[5].Outline[0].Y, 12);
    }

    /// <summary>
    /// Com vizinho no arquivo, a caixa "Rodar também sem os vizinhos" aparece ligada: cada direção roda duas vezes e o
    /// pano que perde o abrigo (pano 2, −0,9 sem o vizinho contra −0,4) fica com a carga maior, com a mensagem.
    /// </summary>
    [Fact]
    public async Task Neighbours_also_run_without_them_and_keep_the_larger_load()
    {
        var bridge = new FakeBridge { AllStable = true };
        _s.Vm.OpenFoamBridge = bridge;
        var model = ModelFile.FromJson(ShedWithWind());
        model.NeighborBuildings = [new NeighborBuilding([new(-30, 0, 0), new(-20, 0, 0), new(-20, 20, 0), new(-30, 20, 0)], 8)];
        _s.Vm.Session.OpenJson(ModelFile.ToJson(model));
        _s.Vm.OpenOpenFoam();
        var f = _s.Vm.OpenFoam!;
        f.CaseFolder = _dir;
        Assert.True(f.HasNeighbors);
        Assert.True(f.WithoutNeighbors);
        await f.RunCommand.ExecuteAsync(null);
        Assert.Equal([0.0, 0.0, 90.0, 90.0], bridge.Ran);
        Assert.Equal("Pronto: 2 direção(ões) rodada(s).", f.Status);
        var t = _s.Vm.Session.Document.WindTunnel;
        Assert.Equal(2, t.Count);
        Assert.All(t, d => Assert.Equal(-0.9, d.Panels.Single(p => p.Panel == 2).Cp, 12));
        Assert.All(t, d => Assert.Contains(d.Messages!, m => m.StartsWith("Rodada também sem os vizinhos: sem eles a carga foi maior nos panos 2", StringComparison.Ordinal)));

        bridge.Ran.Clear();
        f.WithoutNeighbors = false;
        await f.RunCommand.ExecuteAsync(null);
        Assert.Equal([0.0, 90.0], bridge.Ran);
        Assert.All(_s.Vm.Session.Document.WindTunnel, d => Assert.Equal(-0.4, d.Panels.Single(p => p.Panel == 2).Cp, 12));
    }

    /// <summary>"Continuar cálculo": só depois de uma rodada, segue as mesmas direções com mais iterações e regrava o Cp.</summary>
    [Fact]
    public async Task Continue_resumes_the_last_run_with_more_iterations()
    {
        var bridge = new FakeBridge { AllStable = true };
        _s.Vm.OpenFoamBridge = bridge;
        _s.Vm.Session.OpenJson(ShedWithWind());
        Assert.True(_s.Vm.Registry.Run("loads.openfoam"));
        var f = _s.Vm.OpenFoam!;
        f.CaseFolder = _dir;
        f.Path = "/opt/of";

        await f.ContinueCommand.ExecuteAsync(null);
        Assert.NotEmpty(f.Error);
        Assert.Empty(bridge.Continued);

        await f.RunCommand.ExecuteAsync(null);
        await f.ContinueCommand.ExecuteAsync(null);
        Assert.Equal("", f.Error);
        var end = OpenFoamRunner.EndTime(OpenFoamCaseBuilder.Build(ModelFile.FromJson(ShedWithWind()), 0, OpenFoamLine.OpenCfd, f.Mesh.Value));
        Assert.Equal([(0.0, end), (90.0, end)], bridge.Continued);
        Assert.Equal("+0,75", f.Results.First(r => r.Panel == 1).Cp);
    }

    /// <summary>
    /// A pasta da rodada é do arquivo do projeto: fechar e abrir o programa com o mesmo arquivo acha a rodada e continua.
    /// Reabrir a tela no mesmo projeto devolve a mesma tela (mapa de Cp ligado); outro projeto ganha outra pasta.
    /// </summary>
    [Fact]
    public async Task Continue_finds_the_run_after_reopening_the_program()
    {
        var bridge = new FakeBridge { AllStable = true };
        var path = Path.Combine(Path.GetTempPath(), "reacao-continuar-" + Guid.NewGuid().ToString("N") + ".reacao");
        File.WriteAllText(path, ShedWithWind());
        string? folder = null;
        try
        {
            _s.Vm.OpenFoamBridge = bridge;
            _s.Vm.Session.Open(path);
            _s.Vm.OpenOpenFoam();
            var f = _s.Vm.OpenFoam!;
            folder = f.CaseFolder;
            Assert.Equal(_s.Vm.TunnelFolder(), folder);
            Assert.StartsWith(Reacao.App.ViewModels.Panes.OpenFoamViewModel.CaseRoot, folder, StringComparison.Ordinal);
            f.Path = "/opt/of";
            f.ShowCpOnModel = true;
            _s.Vm.OpenOpenFoam();
            Assert.Same(f, _s.Vm.OpenFoam);
            Assert.True(_s.Vm.OpenFoam!.ShowCpOnModel);
            await f.RunCommand.ExecuteAsync(null);

            using var other = new Shell();
            other.Vm.OpenFoamBridge = bridge;
            other.Vm.Session.Open(path);
            other.Vm.OpenOpenFoam();
            var g = other.Vm.OpenFoam!;
            Assert.Equal(folder, g.CaseFolder);
            g.Path = "/opt/of";
            await g.ContinueCommand.ExecuteAsync(null);
            Assert.Equal("", g.Error);
            Assert.Equal([0.0, 90.0], bridge.Continued.Select(c => c.Direction));

            other.Vm.Session.OpenJson(ShedWithWind()); // projeto sem arquivo: pasta da sessão
            other.Vm.OpenOpenFoam();
            Assert.NotSame(g, other.Vm.OpenFoam);
            Assert.NotEqual(folder, other.Vm.OpenFoam!.CaseFolder);
        }
        finally
        {
            File.Delete(path);
            if (folder is not null && Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }

    /// <summary>Cp guardado de um modelo que mudou depois (V0 de 30 para 35 m/s): a tela avisa quais direções rodar de novo.</summary>
    [Fact]
    public async Task Saved_cp_is_flagged_when_the_model_changes()
    {
        _s.Vm.OpenFoamBridge = new FakeBridge { AllStable = true };
        _s.Vm.Session.OpenJson(ShedWithWind());
        Assert.True(_s.Vm.Registry.Run("loads.openfoam"));
        var f = _s.Vm.OpenFoam!;
        f.CaseFolder = _dir;
        f.Path = "/opt/of";
        await f.RunCommand.ExecuteAsync(null);
        Assert.Equal("", f.Outdated);

        var model = Reacao.Editor.Document.ModelBridge.ToModel(_s.Vm.Session.Document);
        model.Wind = model.Wind! with { V0 = 35 };
        _s.Vm.Session.OpenJson(ModelFile.ToJson(model));
        Assert.True(_s.Vm.Registry.Run("loads.openfoam"));

        Assert.StartsWith("Cp desatualizado (0°, 90°): Vk(h) mudou", _s.Vm.OpenFoam!.Outdated, StringComparison.Ordinal);
    }
}
