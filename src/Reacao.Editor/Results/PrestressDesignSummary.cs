namespace Reacao.Editor.Results;

/// <summary>
/// Linhas que governam do ELU e do ELS-W das lajes protendidas (<see cref="SlabChecks.PrestressedUltimate"/> e
/// <see cref="SlabChecks.PrestressedCracking"/>), para a tela e o memorial: por laje, direção, faixa e face, a estação de
/// maior armadura (ou a primeira com erro) e a de maior wk/wk,lim, entre todas as combinações (o SlabChecks já dá a
/// pior estação de cada faixa por combinação).
/// </summary>
public static class PrestressDesignSummary
{
    public static IReadOnlyList<PrestressedUltimateRow> Ultimate(IEnumerable<PrestressedUltimateRow> rows) =>
        rows.GroupBy(r => (r.Plate, r.Direction, r.Strip, r.From, r.Top))
            .Select(g => g.FirstOrDefault(r => !r.Ok) ?? g.MaxBy(r => r.AsPerMeter)!)
            .OrderBy(r => r.Plate).ThenBy(r => r.Direction).ThenBy(r => r.From).ThenBy(r => r.Top)
            .ToList();

    public static IReadOnlyList<PrestressedCrackRow> Cracking(IEnumerable<PrestressedCrackRow> rows) =>
        rows.GroupBy(r => (r.Plate, r.Direction, r.Strip, r.From, r.Top))
            .Select(g => g.MaxBy(r => r.WkLimit > 0 ? r.Wk / r.WkLimit : r.Wk)!)
            .OrderBy(r => r.Plate).ThenBy(r => r.Direction).ThenBy(r => r.From).ThenBy(r => r.Top)
            .ToList();
}
