using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

public sealed partial class ConcreteMemberDesigner
{
    /// <summary>
    /// Ficha da verificação NBR 6118 no formato do <see cref="CheckSheet"/>: o mesmo da Normas, com o cabeçalho do
    /// concreto (f_ck, aço, classe de agressividade, cobrimento e armadura longitudinal adotada pela
    /// <see cref="BarChoice"/>, a partir da As da trilha).
    /// </summary>
    public static CheckSheet Sheet(StructuralModel model, MemberCheckResult result)
    {
        var sheet = CheckSheet.Build(model, result);
        var m = model.GetMember(result.MemberId);
        var details = new List<SheetDetail>();
        if (Fck(m.Material) is { } fck)
            details.Add(new("f_ck", "resistência característica do concreto", fck, "MPa"));
        details.Add(new("f_yk", "aço CA-50", 500, "MPa"));
        double? cover = null;
        var criteria = ConcreteCriteria.Default;
        try
        {
            criteria = ConcreteCriteria.For(model, m);
            cover = criteria.NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn);
            details.Add(new("CAA", "classe de agressividade ambiental (Tabela 6.1)", null, "", criteria.Exposure.ToString()));
            details.Add(new("c_nom", "cobrimento nominal (Tabela 7.2)", cover, "m"));
        }
        catch (FormatException)
        {
        }

        if (Adopted(result, cover, criteria) is { } text)
            details.Add(new("A_s,adot", "armadura longitudinal adotada", null, "", text));
        return sheet with { Header = sheet.Header with { Details = details } };
    }

    /// <summary>Barras do detalhamento do pilar, da trilha da flexo-compressão; nulo se a seção não passa nem com 4 % de Ac.</summary>
    public static AdoptedBars? ColumnBars(MemberCheck column)
    {
        double? Value(string name) => column.Trail.Symbols.FirstOrDefault(s => s.Name == name)?.Value;
        return Value("n,adot") is { } n && Value("φ,adot") is { } phi ? new AdoptedBars((int)n, phi / 1000) : null;
    }

    // Viga: As e As' da flexão pela BarChoice na largura da alma; pilar: as barras do detalhamento.
    private static string? Adopted(MemberCheckResult result, double? cover, ConcreteCriteria criteria)
    {
        double? Cm2(MemberCheck c, string name) => c.Trail.Symbols.FirstOrDefault(s => s.Name == name)?.Value is { } v && double.IsFinite(v) ? v / 1e4 : null;
        if (result.Checks.FirstOrDefault(c => c.Id is "FLEXO_COMPRESSAO" or "PILAR_COMPOSTO") is { } column)
            return ColumnBars(column) is { } bars ? new ChosenBars(bars.Count, bars.Diameter, 1).ToString() : null;

        if (result.Checks.FirstOrDefault(c => c.Id == "FLEXAO") is not { } beam || cover is not { } c || Cm2(beam, "As") is not { } tension
            || beam.Trail.Symbols.FirstOrDefault(s => s.Name == "b")?.Value is not { } width)
            return null;
        try
        {
            ChosenBars Bars(double area, bool top) => BarChoice.ForArea(area, width, c, criteria.StirrupDiameter, criteria.Aggregate, criteria.BarDiameters, criteria.MaxLayers, criteria.BeamFewestBars, top ? criteria.VibratorGap : 0);
            var hogging = beam.Forces is { My: < 0 };
            var text = Bars(tension, hogging).ToString();
            if (Cm2(beam, "As'") is { } compression && compression > 0)
                text += $" + {Bars(compression, !hogging)} (compressão)";
            return text;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
