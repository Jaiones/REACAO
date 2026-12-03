using Reacao.Core.Model;
using Reacao.OpenSees;
using Reacao.Solver;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>
/// Localização, execução e captura de erros com o OpenSeesPy de verdade: versão informada, falha de uma análise que
/// não derruba as outras, modo bloqueado, tempo limite e cancelamento.
/// </summary>
[Trait("Category", OpenSeesAvailability.Category)]
public class ExecutionTests : BridgeTestBase
{
    public ExecutionTests(ITestOutputHelper output)
        : base(output)
    {
    }

    private static StructuralModel Beam(out LoadCase load, bool unstable = false)
    {
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 5, 0);
        model.AddMember(new Member(1, n1, n2, Section.Plane("perfil", 0.008, 1.2e-4), new Material("aço", 2.0e8)));
        model.AddSupport(unstable ? Support.RollerZ(n1) : Support.Pinned(n1));
        model.AddSupport(Support.RollerZ(n2));
        load = model.AddLoadCase(new LoadCase("P").Add(new NodalLoad(n2, Fx: 10)).Add(new NodalLoad(n1, My: 5)));
        return model;
    }

    [Fact]
    public void Localizador_informa_as_versoes()
    {
        var installation = OpenSeesAvailability.Require();
        Output.WriteLine(installation.Engine.ToString());
        Assert.False(string.IsNullOrWhiteSpace(installation.PythonVersion));
        Assert.False(string.IsNullOrWhiteSpace(installation.PackageVersion));
        Assert.Matches(@"^\d+\.\d+", installation.OpenSeesVersion!);
        Assert.Equal(EngineInfo.OpenSeesName, installation.Engine.Name);
        Assert.Contains("OpenSeesPy " + installation.PackageVersion, installation.Engine.Detail);
    }

    [Fact]
    public async Task Consulta_ao_PyPI_informa_se_ha_versao_nova()
    {
        var installation = OpenSeesAvailability.Require();
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        var check = await OpenSeesLocator.CheckForUpdateAsync(installation, http, Token);
        Output.WriteLine($"instalada {check.Installed}; no PyPI {check.Latest}; {string.Join(" | ", check.Diagnostics.Select(d => d.Message))}");
        Assert.SkipWhen(check.Latest is null && !OpenSeesAvailability.Required, "Sem acesso ao PyPI nesta máquina.");
        Assert.NotNull(check.Latest);
        Assert.Equal(OpenSeesLocator.CompareVersions(check.Latest!, check.Installed!) > 0, check.NewerAvailable);
    }

    /// <summary>
    /// Viga sem apoio horizontal (mecanismo): o OpenSees não conclui a análise; o erro vira o diagnóstico
    /// OPENSEES_ANALISE_FALHOU e as mensagens do programa vêm em OPENSEES_MENSAGENS. O Reação acusa o mecanismo.
    /// </summary>
    [Fact]
    public async Task Mecanismo_vira_diagnostico()
    {
        var model = Beam(out var load, unstable: true);
        var (report, reacao, opensees) = await CompareAsync(model, new EngineAnalysis[] { new StaticAnalysis(load) });
        Assert.Empty(opensees.Results.Statics);
        var failed = Assert.Single(opensees.Results.Diagnostics, d => d.Code == BridgeDiagnostics.AnalysisFailed);
        Assert.Equal("P", failed["analise"]);
        Assert.Contains(opensees.Results.Diagnostics, d => d.Code == BridgeDiagnostics.ProcessMessages);
        Assert.Contains(reacao.Diagnostics, d => d.Code == "MECANISMO");
        Assert.True(report.IsEmpty);
    }

    /// <summary>
    /// Uma análise que falha não derruba as outras: pedem-se mais modos do que o modelo tem graus com massa; o OpenSees
    /// não entrega os autovalores (a modal falha com diagnóstico) e a estática do mesmo pedido é entregue.
    /// </summary>
    [Fact]
    public async Task Erro_de_uma_analise_nao_derruba_as_outras()
    {
        var model = Beam(out var load);
        var masses = new ModalOptions { MaterialMass = false, NodalMasses = new[] { new NodalMass(model.GetNode(2), 3.0) { Z = 0 } } };
        var run = await OpenSeesBridge.RunAsync(model, new EngineAnalysis[] { new ModalRequest(4, masses), new StaticAnalysis(load) }, OpenSeesAvailability.Require(), cancellationToken: Token);
        foreach (var d in run.Results.Diagnostics)
        {
            Output.WriteLine($"[{d.Code}] {d.Message}");
        }

        Assert.Empty(run.Results.Modals);
        var failed = Assert.Single(run.Results.Diagnostics, d => d.Code == BridgeDiagnostics.AnalysisFailed);
        Assert.Equal("Modal", failed["analise"]);
        Assert.Equal("P", Assert.Single(run.Results.Statics).Analysis);
    }

    [Fact]
    public async Task Modo_bloqueado_nao_roda_e_lista_o_que_faltou()
    {
        var model = Beam(out var load);
        var (report, reacao, opensees) = await OpenSeesBridge.CompareAsync(
            model, new EngineAnalysis[] { new StaticAnalysis(load), new ModalRequest(2, new ModalOptions { RotaryInertia = true }) }, OpenSeesAvailability.Require(), cancellationToken: Token);
        Assert.False(opensees.Export.Supported);
        Assert.Null(opensees.Run);
        Assert.True(opensees.Results.IsEmpty);
        Assert.Contains(opensees.Results.Diagnostics, d => d.Code == BridgeDiagnostics.ModeBlocked);
        Assert.Contains(opensees.Results.Diagnostics, d => d.Code == BridgeDiagnostics.NoEquivalent);
        Assert.Single(reacao.Statics);
        Assert.True(report.IsEmpty);
        Assert.False(report.Agrees);
        Assert.Contains(opensees.Export.Blocking, d => (string?)d["recurso"] == "inércia de rotação da seção na massa (viga de Rayleigh)");
    }

    [Fact]
    public async Task Script_e_resultado_ficam_na_pasta_pedida()
    {
        var installation = OpenSeesAvailability.Require();
        var model = Beam(out var load);
        var directory = Path.Combine(Path.GetTempPath(), "reacao-teste-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var run = await OpenSeesBridge.RunAsync(model, new EngineAnalysis[] { new StaticAnalysis(load) }, installation, new RunOptions { Directory = directory }, Token);
            Assert.Single(run.Results.Statics);
            Assert.Equal(run.Export.Script, File.ReadAllText(Path.Combine(directory, OpenSeesRunner.ScriptFileName)));
            Assert.True(File.Exists(Path.Combine(directory, OpenSeesRunner.ResultFileName)));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}

/// <summary>
/// Executor com o Python da máquina, sem precisar do OpenSeesPy: tempo limite, cancelamento, processo que falha e
/// processo que não grava o resultado. Pulados só quando não há Python.
/// </summary>
public class RunnerTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>O Python da máquina, apresentado ao executor como instalação utilizável.</summary>
    private static OpenSeesInstallation Python()
    {
        var python = OpenSeesAvailability.RequirePython();
        return python with { PackageVersion = python.PackageVersion ?? "0", OpenSeesVersion = python.OpenSeesVersion ?? "0" };
    }

    [Fact]
    public async Task Tempo_limite_interrompe_o_processo()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var run = await OpenSeesRunner.RunAsync(Python(), "import time\ntime.sleep(120)\n", new RunOptions { Timeout = TimeSpan.FromSeconds(1.5) }, Token);
        Assert.False(run.Succeeded);
        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal(BridgeDiagnostics.Timeout, diagnostic.Code);
        Assert.Equal(1.5, (double)diagnostic["segundos"]!);
        Assert.True(run.Process!.TimedOut);
        Assert.InRange(watch.Elapsed.TotalSeconds, 1.0, 30.0);
    }

    [Fact]
    public async Task Cancelamento_interrompe_o_processo_sem_excecao()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        cancel.CancelAfter(TimeSpan.FromSeconds(1));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var run = await OpenSeesRunner.RunAsync(Python(), "import time\ntime.sleep(120)\n", cancellationToken: cancel.Token);
        Assert.False(run.Succeeded);
        Assert.Equal(BridgeDiagnostics.Canceled, Assert.Single(run.Diagnostics).Code);
        Assert.InRange(watch.Elapsed.TotalSeconds, 0.5, 30.0);
    }

    [Fact]
    public async Task Processo_que_falha_devolve_o_codigo_e_a_saida_de_erro()
    {
        var run = await OpenSeesRunner.RunAsync(Python(), "import sys\nsys.stderr.write('falha de teste')\nsys.exit(3)\n", cancellationToken: Token);
        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal(BridgeDiagnostics.ProcessFailed, diagnostic.Code);
        Assert.Equal(3, diagnostic["codigo"]);
        Assert.Contains("falha de teste", (string)diagnostic["saida"]!);
    }

    [Fact]
    public async Task Processo_que_nao_grava_o_resultado()
    {
        var run = await OpenSeesRunner.RunAsync(Python(), "pass\n", cancellationToken: Token);
        Assert.Equal(BridgeDiagnostics.ResultMissing, Assert.Single(run.Diagnostics).Code);
    }

    [Fact]
    public async Task Mensagens_da_saida_de_erro_viram_diagnostico()
    {
        const string script = "import sys\nsys.stderr.write('aviso: carga ignorada\\n')\nopen(sys.argv[1], 'w').write('{}')\n";
        var run = await OpenSeesRunner.RunAsync(Python(), script, cancellationToken: Token);
        Assert.True(run.Succeeded);
        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal(BridgeDiagnostics.ProcessMessages, diagnostic.Code);
        Assert.Contains("carga ignorada", (string)diagnostic["saida"]!);
    }

    [Fact]
    public async Task Python_inexistente()
    {
        var located = await OpenSeesLocator.LocateAsync(Path.Combine(Path.GetTempPath(), "nao-existe", "python-do-reacao"), Token);
        Assert.Null(located.Installation);
        Assert.False(located.IsUsable);
        Assert.Equal(BridgeDiagnostics.PythonNotFound, Assert.Single(located.Diagnostics).Code);

        var missing = new OpenSeesInstallation("python-que-nao-existe-no-reacao", Array.Empty<string>(), "3", "1", "1");
        var run = await OpenSeesRunner.RunAsync(missing, "pass\n", cancellationToken: Token);
        Assert.Equal(BridgeDiagnostics.PythonNotFound, Assert.Single(run.Diagnostics).Code);
    }
}
