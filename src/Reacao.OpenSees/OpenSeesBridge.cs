using Reacao.Core.Model;

namespace Reacao.OpenSees;

/// <summary>Tudo o que uma execução pela ponte produziu: a exportação, a saída do processo e os resultados lidos.</summary>
public sealed record BridgeRun(ExportResult Export, OpenSeesRunOutput? Run, EngineResults Results);

/// <summary>
/// Os três passos da ponte numa chamada só: exporta, roda e lê. É a entrada que o <c>Reacao.Editor</c> e o
/// <c>Reacao.App</c> usam para os modos "OpenSees" e "Comparação" (ADR 0017, item 1).
/// </summary>
public static class OpenSeesBridge
{
    /// <summary>
    /// Resolve o modelo no OpenSees. Se algo não tem equivalente, nada roda e os resultados vêm vazios, com a lista
    /// do que faltou nos diagnósticos (<c>OPENSEES_MODO_BLOQUEADO</c> e <c>OPENSEES_SEM_EQUIVALENTE</c>).
    /// </summary>
    public static async Task<BridgeRun> RunAsync(
        StructuralModel model,
        IReadOnlyList<EngineAnalysis> analyses,
        OpenSeesInstallation installation,
        RunOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(installation);
        var export = OpenSeesExporter.Export(model, analyses, installation.Language);
        if (!export.Supported)
        {
            return new BridgeRun(export, null, EngineResults.Failed(installation.Engine, export.Blocking.ToArray()));
        }

        // Um prédio de 17 mil nós leva uns 10 minutos por combinação em 2ª ordem: o limite padrão cresce com o modelo.
        options ??= new RunOptions();
        var secondOrder = analyses.Count(a => a is StaticAnalysis { SecondOrder: true });
        var run = await OpenSeesRunner.RunAsync(installation, export.Script!, options with { Timeout = options.Timeout ?? RunOptions.DefaultTimeout + TimeSpan.FromMinutes(secondOrder * model.Nodes.Count / 1000.0) }, cancellationToken).ConfigureAwait(false);
        if (!run.Succeeded)
        {
            return new BridgeRun(export, run, EngineResults.Failed(installation.Engine, run.Diagnostics.ToArray()));
        }

        var results = OpenSeesResultReader.Read(run.ResultJson!, analyses, installation);
        return new BridgeRun(export, run, results with { Diagnostics = export.Notes.Concat(run.Diagnostics).Concat(results.Diagnostics).ToArray() });
    }

    /// <summary>
    /// Modo "Comparação": resolve no Reação e no OpenSees e compara. O Reação é a referência. As diferenças de
    /// formulação que se aplicam ao modelo e às análises vão junto, como explicação (<see cref="FormulationCatalog"/>).
    /// </summary>
    public static async Task<(ComparisonReport Report, EngineResults Reacao, BridgeRun OpenSees)> CompareAsync(
        StructuralModel model,
        IReadOnlyList<EngineAnalysis> analyses,
        OpenSeesInstallation installation,
        ComparisonOptions? comparison = null,
        RunOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var opensees = await RunAsync(model, analyses, installation, options, cancellationToken).ConfigureAwait(false);
        var reacao = ReacaoEngine.Run(model, analyses);
        var report = EngineComparer.Compare(reacao, opensees.Results, comparison, FormulationCatalog.Applicable(model, analyses), model, analyses);
        return (report, reacao, opensees);
    }
}
