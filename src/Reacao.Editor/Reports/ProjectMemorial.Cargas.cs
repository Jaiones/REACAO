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
        if (LoadsPerStorey(document, set, shares) is { } storeys)
            tables.Add(storeys);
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

    /// <summary>
    /// Carga vertical de cada pavimento, permanente e de uso, e a média por m² de laje: a conferência de Kimura (Informática
    /// aplicada em estruturas de concreto armado, 2007, cap. 5), em que laje esquecida ou carga em dobro salta à vista. O que
    /// não passa pelos pavimentos (viga baldrame, escada no térreo) fica na linha da base, e o total é a soma das reações.
    /// Pavimento que recebe carga de pano sobre barras (telhado, piso sem laje no modelo) sai sem a média: a carga não é só da
    /// laje. Nulo sem pavimento ou sem laje.
    /// </summary>
    internal static MemorialTable? LoadsPerStorey(StructuralModel document, ResultSet set, IReadOnlyList<PanelShare> shares)
    {
        if (set.Plumb is not { } model)
            return null;
        var (z0, levels) = StoreyBuilder.Levels(model);
        bool Flat(IReadOnlyList<Vector3> outline) => Math.Abs(PlaneGeometry.Normal(outline).Z) > 0.7;
        bool In(int i, IReadOnlyList<Vector3> outline) => outline.Average(v => v.Z) is var at && at > (i == 0 ? z0 : levels[i - 1]) + 1e-3 && at <= levels[i] + 1e-3;
        var areas = levels.Select((_, i) => document.Plates.Where(p => p.Kind == PlateKind.Slab && Flat(p.Outline) && In(i, p.Outline))
            .Sum(p => PlaneGeometry.Area(p.Outline) - (p.Openings ?? []).Sum(PlaneGeometry.Area))).ToList();
        if (areas.Sum() <= 0)
            return null;
        var onBars = shares.Where(s => !s.OnPlates).Select(s => s.Panel).ToHashSet();
        var panels = document.LoadPanels.Where(p => onBars.Contains(p.Id) && Flat(p.Outline)).ToList();
        var mixed = levels.Select((_, i) => panels.Any(p => In(i, p.Outline))).ToList();
        var loads = StoreyBuilder.VerticalLoads(model);
        var (dead, live) = (new double[levels.Count + 1], new double[levels.Count + 1]); // o último é a base
        // Dos casos que se excluem (a sobrecarga inteira e os arranjos dela) conta só o primeiro.
        var alternatives = document.LoadGroups.Where(g => g.Relation == LoadGroupRelation.Alternative).SelectMany(g => g.Cases.Skip(1)).Select(c => c.Name).ToHashSet();
        foreach (var state in set.States.Where(s => s.Kind == ResultKind.Case && !alternatives.Contains(s.Name)))
        {
            if (document.LoadCases.FirstOrDefault(c => c.Name == state.Name) is not { } load || state.State is not Reacao.Solver.AnalysisResult r)
                continue;
            var sum = load.Nature == LoadNature.Permanent ? dead : ResultDesignForces.Reducible(load) ? live : null;
            if (sum is null)
                continue;
            if (loads(r) is not { } storeys)
                return null;
            for (var i = 0; i < storeys.Count; i++)
                sum[i] += storeys[i];
            sum[^1] += r.Equilibrium.Reactions.Fz - storeys.Sum();
        }

        var total = dead.Sum() + live.Sum();
        if (total <= 0)
            return null;
        IReadOnlyList<string> Row(string name, double area, double g, double q, bool rate) => [name, area > 0 ? N(area, "0.0") : "—", N(g, "0.0"), N(q, "0.0"),
            rate && area > 0 ? N(g / area, "0.0") : "—", rate && area > 0 ? N(q / area, "0.0") : "—", rate && area > 0 ? N((g + q) / area, "0.0") : "—"];
        var rows = Enumerable.Range(0, levels.Count).Reverse().Select(i => Row(N(levels[i]), areas[i], dead[i], live[i], !mixed[i])).ToList();
        if (Math.Abs(dead[^1] + live[^1]) > 1e-3 * total)
            rows.Add(Row("base", 0, dead[^1], live[^1], false));
        rows.Add(Row("total", areas.Sum(), dead.Sum(), live.Sum(), !mixed.Contains(true)));
        return new MemorialTable("Carga vertical por pavimento, sem coeficientes (vigas, paredes e os pilares de baixo incluídos)",
            ["Cota (m)", "Área de laje (m²)", "Permanente (kN)", "Uso (kN)", "Permanente (kN/m²)", "Uso (kN/m²)", "Soma (kN/m²)"], rows);
    }

    /// <summary>
    /// Redução da NBR 6120 (6.12) aplicada: o que ela muda (só a força normal de dimensionamento dos pilares) e os pisos com
    /// o uso e o αₙ da Tabela 19, de cima para baixo, numa prumada que passa por todos eles. Nulo sem a opção ou sem piso redutível.
    /// </summary>
    internal static (string Text, MemorialTable Table, MemorialTable? Cuts)? LoadReductionApplied(StructuralModel document, ResultDesignForces? forces = null)
    {
        if (!document.Analysis.LoadReduction || !document.LoadReductionFloors.Any(f => f.Reducible))
            return null;
        var floors = document.LoadReductionFloors.OrderByDescending(f => f.Elevation).ToList();
        var alphas = Reacao.Codes.Nbr.Nbr6120.Edition2019.Rules.ReductionMultipliers(floors.Select(f => new Reacao.Codes.Nbr.FloorUse(f.Use, f.Reducible)).ToList());
        var cases = document.LoadCases.Where(ResultDesignForces.Reducible).Select(c => c.Name).ToList();
        var text = "Redução das cargas variáveis da ABNT NBR 6120:2019 (6.12 e Tabela 19) aplicada: a força normal de dimensionamento dos trechos de pilar usa a parcela " +
                   $"dos casos variáveis de uso ({(cases.Count == 0 ? "nenhum caso redutível" : string.Join(", ", cases))}) reduzida piso a piso, N = N da combinação − Σ γ·(N do caso − Σ αₙ·ΔNₙ). " +
                   "Vento, temperatura, ponte rolante e ações excepcionais não reduzem. Momentos, cortantes, reações de apoio, fundações e os diagramas seguem com a carga variável inteira.";
        var table = new MemorialTable("Pisos da redução (de cima para baixo)", ["Cota (m)", "Uso", "Redutível", "αₙ"],
            floors.Select((f, i) => (IReadOnlyList<string>)[N(f.Elevation), f.Use, f.Reducible ? "sim" : "não", N(alphas[i], "0.00")]).ToList());
        // O que saiu de cada trecho de pilar (o mesmo que a tela da redução mostra), por caso: o valor aplicado.
        MemorialTable? cuts = null;
        if (forces?.Reduction is { Count: > 0 } reduction)
        {
            var model = forces.Set.Model ?? document;
            var rows = reduction.OrderBy(kv => kv.Key).SelectMany(kv => kv.Value.Select(c =>
            {
                var m = model.Members.FirstOrDefault(x => x.Id == kv.Key);
                var where = m is null ? "—" : $"{N(m.Start.X)}; {N(m.Start.Y)}; {N(Math.Min(m.Start.Z, m.End.Z))} a {N(Math.Max(m.Start.Z, m.End.Z))}";
                return (IReadOnlyList<string>)[kv.Key.ToString(PtBr), where, c.Case, N(Math.Abs(c.Cut), "0.00")];
            })).ToList();
            cuts = new MemorialTable("Força normal tirada de cada trecho de pilar, por caso (antes do coeficiente da combinação)",
                ["Trecho", "x; y; z (m)", "Caso", "Redução de N (kN)"], rows);
        }

        return (text, table, cuts);
    }

    private static string Label(PanelShare s) => string.IsNullOrEmpty(s.Name) ? s.Panel.ToString(PtBr) : $"{s.Panel} ({s.Name})";

    private static string Ids(IReadOnlyList<int> ids) =>
        string.Join(", ", ids.Take(12).Select(i => i.ToString(PtBr))) + (ids.Count > 12 ? $" e mais {ids.Count - 12}" : "");
}
