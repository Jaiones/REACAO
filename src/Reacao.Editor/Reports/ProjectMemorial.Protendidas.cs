using Reacao.Codes.Memorial;
using Reacao.Core.Model;
using Reacao.Editor.Results;

namespace Reacao.Editor.Reports;

// Lajes protendidas no memorial: o ELU de flexão (17.2.2 e 17.2.4.1) e a abertura de fissuras com protensão parcial
// (17.3.3.2, Tabela 13.4), nas linhas que governam de cada faixa (PrestressDesignSummary).
public static partial class ProjectMemorial
{
    internal static IEnumerable<MemorialTable> PrestressDesign(StructuralModel document, ResultSet set)
    {
        var ultimate = PrestressDesignSummary.Ultimate(SlabChecks.PrestressedUltimate(document, set));
        if (ultimate.Count > 0)
        {
            yield return new MemorialTable("Lajes protendidas: flexão no ELU por faixa (17.2.2 e 17.2.4.1), estação que governa",
                ["Laje", "Direção", "Faixa", "Estação (m)", "Face", "Combinação", "Md hiper. (kN·m)", "Miso (kN·m)", "σpd (MPa)", "As (cm²/m)", "x/d", "Situação"],
                ultimate.Select(r => (IReadOnlyList<string>)[Slab(r.Plate, r.Name), r.Direction.ToString(), Strip(r.Strip, r.From, r.To), N(r.Station), r.Top ? "superior" : "inferior",
                    r.Combination, N(r.Md), N(r.Miso), N(r.Result.SigmaPd / 1000, "0"), N(r.AsPerMeter * 1e4), N(r.Result.XOverD, "0.00"),
                    r.Result.Error ?? "atende"]).ToList())
            {
                Failing = ultimate.Select((r, i) => (r, i)).Where(t => !t.r.Ok).Select(t => t.i).ToHashSet(),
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
