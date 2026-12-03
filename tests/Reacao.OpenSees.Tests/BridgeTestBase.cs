using Reacao.Core.Model;
using Reacao.OpenSees;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>Base dos testes que rodam o OpenSees: resolve nos dois motores, compara e imprime o quadro.</summary>
public abstract class BridgeTestBase
{
    protected BridgeTestBase(ITestOutputHelper output) => Output = output;

    protected ITestOutputHelper Output { get; }

    protected static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>Roda a comparação e imprime o resumo por grandeza e os maiores desvios.</summary>
    protected async Task<(ComparisonReport Report, EngineResults Reacao, BridgeRun OpenSees)> CompareAsync(
        StructuralModel model, IReadOnlyList<EngineAnalysis> analyses, double tolerance = 1e-9, ComparisonOptions? options = null)
    {
        var installation = OpenSeesAvailability.Require();
        var result = await OpenSeesBridge.CompareAsync(model, analyses, installation, options ?? new ComparisonOptions { RelativeTolerance = tolerance }, cancellationToken: Token);
        Print(result.Report);
        return result;
    }

    /// <summary>Compara e exige que tudo fique dentro da tolerância, sem análise falhada nem valor de fora.</summary>
    protected async Task<ComparisonReport> AssertAgreesAsync(StructuralModel model, IReadOnlyList<EngineAnalysis> analyses, double tolerance = 1e-9)
    {
        var (report, _, opensees) = await CompareAsync(model, analyses, tolerance);
        Assert.True(opensees.Export.Supported, "Exportação bloqueada: " + string.Join(" | ", opensees.Export.Blocking.Select(d => d.Message)));
        Assert.False(report.IsEmpty, "Nada foi comparado: " + string.Join(" | ", report.Diagnostics.Select(d => d.Message)));
        Assert.DoesNotContain(report.Diagnostics, d => d.Code is BridgeDiagnostics.NotCompared or BridgeDiagnostics.AnalysisFailed);
        Assert.True(report.Agrees, "Fora da tolerância: " + string.Join(" | ", report.LargestDeviations.Take(5).Select(i => $"{i.Analysis}: {i.Location} {i.Reference:G9} × {i.Other:G9}")));
        return report;
    }

    protected void Print(ComparisonReport report)
    {
        Output.WriteLine($"{report.Reference} × {report.Other}");
        foreach (var s in report.Summaries)
        {
            Output.WriteLine($"  {s.Analysis} | {EngineComparer.QuantityName(s.Quantity)}: {s.Count} valores, escala {s.Scale:E3}, maior dif. relativa {s.MaxRelativeDifference:E2}{(s.Agrees ? string.Empty : "  << FORA")} ({s.Worst?.Location})");
        }

        foreach (var d in report.Diagnostics)
        {
            Output.WriteLine($"  [{d.Code}] {d.Message}");
        }
    }
}
