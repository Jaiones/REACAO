using Xunit;

namespace Reacao.OpenFoam.Tests;

/// <summary>Execução e leitura das pressões (F.3, ADR 0230, decisões 10 e 11).</summary>
public class OpenFoamRunnerTests
{
    private static string Dat(params double[] p) =>
        "# Surface field value\n# Time    areaAverage(pano_1) of p\n" + string.Join("\n", p.Select((v, i) => $"{i + 1}\t{v.ToString(System.Globalization.CultureInfo.InvariantCulture)}")) + "\n";

    private static string Write(OpenFoamCase c, Func<int, string> content)
    {
        var dir = Path.Combine(Path.GetTempPath(), "reacao-of-ler-" + Guid.NewGuid().ToString("N"));
        foreach (var panel in c.Panels)
        {
            var d = Path.Combine(dir, "postProcessing", OpenFoamCase.PatchName(panel), "0");
            Directory.CreateDirectory(d);
            File.WriteAllText(Path.Combine(d, "surfaceFieldValue.dat"), content(panel));
        }

        return dir;
    }

    /// <summary>
    /// Pressão cinemática constante p = 0,7·½·Vk(h)² em 100 iterações dá Cp = 0,7 sem desvio (definição do Cp da
    /// ADR 0230, decisão 3).
    /// </summary>
    [Fact]
    public void Cp_is_mean_pressure_over_half_V_squared()
    {
        var c = OpenFoamCaseTests.Build(0);
        var q = 0.5 * c.Inlet.ReferenceSpeed * c.Inlet.ReferenceSpeed;
        var dir = Write(c, panel => Dat(Enumerable.Repeat(0.7 * q * panel, 100).ToArray()));
        try
        {
            var run = OpenFoamRunner.Read(c, dir);
            Assert.True(run.Stable);
            Assert.Equal(6, run.Coefficients.Count);
            Assert.All(run.Coefficients, k => Assert.Equal(0.7 * k.Panel, k.Cp, 12));
            Assert.All(run.Coefficients, k => Assert.Equal(0, k.StandardDeviation, 12));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    /// <summary>
    /// Janela de 40 das 100 iterações: Cp de 0 a 1 nas 60 primeiras e oscilando ±0,1 em torno de 0,5 nas 40 últimas dá
    /// média 0,5 e desvio 0,1; se a média ainda sobe (rampa na janela), o resultado sai instável.
    /// </summary>
    [Fact]
    public void Window_average_and_stability()
    {
        var c = OpenFoamCaseTests.Build(0);
        var q = 0.5 * c.Inlet.ReferenceSpeed * c.Inlet.ReferenceSpeed;
        var oscillating = Enumerable.Range(0, 100).Select(i => q * (i < 60 ? i / 60.0 : 0.5 + (i % 2 == 0 ? 0.1 : -0.1))).ToArray();
        var dir = Write(c, _ => Dat(oscillating));
        var ramp = Write(c, _ => Dat(Enumerable.Range(0, 100).Select(i => q * i / 100.0).ToArray()));
        try
        {
            var run = OpenFoamRunner.Read(c, dir);
            Assert.True(run.Stable);
            Assert.All(run.Coefficients, k => Assert.Equal(0.5, k.Cp, 12));
            Assert.All(run.Coefficients, k => Assert.Equal(0.1, k.StandardDeviation, 12));
            var drifting = OpenFoamRunner.Read(c, ramp);
            Assert.False(drifting.Stable);
            Assert.Contains(drifting.Messages, m => m.StartsWith("Pano 1:"));
            // A tela marca "não convergiu" pano a pano pelas mensagens.
            Assert.Equal(c.Panels.ToHashSet(), OpenFoamRunner.UnconvergedPanels(drifting.Messages));
            Assert.Empty(OpenFoamRunner.UnconvergedPanels(run.Messages));
            Assert.Empty(OpenFoamRunner.UnconvergedPanels(null));
        }
        finally
        {
            Directory.Delete(dir, true);
            Directory.Delete(ramp, true);
        }
    }

    [Fact]
    public void Commands_for_native_and_WSL()
    {
        var native = new OpenFoamInstallation("/opt/openfoam12/etc/bashrc", OpenFoamLine.Foundation, "12", OpenFoamHost.Native);
        var (file, args) = OpenFoamRunner.Command(native, "/tmp/caso d'água", "snappyHexMesh -overwrite");
        Assert.Equal("bash", file);
        Assert.StartsWith("source '/opt/openfoam12/etc/bashrc' >/dev/null 2>&1; n=$(lscpu", args[1]);
        Assert.Contains("src='/tmp/caso d'\\''água'; ", args[1]);
        Assert.Contains("cd \"$src\" || exit 1; snappyHexMesh -overwrite > log.snappyHexMesh 2>&1 & pid=$!; ", args[1]);
        Assert.DoesNotContain("cp -f", args[1]); // na própria pasta, nada a devolver

        var wsl = native with { Host = OpenFoamHost.Wsl, Distro = "Ubuntu-24.04" };
        (file, args) = OpenFoamRunner.Command(wsl, @"C:\Temp\caso", "foamRun");
        Assert.Equal("wsl.exe", file);
        Assert.Equal(["-d", "Ubuntu-24.04", "--cd", @"C:\Temp\caso", "--exec", "bash", "-c"], args[..7]);
        Assert.Contains("src=\"$PWD\"; ", args[7]);
        Assert.Contains("cd \"$src\" || exit 1; foamRun > log.foamRun 2>&1 & pid=$!; ", args[7]);
        Assert.Throws<NotSupportedException>(() => OpenFoamRunner.Command(native with { Host = OpenFoamHost.BlueCfd }, "x", "blockMesh"));
    }

    [Fact]
    public void Runs_outside_paths_with_spaces_and_always_in_WSL_tmp()
    {
        // Log do João (19/12, Foundation 14 no WSL): fileName::stripInvalid() em ".../OneDrive/Ambiente de Trabalho/dir_000".
        var native = new OpenFoamInstallation("/opt/openfoam12/etc/bashrc", OpenFoamLine.Foundation, "12", OpenFoamHost.Native);
        var wsl = native with { Host = OpenFoamHost.Wsl, Distro = "Ubuntu" };
        Assert.Null(OpenFoamRunner.WorkDirectory(native, "/tmp/caso"));
        Assert.StartsWith("/tmp/reacao-openfoam/", OpenFoamRunner.WorkDirectory(native, "/home/j/Ambiente de Trabalho/dir_000"));
        Assert.StartsWith("/tmp/reacao-openfoam/", OpenFoamRunner.WorkDirectory(wsl, @"C:\Temp\caso"));

        var (_, args) = OpenFoamRunner.Command(wsl, @"C:\Users\D\OneDrive\Ambiente de Trabalho\dir_000", "blockMesh", "/tmp/reacao-openfoam/a", first: true);
        Assert.Contains("src=\"$PWD\"; rm -rf '/tmp/reacao-openfoam/a' && mkdir -p '/tmp/reacao-openfoam/a' && cp -a \"$src\"/. '/tmp/reacao-openfoam/a'/", args[7]);
        Assert.Contains("cd '/tmp/reacao-openfoam/a' || exit 1; blockMesh > log.blockMesh 2>&1 & pid=$!; ", args[7]);
        Assert.Contains("wait $pid; rc=$?; cp -f log.* \"$src\"/;", args[7]);
        Assert.EndsWith("exit $rc", args[7]);
        Assert.DoesNotContain("rm -rf '/tmp/reacao-openfoam/a'; exit $rc", args[7]);
        (_, args) = OpenFoamRunner.Command(wsl, @"C:\x", "foamRun", "/tmp/reacao-openfoam/a", last: true);
        Assert.DoesNotContain("mkdir", args[7]);
        Assert.EndsWith("cd /; rm -rf '/tmp/reacao-openfoam/a'; exit $rc", args[7]);
    }

    /// <summary>
    /// Cancelar e programa fechado: o script mata a etapa e os filhos ao ver o arquivo "cancelar" ou o "vivo" parado há
    /// mais de 60 s (no WSL, matar o wsl.exe não chega aos processos do Linux). A pasta de trabalho some junto.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Script_stops_the_step_when_cancelled_or_abandoned(bool wsl, bool abandoned)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Precisa de bash.");
        var inst = new OpenFoamInstallation("/dev/null", OpenFoamLine.Foundation, "14", wsl ? OpenFoamHost.Wsl : OpenFoamHost.Native) { Distro = "Ubuntu" };
        var dir = Directory.CreateTempSubdirectory("reacao-cancelar-").FullName;
        var work = wsl ? "/tmp/reacao-openfoam/teste-" + Guid.NewGuid().ToString("N")[..8] : null;
        var tag = Guid.NewGuid().ToString("N")[..8];
        try
        {
            var (_, args) = OpenFoamRunner.Command(inst, dir, $"bash -c 'sleep 300; : {tag}'", work, first: true, log: "teste");
            var info = new System.Diagnostics.ProcessStartInfo("bash") { WorkingDirectory = dir, RedirectStandardOutput = true };
            foreach (var a in wsl ? args[6..] : args) info.ArgumentList.Add(a); // o wsl.exe --exec roda "bash -c script"
            using var p = System.Diagnostics.Process.Start(info)!;
            await Task.Delay(2500, TestContext.Current.CancellationToken);
            Assert.False(p.HasExited);
            if (abandoned)
            {
                File.WriteAllText(Path.Combine(dir, OpenFoamRunner.AliveFile), "");
                File.SetLastWriteTimeUtc(Path.Combine(dir, OpenFoamRunner.AliveFile), DateTime.UtcNow.AddSeconds(-OpenFoamRunner.AliveLimit - 30));
            }
            else
                File.WriteAllText(Path.Combine(dir, OpenFoamRunner.CancelFile), "");

            using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await p.WaitForExitAsync(wait.Token);
            Assert.Equal(130, p.ExitCode);
            await Task.Delay(500, TestContext.Current.CancellationToken);
            using var pgrep = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("pgrep", ["-f", tag]) { RedirectStandardOutput = true })!;
            await pgrep.WaitForExitAsync(TestContext.Current.CancellationToken);
            Assert.Equal("", pgrep.StandardOutput.ReadToEnd().Trim()); // o sleep morreu junto
            if (work is not null) Assert.False(Directory.Exists(work));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task WSL_script_copies_only_the_case_and_brings_logs_back()
    {
        // O wsl.exe --exec roda o bash -c direto, na pasta do --cd; aqui o mesmo script roda no bash do Linux.
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Precisa de bash.");
        var wsl = new OpenFoamInstallation("/dev/null", OpenFoamLine.Foundation, "14", OpenFoamHost.Wsl) { Distro = "Ubuntu" };
        var dir = Directory.CreateTempSubdirectory("reacao caso ").FullName;
        var work = "/tmp/reacao-openfoam/teste-" + Guid.NewGuid().ToString("N")[..8];
        try
        {
            File.WriteAllText(Path.Combine(dir, "entrada"), "x");
            foreach (var (step, first, last) in new[] { ("ls", true, false), ("pwd", false, true) })
            {
                var (_, args) = OpenFoamRunner.Command(wsl, dir, step, work, first, last);
                Assert.Equal(["--cd", dir, "--exec"], args[2..5]);
                var info = new System.Diagnostics.ProcessStartInfo("bash") { WorkingDirectory = dir, RedirectStandardOutput = true };
                foreach (var a in args[6..]) info.ArgumentList.Add(a);
                using var p = System.Diagnostics.Process.Start(info)!;
                await p.WaitForExitAsync(TestContext.Current.CancellationToken);
                Assert.Equal(0, p.ExitCode);
            }

            Assert.Equal(["entrada", "log.ls"], File.ReadAllLines(Path.Combine(dir, "log.ls")));
            Assert.Equal(work, File.ReadAllText(Path.Combine(dir, "log.pwd")).Trim());
            Assert.False(Directory.Exists(work));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    /// <summary>
    /// Esteira oscilando devagar (relato do João, 20/12, Foundation 14 a 90°: σ até 0,15). Cp = −0,6 + 0,15·sen(2πi/37)
    /// em 500 iterações: nas últimas 100, as metades diferem 0,03 e o critério antigo dava "ainda variando".
    /// Nas últimas 200, o erro da média por lotes fica abaixo de 0,005. Uma média que ainda anda 0,1 na janela segue instável.
    /// </summary>
    [Fact]
    public void Slow_wake_oscillation_is_stable_but_drift_is_not()
    {
        var wake = Enumerable.Range(0, 500).Select(i => -0.6 + 0.15 * Math.Sin(2 * Math.PI * i / 37)).ToList();
        var old = wake.Skip(400).ToList(); // janela antiga: últimas 20%
        Assert.True(Math.Abs(old.Take(50).Average() - old.Skip(50).Average()) > 0.03);
        Assert.InRange(OpenFoamRunner.StandardError(wake.Skip(300).ToList()), 0, 0.005);
        var drift = Enumerable.Range(0, 200).Select(i => -0.6 + 0.1 * i / 200 + 0.02 * Math.Sin(i)).ToList();
        Assert.True(OpenFoamRunner.StandardError(drift) > OpenFoamRunner.StabilityTolerance);
    }

    /// <summary>
    /// Primeira solução da pressão de cada iteração, nas duas linhas (o trecho imita os logs da v2506 e da Foundation 14;
    /// com nNonOrthogonalCorrectors 1 a pressão é resolvida duas vezes por iteração).
    /// </summary>
    [Fact]
    public void Reads_the_pressure_residual_of_each_iteration()
    {
        const string log = """
            Time = 1

            smoothSolver:  Solving for Ux, Initial residual = 1, Final residual = 0.05, No Iterations 1
            GAMG:  Solving for p, Initial residual = 1, Final residual = 0.079235032, No Iterations 4
            GAMG:  Solving for p, Initial residual = 0.31, Final residual = 0.01, No Iterations 4
            Time = 2s

            GAMG:  Solving for p, Initial residual = 2.4803296e-03, Final residual = 0.0001, No Iterations 2
            Time = 3
            """;
        Assert.Equal([(1, 1.0), (2, 0.0024803296)], OpenFoamRunner.PressureResiduals(log).ToList());
    }

    [Fact]
    public void Reads_iterations_for_the_progress()
    {
        Assert.Equal(800, OpenFoamRunner.EndTime(OpenFoamCaseTests.Build(0)));
        // OpenCFD escreve "Time = 120"; a Foundation, "Time = 120s".
        Assert.Equal(121, OpenFoamRunner.LastIteration("Time = 120\n\nsmoothSolver: ...\nTime = 121\n"));
        Assert.Equal(7, OpenFoamRunner.LastIteration("deltaT = 1\nTime = 7s\n"));
        Assert.Null(OpenFoamRunner.LastIteration("Create mesh for time = 0\n"));
    }

    [Fact]
    public void Parses_WSL_listing()
    {
        Assert.Equal(["Ubuntu-24.04", "Debian"], OpenFoamRunner.ParseWslList("U\0b\0u\0n\0t\0u\0-\02\04\0.\00\04\0\r\0\n\0Debian\r\n\r\n").ToArray());
        var found = OpenFoamRunner.ParseWslBashrcs("Ubuntu",
            "/usr/lib/openfoam/openfoam2606/etc/bashrc:export WM_PROJECT_VERSION=v2606\n/opt/openfoam12/etc/bashrc:export WM_PROJECT_VERSION=12\n").ToList();
        Assert.Equal(2, found.Count);
        Assert.Equal((OpenFoamLine.OpenCfd, "v2606", "Ubuntu", OpenFoamHost.Wsl), (found[0].Line, found[0].Version, found[0].Distro, found[0].Host));
        Assert.Equal(("/opt/openfoam12/etc/bashrc", OpenFoamLine.Foundation), (found[1].Bashrc, found[1].Line));
    }

    /// <summary>
    /// A falha traz o motivo do log (a pasta é apagada no fim da rodada): o bloco FOAM FATAL ERROR, ou as últimas linhas,
    /// e a dica de divergência quando o solver morre por exceção de ponto flutuante.
    /// </summary>
    [Fact]
    public void Failure_carries_the_reason_from_the_log()
    {
        var dir = Directory.CreateTempSubdirectory("reacao-of-falha-").FullName;
        try
        {
            var log = Path.Combine(dir, "log.snappyHexMesh");
            File.WriteAllText(log, """
                Create time

                --> FOAM FATAL ERROR: (openfoam-2506)
                Cannot open file "constant/triSurface/edificacao.stl"

                    From Foam::triSurface::read
                    in file triSurface.C at line 400.

                FOAM exiting

                """);
            var message = OpenFoamRunner.Failure("snappyHexMesh", 1, log);
            Assert.StartsWith("snappyHexMesh falhou (código 1).", message);
            Assert.Contains("Cannot open file", message);
            Assert.DoesNotContain("Create time", message);
            Assert.Contains("não aceitou a geometria", message);

            // Galpão IBLab (25/12): saída real da v2506 em paralelo, com o pano solto sem células.
            var missing = Path.Combine(dir, "log.foamRun");
            File.WriteAllText(missing, "[3] --> FOAM FATAL ERROR: (openfoam-2506)\n[3] surfaceFieldValue pano_4: patch(pano_4):\nNo matching patches: (pano_4)\n" +
                                       "Primary job  terminated normally, but 1 process returned\nmpirun noticed that process rank 3 exited\n");
            Assert.Contains("Um pano sumiu da malha", OpenFoamRunner.Failure("foamRun", 1, missing));

            var solver = Path.Combine(dir, "log.simpleFoam");
            File.WriteAllText(solver, "Time = 12\n#0  Foam::error::printStack(Foam::Ostream&)\n#1  Foam::sigFpe::sigHandler(int)\nFloating point exception (core dumped)\n");
            Assert.Contains("divergiu", OpenFoamRunner.Failure("simpleFoam", 136, solver));
            Assert.Contains("O log não foi gravado.", OpenFoamRunner.Failure("blockMesh", 1, Path.Combine(dir, "nada")));
            // Disco cheio na cópia para a pasta de trabalho: sem log, o motivo vem da saída de erro do script.
            var full = OpenFoamRunner.Failure("blockMesh", 1, Path.Combine(dir, "nada"), "cp: error writing '/tmp/reacao-openfoam/a/constant/triSurface/predio.stl': No space left on device\n");
            Assert.Contains("No space left on device", full);
            // Continuar depois de o WSL reiniciar: a pasta de trabalho sumiu, e o log velho na pasta não é o motivo.
            var gone = OpenFoamRunner.Failure("simpleFoam", 1, solver, "bash: line 1: cd: /tmp/reacao-openfoam/0123456789ab: No such file or directory\n");
            Assert.Contains("não está mais no Linux", gone);
            Assert.DoesNotContain("divergiu", gone);
            Assert.Contains("Faltou espaço em disco", full);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    /// <summary>
    /// Com vários núcleos o caso é dividido antes do snappyHexMesh, que roda em paralelo; cada processor recebe o 0/
    /// original, cujos campos valem para os panos pelo grupo "wall" e para as fronteiras entre processadores.
    /// </summary>
    [Fact]
    public void Mesh_runs_in_parallel_after_the_case_is_split()
    {
        var steps = OpenFoamRunner.Steps("simpleFoam");
        Assert.Equal(["blockMesh", "decomposePar", "snappyHexMesh", "checkMesh", "simpleFoam"], steps.Select(s => s.Log));
        Assert.Contains("cp -r 0", steps[1].Command);
        Assert.Contains("mpirun -np \"$n\" snappyHexMesh -overwrite -parallel", steps[2].Command);
        var c = OpenFoamCaseBuilder.Build(Nbr6123BenchmarkTests.Prism(), Reacao.Codes.Nbr.Nbr6123.Edition2023, 30, 1,
            Reacao.Codes.Nbr.TerrainCategory.III, null, 3, 0, OpenFoamLine.OpenCfd, MeshLevel.Coarse);
        Assert.All(new[] { "0/U", "0/p", "0/k", "0/omega", "0/nut" }, f => Assert.Contains("\"proc.*\"", c.Files[f]));
    }
}
