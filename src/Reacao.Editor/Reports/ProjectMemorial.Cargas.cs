using Reacao.Codes.Memorial;
using Reacao.Core.Model;
using Reacao.Editor.Results;

namespace Reacao.Editor.Reports;

// Cargas lançadas contra as reações e repartição dos panos (pedido do coordenador depois do #955: terças fora do plano do
// telhado ficavam sem carga e a soma das reações batia, então nenhuma tela mostrava).
public static partial class ProjectMemorial
{
    /// <summary>Capítulo "Cargas e reações" e as pendências dele (barras sem carga do pano, carga perdida, desequilíbrio).</summary>
    internal static (MemorialChapter? Chapter, IReadOnlyList<string> Outside) Loads(StructuralModel document, ResultSet set)
    {
        var shares = PanelShares.Of(document);
        var cases = PanelShares.Cases(document, set, shares);
        var outside = new List<string>();
        var unloaded = shares.Where(s => s.Unloaded.Count > 0).ToList();
        if (unloaded.Count > 3) // uma linha por pano enchia a página de pendências com o mesmo texto
            outside.Add($"{unloaded.Count} panos com barra no plano do pano, dentro dele, sem carga do pano: {string.Join(", ", unloaded.Select(s => $"pano {Label(s)} ({Ids(s.Unloaded)})"))}; confira se os nós estão no plano.");
        else
            foreach (var s in unloaded)
                outside.Add($"Pano {Label(s)}: {s.Unloaded.Count} barra(s) no plano do pano, dentro dele, sem carga do pano ({Ids(s.Unloaded)}); confira se os nós estão no plano.");
        foreach (var s in shares.Where(s => s.Unassigned > 1e-3 * s.Area))
            outside.Add(s.Shares.Count == 0
                ? $"Pano {Label(s)}: nenhuma barra recebe a carga do pano ({N(s.Area)} m²); a carga dele não entra no cálculo."
                : $"Pano {Label(s)}: {N(s.Unassigned)} m² dos {N(s.Area)} m² sem barra perto; essa parte da carga não entra no cálculo.");
        foreach (var c in cases.Where(c => c.PanelsLost))
            outside.Add($"Caso \"{c.Case}\": {N(c.Panels - c.ToMembers)} kN da carga dos panos ({N(c.Panels)} kN) não chegaram às barras.");
        foreach (var c in cases.Where(c => c.Unbalanced))
            outside.Add($"Caso \"{c.Case}\": a soma das reações ({N(c.Reactions.Length)} kN) não equilibra as cargas aplicadas ({N(c.Applied.Length)} kN).");
        if (cases.Count == 0)
            return (null, outside);

        static string F(Reacao.Editor.Scene.Vec3 v) => $"{N(v.X, "0.0")}; {N(v.Y, "0.0")}; {N(v.Z, "0.0")}";
        var rows = cases.Select(c => (IReadOnlyList<string>)[c.Case, c.Panels > 0 ? N(c.Panels, "0.0") : "—", c.Panels > 0 ? N(c.ToMembers, "0.0") : "—",
            F(c.Applied), F(c.Reactions), c.PanelsLost || c.Unbalanced ? "não" : "sim"]).ToList();
        var failing = cases.Select((c, i) => (c, i)).Where(x => x.c.PanelsLost || x.c.Unbalanced).Select(x => x.i).ToHashSet();
        var tables = new List<MemorialTable>
        {
            new("Carga por caso", ["Caso", "Panos, Σ|q|·A (kN)", "Dos panos ao cálculo (kN)", "Cargas aplicadas Fx; Fy; Fz (kN)", "Reações Fx; Fy; Fz (kN)", "Confere"], rows)
                { Failing = failing },
        };
        if (shares.Count > 0)
        {
            tables.Add(new MemorialTable("Repartição dos panos", ["Pano", "Área (m²)", "Área sem barra (m²)", "Barras que recebem", "Maior área de influência (m²)", "Sem carga no plano"],
                shares.Select(s => (IReadOnlyList<string>)[Label(s), N(s.Area), s.Unassigned > 1e-3 * s.Area ? N(s.Unassigned) : "—", s.OnPlates ? "pela laje" : s.Shares.Count.ToString(PtBr),
                    s.Shares.Count == 0 ? "—" : $"{N(s.Shares.Values.Max())} (barra {s.Shares.MaxBy(kv => kv.Value).Key})",
                    s.Unloaded.Count == 0 ? "—" : Ids(s.Unloaded)]).ToList())
                { Failing = shares.Select((s, i) => (s, i)).Where(x => x.s.Unloaded.Count > 0 || x.s.Unassigned > 1e-3 * x.s.Area).Select(x => x.i).ToHashSet() });
        }

        return (new MemorialChapter("Cargas e reações",
            ["Por caso, a carga dos panos (pressão vezes área) e a parte que chegou às barras, e a resultante das cargas aplicadas no cálculo (com o peso próprio) contra a das reações. A repartição dos panos é a do cálculo; uma barra no plano do pano, dentro dele, que não recebe nada indica nó fora do plano ou barra excluída."],
            tables), outside);
    }

    private static string Label(PanelShare s) => string.IsNullOrEmpty(s.Name) ? s.Panel.ToString(PtBr) : $"{s.Panel} ({s.Name})";

    private static string Ids(IReadOnlyList<int> ids) =>
        string.Join(", ", ids.Take(12).Select(i => i.ToString(PtBr))) + (ids.Count > 12 ? $" e mais {ids.Count - 12}" : "");
}
