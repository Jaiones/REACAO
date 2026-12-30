using Reacao.Catalogs.Slabs;
using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using Reacao.Core.Preprocessing;

namespace Reacao.Editor.Results;

/// <summary>Laje mista de steel deck: a faixa que governa, com o vão dela e a verificação do Anexo N da NBR 8800.</summary>
/// <param name="Data">Dados adotados que o arquivo não guarda (espessura da chapa, f_ck, f_y).</param>
public sealed record DeckSlabRow(int Plate, string Name, string Product, int Strips, double Span, DeckSlabData? Data,
    MemberCheckResult? Result, string? Error);

public static partial class SlabChecks
{
    /// <summary>f_y adotado da chapa quando o arquivo não diz, kN/m² (aço ZAR-280 das chapas nacionais).</summary>
    public const double DeckFy = 280e3;

    /// <summary>
    /// Lajes mistas de steel deck (ADR 0132): cada faixa do cálculo vai a <see cref="Nbr8800CompositeSlabStrip.Check"/>
    /// e fica a de maior aproveitamento. Sem dados no arquivo, adota a chapa mais fina do catálogo, f_y de
    /// <see cref="DeckFy"/>, o f_ck pelo nome do concreto e nenhum m-k (cisalhamento longitudinal sem verificar).
    /// </summary>
    public static IReadOnlyList<DeckSlabRow> SteelDeck(StructuralModel document, ResultSet set)
    {
        var plates = document.Plates.Where(p => p.Kind == PlateKind.Slab && p.System is { Type: SlabType.SteelDeck }).OrderBy(p => p.Id).ToList();
        if (plates.Count == 0 || set.Plumb is null)
            return [];
        var forces = new ResultDesignForces(set);
        var ultimate = forces.Combinations.Where(c => c.Ultimate).Select(c => c.Name).ToList();
        var ribs = AnalysisRunner.RibsOf(set.Plumb) ?? AnalysisModel.Build(document).PlateRibs;
        // Lajes e faixas em paralelo; a ordem e a escolha da que governa ficam.
        // Flecha de N.3.2.2: só as ações variáveis de uso (o vento e a temperatura não carregam a laje na vertical).
        var variable = document.LoadCases.Where(c => c.Nature == LoadNature.Variable && !document.IsPartialArrangement(c)).Select(c => c.Name).ToList();
        return plates.AsParallel().AsOrdered().Select(p => DeckOf(p, ribs.GetValueOrDefault(p.Id) ?? [], forces, ultimate, variable,
            Concentrated(document, set.Plumb, p, forces, ultimate))).ToList();
    }

    /// <summary>
    /// Cargas concentradas sobre a laje horizontal, para a punção (N.3.1.4): força de nó dentro do contorno (sem estar na
    /// borda), com o valor de cada combinação última pelos fatores dos casos, e barra quase vertical (pilar) com a ponta
    /// dentro do contorno, com o esforço normal nessa ponta e a menor dimensão da seção nos dois lados da área carregada.
    /// </summary>
    internal static List<ConcentratedDeckLoad> Concentrated(StructuralModel document, StructuralModel analysis, Plate plate, IDesignForces forces, IReadOnlyList<string> ultimate)
    {
        var loads = new List<ConcentratedDeckLoad>();
        var z = plate.Outline[0].Z;
        if (plate.Outline.Any(v => Math.Abs(v.Z - z) > 1e-6))
            return loads;
        bool Inside(Node n)
        {
            if (Math.Abs(n.Z - z) > 1e-3)
                return false;
            var o = plate.Outline;
            var inside = false;
            for (int i = 0, j = o.Count - 1; i < o.Count; j = i++)
            {
                var (a, b) = (o[i], o[j]);
                // Na borda (sobre a viga ou o apoio), não há punção.
                var (ex, ey) = (b.X - a.X, b.Y - a.Y);
                var len2 = ex * ex + ey * ey;
                var t = len2 > 0 ? Math.Clamp(((n.X - a.X) * ex + (n.Y - a.Y) * ey) / len2, 0, 1) : 0;
                if (Math.Pow(a.X + t * ex - n.X, 2) + Math.Pow(a.Y + t * ey - n.Y, 2) < 1e-6)
                    return false;
                if ((a.Y > n.Y) != (b.Y > n.Y) && n.X < (b.X - a.X) * (n.Y - a.Y) / (b.Y - a.Y) + a.X)
                    inside = !inside;
            }

            return inside;
        }

        var combos = analysis.Combinations.ToDictionary(c => c.Name);
        foreach (var node in document.Nodes.Where(Inside))
        {
            var byCase = document.LoadCases.Select(c => (c.Name, Fz: c.NodalLoads.Where(l => l.Node.Id == node.Id).Sum(l => l.Fz))).Where(t => t.Fz != 0).ToDictionary(t => t.Name, t => t.Fz);
            if (byCase.Count > 0)
                loads.Add(new($"força no nó {node.Id}", 0, 0, ultimate.ToDictionary(c => c, c => combos.TryGetValue(c, out var k)
                    ? Math.Abs(k.Terms.Sum(t => t.Factor * byCase.GetValueOrDefault(t.Case.Name))) : (double?)null)));
            foreach (var m in document.Members.Where(m => m.Start.Id == node.Id || m.End.Id == node.Id))
            {
                var (dx, dy, dz) = (m.End.X - m.Start.X, m.End.Y - m.Start.Y, m.End.Z - m.Start.Z);
                if (Math.Abs(dz) < 0.7 * Math.Sqrt(dx * dx + dy * dy + dz * dz))
                    continue;
                var size = m.Section.Bounds is { } bd ? Math.Min(bd.YMax - bd.YMin, bd.ZMax - bd.ZMin) : 0;
                var atStart = m.Start.Id == node.Id;
                loads.Add(new($"pilar {m.Id} no nó {node.Id}", size, size, ultimate.ToDictionary(c => c, c =>
                {
                    var st = forces.Stations(m.Id, c);
                    return st.Count == 0 ? (double?)null : Math.Abs((atStart ? st[0] : st[^1]).N);
                })));
            }
        }

        return loads;
    }

