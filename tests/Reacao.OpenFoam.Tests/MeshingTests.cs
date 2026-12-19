using System.Diagnostics;
using Xunit;

namespace Reacao.OpenFoam.Tests;

/// <summary>
/// Malha do caso gerado num OpenFOAM de verdade (categoria "OpenFoam"). Roda com REACAO_OPENFOAM apontando o
/// etc/bashrc de uma instalação, ou com REACAO_OPENFOAM_DOCKER = "imagem|etc/bashrc" (por exemplo
/// "opencfd/openfoam-run:2506|/usr/lib/openfoam/openfoam2506/etc/bashrc"); sem nenhuma das duas, é pulado.
/// Conferido em 19/12/2026 com a OpenCFD v2506 e a Foundation 11 (imagens oficiais em contêiner).
/// </summary>
[Trait("Category", "OpenFoam")]
public class MeshingTests
{
    [Fact]
    public void Shed_case_meshes_with_one_patch_per_panel()
    {
        var bashrc = Environment.GetEnvironmentVariable("REACAO_OPENFOAM");
        var docker = Environment.GetEnvironmentVariable("REACAO_OPENFOAM_DOCKER");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(bashrc) && string.IsNullOrWhiteSpace(docker), "OpenFOAM não indicado (REACAO_OPENFOAM ou REACAO_OPENFOAM_DOCKER).");

        var image = docker?.Split('|')[0];
        bashrc = string.IsNullOrWhiteSpace(docker) ? bashrc! : docker.Split('|')[1];
        // No contêiner o bashrc não é legível daqui: o pacote da OpenCFD fica em /usr/lib/openfoam.
        var line = image is null ? OpenFoamLocator.Inspect(bashrc)!.Line
            : bashrc.StartsWith("/usr/lib/openfoam/", StringComparison.Ordinal) ? OpenFoamLine.OpenCfd : OpenFoamLine.Foundation;

        var dir = Path.Combine(Path.GetTempPath(), "reacao-of-malha-" + Guid.NewGuid().ToString("N"));
        try
        {
            OpenFoamCaseTests.Build(90, line, MeshLevel.Coarse).WriteTo(dir);
            var script = $"source {bashrc} >/dev/null 2>&1; cd {(image is null ? dir : "/case")} && blockMesh > log.blockMesh 2>&1 && snappyHexMesh -overwrite > log.snappyHexMesh 2>&1 && checkMesh -constant > log.checkMesh 2>&1";
            var start = image is null
                ? new ProcessStartInfo("bash", ["-c", script])
                : new ProcessStartInfo("docker", ["run", "--rm", "--entrypoint", "bash", "-u", "0", "-v", $"{dir}:/case", image, "-c", script]);
            using var process = Process.Start(start)!;
            Assert.True(process.WaitForExit(TimeSpan.FromMinutes(10)), "Malha não terminou em 10 minutos.");
            var log = File.ReadAllText(Path.Combine(dir, "log.checkMesh"));
            Assert.Contains("Mesh OK.", log);
            for (var panel = 1; panel <= 6; panel++) Assert.Contains(OpenFoamCase.PatchName(panel), log);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}
