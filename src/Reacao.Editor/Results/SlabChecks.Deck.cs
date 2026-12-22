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
        if (plates.Count == 0 || set.Model is null)
            return [];
        var forces = new ResultDesignForces(set);
        var ultimate = forces.Combinations.Where(c => c.Ultimate).Select(c => c.Name).ToList();
        var built = AnalysisModel.Build(document);
        return plates.Select(p => DeckOf(p, built.PlateRibs.GetValueOrDefault(p.Id) ?? [], forces, ultimate, built.Model)).ToList();
    }

    private static DeckSlabRow DeckOf(Plate plate, IReadOnlyList<int> strips, ResultDesignForces forces, IReadOnlyList<string> ultimate, StructuralModel analysis)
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
        foreach (var id in strips)
        {
            var span = ultimate.SelectMany(c => forces.Stations(id, c)).Select(s => s.X).DefaultIfEmpty(0).Max();
            // A faixa leva a parte da capa em casca (WithTopping) para a laje mista inteira.
            var factor = WithTopping(analysis.GetMember(id), sys.StripWidth!.Value, sys.Topping ?? 0);
            var r = Nbr8800CompositeSlabStrip.Check(id, sys, data, span, new Scaled(forces, factor));
            if (worst is null || r.Utilization > worst.Value.Result.Utilization)
                worst = (r, span);
        }

        return new DeckSlabRow(plate.Id, name, product, strips.Count, worst!.Value.Span, data, worst.Value.Result,
            worst.Value.Result.Checks.Count == 0 ? worst.Value.Result.Notes.FirstOrDefault()?.Message ?? "Faixa não verificada." : null);
    }

    /// <summary>Esforços da faixa vezes o fator da capa (momento e cortante).</summary>
    private sealed class Scaled(IDesignForces inner, double factor) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations => inner.Combinations;

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            inner.Stations(memberId, combination).Select(f => f with { My = factor * f.My, Vz = factor * f.Vz }).ToList();
    }
}
