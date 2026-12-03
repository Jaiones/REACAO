using Reacao.Core.Model;
using Reacao.OpenSees;

namespace Reacao.App.Services;

/// <summary>
/// O que a interface pede à ponte com o OpenSees (ADR 0080). Separado para os view-models serem testados sem o OpenSees
/// instalado: os testes usam um dublê.
/// </summary>
public interface IOpenSeesService
{
    Task<LocateResult> LocateAsync(string? pythonPath, CancellationToken cancellationToken = default);

    Task<UpdateCheck> CheckForUpdateAsync(OpenSeesInstallation? installation, CancellationToken cancellationToken = default);

    /// <summary>Termos de uso: endereço oficial, resumo e, havendo rede, o texto oficial.</summary>
    Task<OpenSeesTerms> FetchTermsAsync(CancellationToken cancellationToken = default);

    Task<InstallResult> InstallOrUpdateAsync(OpenSeesInstallation python, TermsAcceptance acceptance, CancellationToken cancellationToken = default);

    Task<BridgeRun> RunAsync(StructuralModel model, IReadOnlyList<EngineAnalysis> analyses, OpenSeesInstallation installation,
        CancellationToken cancellationToken = default);
}

/// <summary>A ponte de verdade.</summary>
public sealed class OpenSeesService : IOpenSeesService
{
    private static readonly Lazy<HttpClient> Http = new(() => new HttpClient { Timeout = TimeSpan.FromSeconds(20) });

    public static OpenSeesService Instance { get; } = new();

    public Task<LocateResult> LocateAsync(string? pythonPath, CancellationToken cancellationToken = default) =>
        OpenSeesLocator.LocateAsync(string.IsNullOrWhiteSpace(pythonPath) ? null : pythonPath.Trim(), cancellationToken);

    public Task<UpdateCheck> CheckForUpdateAsync(OpenSeesInstallation? installation, CancellationToken cancellationToken = default) =>
        OpenSeesLocator.CheckForUpdateAsync(installation, Http.Value, cancellationToken);

    public Task<OpenSeesTerms> FetchTermsAsync(CancellationToken cancellationToken = default) =>
        OpenSeesLicense.FetchAsync(Http.Value, cancellationToken);

    public Task<InstallResult> InstallOrUpdateAsync(OpenSeesInstallation python, TermsAcceptance acceptance, CancellationToken cancellationToken = default) =>
        OpenSeesInstaller.InstallOrUpdateAsync(python, acceptance, cancellationToken: cancellationToken);

    public Task<BridgeRun> RunAsync(StructuralModel model, IReadOnlyList<EngineAnalysis> analyses, OpenSeesInstallation installation,
        CancellationToken cancellationToken = default) =>
        OpenSeesBridge.RunAsync(model, analyses, installation, cancellationToken: cancellationToken);
}
