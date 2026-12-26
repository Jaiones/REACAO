using Xunit;

namespace Reacao.OpenFoam.Tests;

/// <summary>
/// Rodada completa pela ponte num OpenFOAM instalado (categoria "OpenFoam"; REACAO_OPENFOAM com o etc/bashrc). Não é
/// validação (F.4): só confere que o caminho inteiro funciona e que o sinal do Cp faz sentido no galpão a 0°, com o
/// oitão x = 0 (pano 3) a barlavento e o x = 40 (pano 4) a sotavento.
/// </summary>
[Trait("Category", "OpenFoam")]
public class RealRunTests
{
    [Fact]
    public async Task Shed_runs_and_gives_windward_pressure_and_leeward_suction()
    {
        var bashrc = Environment.GetEnvironmentVariable("REACAO_OPENFOAM");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(bashrc), "OpenFOAM não indicado (REACAO_OPENFOAM).");
        var installation = OpenFoamLocator.Locate(bashrc)!;
        var foamCase = OpenFoamCaseBuilder.Build(OpenFoamCaseTests.Shed(), Reacao.Codes.Nbr.Nbr6123.Edition2023, 30, 1,
            Reacao.Codes.Nbr.TerrainCategory.III, null, 3, 0, installation.Line, MeshLevel.Coarse, iterations: 300);
        // Espaço de propósito: o OpenFOAM recusa esse caminho e a ponte roda numa pasta de trabalho (log do João, 19/12).
        var dir = Path.Combine(Path.GetTempPath(), "Ambiente de Trabalho " + Guid.NewGuid().ToString("N"));
        try
        {
            var steps = new Steps();
            var run = await OpenFoamRunner.RunAsync(installation, foamCase, dir, TimeSpan.FromMinutes(20), TestContext.Current.CancellationToken, steps);
            Assert.Equal(["blockMesh", "snappyHexMesh", "checkMesh", "decomposePar", foamCase.Solver], steps.All.Select(p => p.Step).Distinct());
            Assert.Contains(steps.All, p => p.Text.StartsWith(foamCase.Solver + ", iteração ", StringComparison.Ordinal));
            var residuals = steps.All.SelectMany(p => p.Residuals).ToList();
            Assert.NotEmpty(residuals);
            Assert.All(residuals, r => Assert.InRange(r.Residual, 1e-8, 1.0));
            var fractions = steps.All.Select(p => p.Fraction).ToList();
            Assert.Equal(fractions.Order(), fractions);
            Assert.Equal(1, fractions[^1]);
            var cp = run.Coefficients.ToDictionary(k => k.Panel, k => k.Cp);
            Assert.InRange(cp[3], 0.5, 1.0);
            Assert.True(cp[4] < 0, $"Cp a sotavento = {cp[4]}");
            Assert.True(cp[5] < 0 && cp[6] < 0, "Cobertura deveria estar em sucção.");

            // Janela do vento: a montante o vento sopra em +X; no oitão a barlavento (x = 0) a maior parte das faces tem Cp > 0.
            var field = OpenFoamFlowField.Read(foamCase, dir);
            var upstream = field.Horizontal.Points.Select((p, i) => (p, v: field.Horizontal.Velocities[i])).Where(t => t.p.X < -20).ToList();
            Assert.NotEmpty(upstream);
            Assert.All(upstream, t => Assert.True(t.v.X > 10 && Math.Abs(t.v.Y) < 0.3 * t.v.X));
            Assert.NotEmpty(field.Vertical.Points);
            var windward = field.Building.Points.Select((p, i) => (p, cp: field.Building.Cp[i])).Where(t => Math.Abs(t.p.X) < 0.01).ToList();
            Assert.True(windward.Count(t => t.cp > 0) > 0.8 * windward.Count);

            var saved = OpenFoamWindTunnel.ToDirection(installation, foamCase, run, field);
            Assert.Empty(saved.Validate());
            Assert.InRange(saved.Horizontal!.Points.Count, 100, OpenFoamWindTunnel.DefaultMaxPoints);
            TestContext.Current.SendDiagnosticMessage($"Campos: horizontal {field.Horizontal.Points.Count}, vertical {field.Vertical.Points.Count}, faces {field.Building.Points.Count} pontos.");
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    /// <summary>"Continuar cálculo" (como no RWIND): 120 iterações e mais 60 a partir da última, sem refazer a malha, pela pasta de trabalho.</summary>
    [Fact]
    public async Task Run_continues_from_the_last_iteration()
    {
        var bashrc = Environment.GetEnvironmentVariable("REACAO_OPENFOAM");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(bashrc), "OpenFOAM não indicado (REACAO_OPENFOAM).");
        var installation = OpenFoamLocator.Locate(bashrc)!;
        var foamCase = OpenFoamCaseBuilder.Build(OpenFoamCaseTests.Shed(), Reacao.Codes.Nbr.Nbr6123.Edition2023, 30, 1,
            Reacao.Codes.Nbr.TerrainCategory.III, null, 3, 0, installation.Line, MeshLevel.Coarse, iterations: 120);
        var dir = Path.Combine(Path.GetTempPath(), "Ambiente de Trabalho " + Guid.NewGuid().ToString("N"));
        string? work = null;
        try
        {
            Assert.False(OpenFoamRunner.CanContinue(dir));
            await OpenFoamRunner.RunAsync(installation, foamCase, dir, TimeSpan.FromMinutes(20), TestContext.Current.CancellationToken, stopWhenStable: false);
            Assert.True(OpenFoamRunner.CanContinue(dir));
            work = File.ReadAllText(Path.Combine(dir, OpenFoamRunner.ResumeFile)).Trim();
            Assert.True(Directory.Exists(work)); // fica para continuar

            var steps = new Steps();
            var run = await OpenFoamRunner.ContinueAsync(installation, foamCase, dir, 60, TimeSpan.FromMinutes(20), TestContext.Current.CancellationToken, steps,
                stopWhenStable: false);
            Assert.Equal([foamCase.Solver], steps.All.Select(p => p.Step).Distinct()); // sem malha
            Assert.All(OpenFoamRunner.Series(foamCase, dir), s => Assert.Equal(180, s.Count));
            Assert.DoesNotContain(run.Messages, m => m.StartsWith("O solver parou", StringComparison.Ordinal));
            Assert.InRange(run.Coefficients.Single(k => k.Panel == 3).Cp, 0.5, 1.0);
            Assert.NotEmpty(OpenFoamFlowField.Read(foamCase, dir).Building.Points);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            if (work is { Length: > 0 } && Directory.Exists(work)) Directory.Delete(work, true);
        }
    }

