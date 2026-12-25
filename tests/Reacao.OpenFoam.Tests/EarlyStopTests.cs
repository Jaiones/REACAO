using System.Globalization;
using Xunit;

namespace Reacao.OpenFoam.Tests;

/// <summary>Parada antecipada do solver quando o Cp de todos os panos estabiliza (meta de tempo do RWIND, 2 a 3 min).</summary>
public class EarlyStopTests
{
    // Cp que sai de 0 e vai a −0,5 (constante de 20 iterações), com uma esteira oscilando ±0,02 em 37 iterações.
    private static List<double> Settling(int n) =>
        Enumerable.Range(0, n).Select(i => -0.5 * (1 - Math.Exp(-i / 20.0)) + 0.02 * Math.Sin(2 * Math.PI * i / 37)).ToList();

    [Fact]
    public void Stops_only_when_every_panel_has_settled()
    {
        Assert.False(OpenFoamRunner.CanStop([Settling(OpenFoamRunner.MinimumIterations - 1)]));
        Assert.True(OpenFoamRunner.CanStop([Settling(200), Settling(200)]));
        // Um pano que ainda anda 0,1 em 200 iterações segura todos.
        var drifting = Enumerable.Range(0, 200).Select(i => -0.3 - 0.1 * i / 200).ToList();
        Assert.False(OpenFoamRunner.CanStop([Settling(200), drifting]));
        // Panos gravados um a um: o mais curto manda, e com ele abaixo do mínimo não para.
        Assert.False(OpenFoamRunner.CanStop([Settling(200), Settling(50)]));
        Assert.False(OpenFoamRunner.CanStop([]));
    }

    [Fact]
    public void Stop_request_turns_the_end_into_write_now()
    {
        var dict = OpenFoamCaseTests.Build(0).Files["system/controlDict"];
        Assert.Contains("\nstopAt endTime;", dict);
        var stopped = OpenFoamRunner.StopNow(dict);
        Assert.Contains("\nstopAt writeNow;", stopped);
        Assert.DoesNotContain("stopAt endTime", stopped);
        Assert.Equal(dict.Replace("stopAt endTime;", "stopAt writeNow;"), stopped);
    }

    /// <summary>
    /// Na pasta de trabalho o script do passo confere o arquivo "parar" da pasta do caso a cada 5 s e troca o stopAt no
    /// controlDict da cópia; o "solver" falso daqui espera essa troca.
    /// </summary>
    [Fact]
    public async Task Work_directory_script_passes_the_stop_on()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Precisa de bash.");
        var wsl = new OpenFoamInstallation("/dev/null", OpenFoamLine.Foundation, "14", OpenFoamHost.Wsl) { Distro = "Ubuntu" };
        var dir = Directory.CreateTempSubdirectory("reacao caso ").FullName;
        var work = "/tmp/reacao-openfoam/teste-" + Guid.NewGuid().ToString("N")[..8];
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "system"));
            File.WriteAllText(Path.Combine(dir, "system", "controlDict"), "endTime 300;\nstopAt endTime;\n");
            OpenFoamRunner.RequestStop(dir, work);
            var solver = "sh -c 'for i in $(seq 1 60); do grep -q \"^stopAt writeNow;\" system/controlDict && exit 0; sleep 0.5; done; exit 1'";
            var (_, args) = OpenFoamRunner.Command(wsl, dir, solver, work, first: true, last: true, log: "foamRun");
            var info = new System.Diagnostics.ProcessStartInfo("bash") { WorkingDirectory = dir };
            foreach (var a in args[6..]) info.ArgumentList.Add(a);
            using var p = System.Diagnostics.Process.Start(info)!;
            await p.WaitForExitAsync(TestContext.Current.CancellationToken);
            Assert.Equal(0, p.ExitCode);
            Assert.False(File.Exists(Path.Combine(dir, OpenFoamRunner.StopFile)));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Native_stop_edits_the_case_control_dict()
    {
        var dir = Directory.CreateTempSubdirectory("reacao-of-parar-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "system"));
            File.WriteAllText(Path.Combine(dir, "system", "controlDict"), "endTime 300;\nstopAt endTime;\n");
            OpenFoamRunner.RequestStop(dir, null);
            Assert.Equal("endTime 300;\nstopAt writeNow;\n", File.ReadAllText(Path.Combine(dir, "system", "controlDict")));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    /// <summary>
    /// Histórias do Cp gravadas em rodadas inteiras do OpenFOAM v2506 (22/12/2026, 4 núcleos) do galpão de exemplo
    /// (galpao-mezanino.reacao, malha grossa, 300 iterações) a 0°, 90°, 180° e 270°. A parada, aplicada às histórias
    /// iteração a iteração como no túnel, tem de vir antes de 60% das iterações e dar o Cp de cada pano a até 0,02 da
    /// rodada inteira. Rodando de fato (25/12), as 4 direções pararam entre as iterações 138 e 149.
    /// </summary>
    [Theory]
    [InlineData("mez-0-grossa")]
    [InlineData("mez-90-grossa")]
    [InlineData("mez-180-grossa")]
    [InlineData("mez-270-grossa")]
    public void Recorded_runs_stop_early_with_nearly_the_same_cp(string name)
    {
        var series = Recorded(name);
        var full = series.Min(s => s.Count);
        var stop = StopAt(series);
        Assert.InRange(stop, OpenFoamRunner.MinimumIterations, (int)(0.6 * full));
        for (var k = 0; k < series.Count; k++)
            Assert.InRange(Cp(series[k].Take(stop).ToList()) - Cp(series[k]), -0.02, 0.02);
    }

    /// <summary>
    /// Cubo de Silsoe da validação contra o ensaio em escala real (SilsoeCubeTests, malha média, 800 iterações, rodada
    /// de 25/12/2026): nas faces laterais, na cobertura e a sotavento a média do Cp ainda anda até 0,1 em trechos de 50
    /// iterações, então a parada não pode disparar e o resultado contra o ensaio fica o da rodada inteira (pano 5, centro
    /// da face de barlavento, 1,02 contra 0,85).
    /// </summary>
    [Fact]
    public void Wandering_wake_does_not_stop_the_validation_cube()
    {
        var series = Recorded("silsoe-media");
        Assert.Equal(800, series.Min(s => s.Count));
        Assert.Equal(0, StopAt(series));
        Assert.InRange(Cp(series[4]), 0.85 - 0.05, 0.85 + 0.2);
    }

    private static List<List<double>> Recorded(string name) =>
        File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Data", "ParadaAntecipada", name + ".csv"))
            .Select(l => l.Split(',').Skip(1).Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToList()).ToList();

    // Primeira iteração em que o túnel pararia, ou 0 se não parar.
    private static int StopAt(List<List<double>> series) =>
        Enumerable.Range(1, series.Min(s => s.Count)).FirstOrDefault(n => OpenFoamRunner.CanStop(series.Select(s => (IReadOnlyList<double>)s.Take(n).ToList()).ToList()));

    private static double Cp(List<double> s) => s.Skip(s.Count - Math.Max(10, (int)(s.Count * OpenFoamRunner.AveragingWindow))).Average();
}
