using Reacao.Editor.Results;

namespace Reacao.App.ViewModels;

/// <summary>Uma grandeza nos dois cálculos.</summary>
public sealed record RunComparisonRow(string Quantity, string Before, string After, string Change);

// Comparar o cálculo atual com o anterior do mesmo modelo (massa, deslocamento, aproveitamento), em arquivo próprio.
public sealed partial class MainWindowViewModel
{
    // Cálculos guardados para a comparação; o resumo (linha elástica de todas as barras) só é feito ao comparar.
    private (ResultSet Set, Reacao.Editor.Document.ModelDocument Document, double? Utilization)? _previousRun, _currentRun;

    private void RememberRun(ResultSet set, Reacao.Editor.Document.ModelDocument doc)
    {
        if (!set.HasResults)
            return;
        lock (_memorialLock)
            _memorialBuilt = null; // o memorial guardado é do cálculo anterior e o seguraria na memória
        _previousRun = WithChecks(_currentRun);
        _currentRun = (set, doc, null);
    }

    // O aproveitamento vale o da verificação que rodou com aquele cálculo, se rodou.
    private (ResultSet Set, Reacao.Editor.Document.ModelDocument Document, double? Utilization)? WithChecks(
        (ResultSet Set, Reacao.Editor.Document.ModelDocument Document, double? Utilization)? run) =>
        run is { Utilization: null } r && MemberChecks?.Set == r.Set && MemberChecks.Rows.Count > 0
            ? r with { Utilization = MemberChecks.Rows.Max(x => x.Utilization) }
            : run;

    public void CompareRuns() => Track(CompareRunsAsync());

    public async Task CompareRunsAsync()
    {
        if (_previousRun is not { } before || WithChecks(_currentRun) is not { } after)
        {
            Message = _l["runs.needTwo"];
            return;
        }

        var (a, b) = await Task.Run(() => (RunSummary.Of(before.Set, before.Document, before.Utilization)!, RunSummary.Of(after.Set, after.Document, after.Utilization)!));
        await Dialogs.ShowRunComparisonAsync(_l["runs.title"], RunComparison(a, b));
    }

    public IReadOnlyList<RunComparisonRow> RunComparison(RunSummary before, RunSummary after)
    {
        var c = _l.Culture;
        string Change(double? a, double? b) => a is > 0 && b is { } v ? (v / a.Value - 1).ToString("+0.0 %;-0.0 %;0 %", c) : "—";
        string Where(RunSummary r) => _l.Format(r.Member > 0 ? "runs.atMember" : "runs.atNode", (r.MaxDisplacement * 1000).ToString("0.00", c),
            r.Member > 0 ? r.Member : r.Node, r.State);
        string Pct(double? u) => u is { } v ? v.ToString("P0", c) : _l["runs.notChecked"];
        return
        [
            new(_l["runs.mass"], before.Mass.ToString("N0", c), after.Mass.ToString("N0", c), Change(before.Mass, after.Mass)),
            new(_l["runs.displacement"], Where(before),
                Where(after),
                Change(before.MaxDisplacement, after.MaxDisplacement)),
            new(_l["runs.utilization"], Pct(before.MaxUtilization), Pct(after.MaxUtilization), Change(before.MaxUtilization, after.MaxUtilization)),
        ];
    }
}