    /// <summary>Cancelar durante o solver, pela pasta de trabalho: nenhum processo do caso sobra e a pasta de trabalho some.</summary>
    [Fact]
    public async Task Cancel_during_the_solver_leaves_no_process_behind()
    {
        var bashrc = Environment.GetEnvironmentVariable("REACAO_OPENFOAM");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(bashrc), "OpenFOAM não indicado (REACAO_OPENFOAM).");
        var installation = OpenFoamLocator.Locate(bashrc)!;
        var foamCase = OpenFoamCaseBuilder.Build(OpenFoamCaseTests.Shed(), Reacao.Codes.Nbr.Nbr6123.Edition2023, 30, 1,
            Reacao.Codes.Nbr.TerrainCategory.III, null, 3, 0, installation.Line, MeshLevel.Coarse);
        var dir = Path.Combine(Path.GetTempPath(), "Ambiente de Trabalho " + Guid.NewGuid().ToString("N"));
        var before = Directory.Exists("/tmp/reacao-openfoam") ? Directory.GetDirectories("/tmp/reacao-openfoam").ToHashSet() : [];
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var steps = new Steps(p => { if (p.Step == foamCase.Solver && p.Fraction > 0.3) cancel.Cancel(); });
        try
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                OpenFoamRunner.RunAsync(installation, foamCase, dir, TimeSpan.FromMinutes(20), cancel.Token, steps));
            await Task.Delay(2000, TestContext.Current.CancellationToken);
            Assert.False(File.Exists(Path.Combine(dir, OpenFoamRunner.ResumeFile)));
            Assert.DoesNotContain(Directory.GetDirectories("/tmp/reacao-openfoam"), d => !before.Contains(d)); // pasta de trabalho apagada
            // Roda sozinho: nenhum outro caso aberto nesta máquina durante o teste.
            Assert.DoesNotContain(System.Diagnostics.Process.GetProcesses(), p => p.ProcessName is "simpleFoam" or "foamRun" or "mpirun");
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    private sealed class Steps(Action<OpenFoamProgress>? onReport = null) : IProgress<OpenFoamProgress>
    {
        public List<OpenFoamProgress> All { get; } = [];
        public void Report(OpenFoamProgress value) { lock (All) All.Add(value); onReport?.Invoke(value); }
    }
}
