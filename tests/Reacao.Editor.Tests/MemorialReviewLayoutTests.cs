using System.Text.RegularExpressions;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes;
using Reacao.Codes.Design;
using Reacao.Codes.Memorial;
using Reacao.Codes.Trail;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Reports;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

// Achados da leitura dos memoriais em PDF como um revisor (26/12): textos um sobre o outro na prancha do vento e a mesma
// nota repetida uma vez por laje.
public sealed class MemorialReviewLayoutTests
{
    private static Section S(string d) => (ProfileCatalogs.FindAll(d).FirstOrDefault(p => p.Designation == d) ?? ProfileCatalogs.FindAll(d).First()).ToCoreSection();

    [Fact]
    public void Wind_plan_of_a_building_has_no_label_on_top_of_another()
    {
        // Prédio de 3 pavimentos: as paredes dos três caem no mesmo traço da planta e os rótulos saíam no mesmo ponto.
        var d = GeneratorEdits.SteelBuilding(new Vec3(0, 0, 0), [6], [8], [3, 3, 3], S("HP 310 x 110,0"), S("W 460 x 60,0"), S("W 360 x 51,0"),
            S("W 200 x 26,6"), SteelGrades.A572Grade50.ToCoreMaterial(), SupportType.Pinned).Apply(ModelDocument.Empty());
        var model = ModelBridge.ToModel(d with { Wind = new WindSettings { V0 = 30, Cpi = [0.2, -0.3] } });

        var plans = ProjectMemorial.WindFigures(model).Where(f => !f.Contains("corte no plano", StringComparison.Ordinal)).ToList();

        Assert.NotEmpty(plans);
        foreach (var svg in plans)
        {
            var spots = Regex.Matches(svg, "<text x=\"([^\"]*)\" y=\"([^\"]*)\"[^>]*>([^<]*)<").Select(m => (At: m.Groups[1].Value + " " + m.Groups[2].Value, Text: m.Groups[3].Value)).ToList();
            Assert.Empty(spots.GroupBy(x => x.At).Where(g => g.Count() > 1).Select(g => string.Join(" | ", g.Select(x => x.Text))));
        }
    }

    private static ApostilaElement Element(int id, string slab) =>
        new($"Barra {id}", "ABNT NBR 8800",
            [new MemberCheck("FLEXAO", "Flexão", new NormReference("ABNT NBR 8800", "2024", "5.4.2"), "ELU", 0, 0.5, new CalcStep { Id = "FLEXAO", Title = "Flexão" })],
            [new CriteriaIssue(CriteriaIssueKind.Note, "LAJE_SEM_TRAVAMENTO", $"A laje \"{slab}\" se apoia nesta barra.")]) { Member = id };

    [Fact]
    public void Same_note_for_each_slab_becomes_one_item_with_the_names()
    {
        var m = SampleModels.Frame();
        var doc = new ApostilaDocument(ApostilaLevel.Technical, MemorialBuilder.Build(m),
            [Element(1, "placa 1"), Element(2, "placa 1"), Element(3, "placa 1"), Element(4, "placa 7"), Element(5, "placa 7"), Element(6, "placa 7")]);

        var html = doc.ToHtml();

        Assert.Contains("A laje \"…\" se apoia nesta barra. — 6 elementos; \"…\" = \"placa 1\", \"placa 7\".", System.Net.WebUtility.HtmlDecode(html), StringComparison.Ordinal);
        Assert.DoesNotContain("A laje \"placa 1\" se apoia", System.Net.WebUtility.HtmlDecode(html), StringComparison.Ordinal);
    }
}
