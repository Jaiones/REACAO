using Reacao.Codes.Memorial;
using Reacao.Core.Model;
using Reacao.Editor.Results;

namespace Reacao.Editor.Reports;

// Lajes protendidas no memorial: os cabos (traçado, área, forças e perdas, grau), o ELU de flexão (17.2.2 e 17.2.4.1) e a abertura de fissuras com protensão parcial
// (17.3.3.2, Tabela 13.4), nas linhas que governam de cada faixa (PrestressDesignSummary).
public static partial class ProjectMemorial
{
    internal static IEnumerable<MemorialTable> PrestressDesign(StructuralModel document, ResultSet set)
    {
        var tendons = document.Plates.Where(p => p.Kind == PlateKind.Slab && p.Tendons is { Count: > 0 }).OrderBy(p => p.Id)
            .SelectMany(p => p.Tendons!.Select(t => (Plate: p, T: t, F: SlabChecks.SegmentForces(p, t)))).ToList();
        if (tendons.Count > 0)
        {
            yield return new MemorialTable("Lajes protendidas: cabos (traçado, área, forças depois das perdas imediatas e progressivas, grau de protensão)",
                ["Laje", "Cabo", "Caso", "Traçado: pontos, ℓ (m), e mín./máx. (cm)", "Ap (cm²)", "P0 (kN)", "P mín. após imediatas (kN)",
                    "Perdas progressivas (%)", "P∞ mín. (kN)", "Aderência", "Protensão"],
                tendons.Select(x =>
                {
                    var length = x.T.Path.Zip(x.T.Path.Skip(1), (a, b) => (b - a).Length).Sum();
                    var pMin = x.F.DefaultIfEmpty(x.T.JackingForce).Min();
                    return (IReadOnlyList<string>)[string.IsNullOrEmpty(x.Plate.Name) ? $"L{x.Plate.Id}" : x.Plate.Name, x.T.Name, x.T.LoadCase,
                        $"{x.T.Path.Count}, {N(length)}, {N(x.T.Eccentricities.Min() * 100, "0.#")}/{N(x.T.Eccentricities.Max() * 100, "0.#")}",
                        x.T.Area is { } a ? N(a * 1e4, "0.00") + (x.T.Strands is { } n ? $" ({n} cord.)" : "") : "—",
                        N(x.T.JackingForce, "0"), $"{N(pMin, "0")} ({N(100 * (1 - pMin / x.T.JackingForce), "0.#")} %)",
                        N(100 * x.T.LongTermLosses, "0.#"), N(pMin * (1 - x.T.LongTermLosses), "0"),
                        x.T.Bonded ? "aderente" : "não aderente",
                        x.T.Prestressing switch { PrestressLevel.Complete => "completa", PrestressLevel.Limited => "limitada", _ => "parcial" }];
                }).ToList());
        }

        var ultimate = PrestressDesignSummary.Ultimate(SlabChecks.PrestressedUltimate(document, set));
        if (ultimate.Count > 0)
        {
            yield return new MemorialTable("Lajes protendidas: flexão no ELU por faixa (17.2.2 e 17.2.4.1), estação que governa",
                ["Laje", "Direção", "Faixa", "Estação (m)", "Face", "Combinação", "Md hiper. (kN·m)", "Miso (kN·m)", "σpd (MPa)", "As (cm²/m)", "x/d", "Situação"],
                ultimate.Select(r => (IReadOnlyList<string>)[Slab(r.Plate, r.Name), r.Direction.ToString(), Strip(r.Strip, r.From, r.To), N(r.Station), r.Top ? "superior" : "inferior",
                    r.Combination, N(r.Md), N(r.Miso), r.Ap > 0 ? N(r.Result.SigmaPd / 1000, "0") : "sem cabo", N(r.AsPerMeter * 1e4), N(r.Result.XOverD, "0.00"),
                    (r.Result.Error ?? (r.Ok ? "atende" : "NÃO ATENDE: a malha gravada é menor que a As"))
                        + (r.GammaN > 1 + 1e-9 ? $"; Md com γn = {N(r.GammaN, "0.00")} de laje em balanço (Tabela 13.2)" : "")]).ToList())
            {
                Failing = ultimate.Select((r, i) => (r, i)).Where(t => !t.r.Ok).Select(t => t.i).ToHashSet(),
            };
        }

        var shear = SlabChecks.PrestressedShear(document, set);
        if (shear.Count > 0)
        {
            yield return new MemorialTable("Lajes protendidas: força cortante sem armadura transversal por faixa (19.4.1), estação que governa",
                ["Laje", "Direção", "Faixa", "Estação (m)", "Combinação", "VSd (kN/m)", "σcp (MPa)", "VRd1 (kN/m)", "VSd/VRd1", "Situação"],
                shear.Select(r => (IReadOnlyList<string>)[Slab(r.Plate, r.Name), r.Direction.ToString(), Strip(r.Strip, r.From, r.To), N(r.Station), r.Combination,
                    N(r.Vsd), N(r.SigmaCp / 1000), N(r.Vrd1), N(r.Utilization, "0.00"),
                    r.Ok ? "atende" : "NÃO ATENDE" + (r.ThicknessOk ? "" : $": espessura menor que {N(r.Thickness.Minimum * 100, "0")} cm (13.2.4.1)")]).ToList())
            {
                Failing = shear.Select((r, i) => (r, i)).Where(t => !t.r.Ok).Select(t => t.i).ToHashSet(),
            };
        }

        var deflection = SlabChecks.PrestressedDeflection(document, set);
        if (deflection.Count > 0)
        {
            yield return new MemorialTable("Lajes protendidas: flecha na quase permanente (17.3.2.1.3 e Tabela 13.3), elástica com P∞ vezes Ic/Ieq e (1 + φ)",
                ["Laje", "Combinação", "ℓ (m)", "Elástica (mm)", "Ic/Ieq", "φ", "Flecha (mm)", "Limite ℓ/250 (mm)", "Situação"],
                deflection.Select(r => (IReadOnlyList<string>)[r.Name, r.Combination, N(r.Span), N(r.Elastic * 1000, "0.0"), N(r.Stiffness, "0.00"),
                    N(r.Creep, "0.00"), N(r.Deflection * 1000, "0.0"), N(r.Limit * 1000, "0.0"),
                    r.Ok ? r.Uncracked ? "atende" : "atende (fissurada, Ieq de Branson)" : "NÃO ATENDE"]).ToList())
            {
                Failing = deflection.Select((r, i) => (r, i)).Where(t => !t.r.Ok).Select(t => t.i).ToHashSet(),
            };
        }

        var cracking = PrestressDesignSummary.Cracking(SlabChecks.PrestressedCracking(document, set));
        if (cracking.Count > 0)
        {
            yield return new MemorialTable("Lajes protendidas: abertura de fissuras com protensão parcial (ELS-W, 17.3.3.2 e Tabela 13.4), estação que governa",
                ["Laje", "Direção", "Faixa", "Estação (m)", "Face", "Combinação", "N (kN)", "M (kN·m)", "As (cm²)", "σs (MPa)", "wk / limite (mm)", "Situação"],
                cracking.Select(r => (IReadOnlyList<string>)[Slab(r.Plate, r.Name), r.Direction.ToString(), Strip(r.Strip, r.From, r.To), N(r.Station), r.Top ? "superior" : "inferior",
                    r.Combination, N(r.N), N(r.M), N(r.As * 1e4), N(r.SteelStress / 1000, "0"), $"{N(r.Wk * 1000, "0.00")} / {N(r.WkLimit * 1000, "0.0")}",
                    r.Ok ? "atende" : "NÃO ATENDE"]).ToList())
            {
                Failing = cracking.Select((r, i) => (r, i)).Where(t => !t.r.Ok).Select(t => t.i).ToHashSet(),
            };
        }
    }

    private static string Strip(string strip, double from, double to) => to > from ? $"{strip} ({N(from)} a {N(to)} m)" : strip;
}