    private static DeckSlabRow DeckOf(Plate plate, IReadOnlyList<int> strips, ResultDesignForces forces, IReadOnlyList<string> ultimate, IReadOnlyList<string> variable, IReadOnlyList<ConcentratedDeckLoad> concentrated)
    {
        var sys = plate.System! with { StripWidth = plate.System!.StripWidthIn(plate.Outline) }; // a largura que o cálculo usou
        var name = string.IsNullOrEmpty(plate.Name) ? $"L{plate.Id}" : plate.Name;
        var product = sys.Product ?? "";
        DeckSlabRow Fail(string error) => new(plate.Id, name, product, strips.Count, 0, null, null, error);
        if (Fck(plate.Material) is not { } fck)
            return Fail($"O nome do concreto \"{plate.Material.Name}\" não diz a classe (C20 a C90).");
        if (SlabCatalog.Embedded.Find(product) is not SteelDeck deck || deck.Thicknesses.Count == 0)
            return Fail($"A chapa \"{product}\" não está no catálogo de lajes.");
        if (strips.Count == 0)
            return Fail("O cálculo não gerou faixas para esta laje.");
        if (ultimate.Count == 0)
            return Fail("Não há combinações últimas nos resultados.");

        var data = new DeckSlabData(deck.Thicknesses.Min(), fck * 1000, DeckFy);
        (MemberCheckResult Result, double Span)? worst = null;
        var checkedStrips = strips.AsParallel().AsOrdered().Select(id =>
        {
            var span = ultimate.SelectMany(c => forces.Stations(id, c)).Select(s => s.X).DefaultIfEmpty(0).Max();
            // A faixa já leva a flexão da laje mista inteira (a capa em casca fica só com a membrana, ADR 00199).
            return (Result: Nbr8800CompositeSlabStrip.Check(id, sys, data, span, forces, variableCases: variable, concentrated: concentrated), Span: span);
        }).ToList();
        // Faixa sem verificação (sem esforços) vem antes das que passam: a laje não sai "atende" com parte dela sem conta.
        if (checkedStrips.FirstOrDefault(x => x.Result.Checks.Count == 0) is { Result: not null } unread)
            worst = unread;
        else foreach (var (r, span) in checkedStrips)
        {
            if (worst is null || r.Utilization > worst.Value.Result.Utilization)
                worst = (r, span);
        }

        return new DeckSlabRow(plate.Id, name, product, strips.Count, worst!.Value.Span, data, worst.Value.Result,
            worst.Value.Result.Checks.Count == 0 ? worst.Value.Result.Notes.FirstOrDefault()?.Message ?? "Faixa não verificada." : null);
    }
}
