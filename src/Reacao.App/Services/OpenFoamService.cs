using Reacao.OpenFoam;

namespace Reacao.App.Services;

/// <summary>
/// O que a tela pede à ponte com o OpenFOAM (ADR 0230). Separado para o view-model ser testado sem o OpenFOAM
/// instalado: os testes usam um dublê.
/// </summary>
public interface IOpenFoamService
{
    /// <summary>Acha a instalação pelo caminho das configurações (ou sozinho, com ele vazio); nula se não achar.</summary>
    Task<OpenFoamInstallation?> LocateAsync(string? configured, CancellationToken cancellationToken = default);

    /// <param name="progress">Recebe o passo do OpenFOAM que começa (blockMesh, snappyHexMesh, checkMesh, decomposePar, solver) e a fração da direção.</param>
    Task<OpenFoamRun> RunAsync(OpenFoamInstallation installation, OpenFoamCase foamCase, string directory,
        CancellationToken cancellationToken = default, IProgress<OpenFoamProgress>? progress = null);

    /// <summary>Continua a rodada que está em <paramref name="directory"/> com mais <paramref name="iterations"/>, sem refazer a malha.</summary>
    Task<OpenFoamRun> ContinueAsync(OpenFoamInstallation installation, OpenFoamCase foamCase, string directory, int iterations,
        CancellationToken cancellationToken = default, IProgress<OpenFoamProgress>? progress = null);

    /// <summary>A pasta guarda uma rodada que pode ser continuada.</summary>
    bool CanContinue(string directory);
}

/// <summary>A ponte de verdade.</summary>
public sealed class OpenFoamService : IOpenFoamService
{
    public static OpenFoamService Instance { get; } = new();

    public async Task<OpenFoamInstallation?> LocateAsync(string? configured, CancellationToken cancellationToken = default)
    {
        var path = string.IsNullOrWhiteSpace(configured) ? null : configured.Trim();
        if (OpenFoamLocator.Locate(path) is { } found)
            return found;
        // No Windows a instalação costuma estar no WSL (ADR 0230, decisão 8).
        if (path is null && OperatingSystem.IsWindows())
            return (await OpenFoamRunner.LocateWslAsync(cancellationToken)).OrderByDescending(i => i.IsTested).FirstOrDefault();
        return null;
    }

    public Task<OpenFoamRun> RunAsync(OpenFoamInstallation installation, OpenFoamCase foamCase, string directory,
        CancellationToken cancellationToken = default, IProgress<OpenFoamProgress>? progress = null) =>
        OpenFoamRunner.RunAsync(installation, foamCase, directory, cancellationToken: cancellationToken, progress: progress);

    public Task<OpenFoamRun> ContinueAsync(OpenFoamInstallation installation, OpenFoamCase foamCase, string directory, int iterations,
        CancellationToken cancellationToken = default, IProgress<OpenFoamProgress>? progress = null) =>
        OpenFoamRunner.ContinueAsync(installation, foamCase, directory, iterations, cancellationToken: cancellationToken, progress: progress);

    public bool CanContinue(string directory) => OpenFoamRunner.CanContinue(directory);
}
