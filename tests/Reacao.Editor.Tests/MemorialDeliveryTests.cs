using Reacao.Codes;
using Reacao.Codes.Design;
using Reacao.Codes.Memorial;
using Reacao.Codes.Trail;
using Reacao.Core.Model;
using Reacao.Editor.Reports;
using Xunit;

namespace Reacao.Editor.Tests;

// Memorial de entrega (coordenador, 25/12 23h): quem não atende aparece logo na abertura, no completo e no resumido; o
// resumido mostra as combinações que governam e todas as ressalvas que o técnico traria.
public sealed class MemorialDeliveryTests
{
    private static ApostilaElement Element(int member, double u, string combination, params CriteriaIssue[] notes) =>
        new($"Barra {member}", "ABNT NBR 8800", [new MemberCheck("t", "Compressão", new NormReference("ABNT NBR 8800", "2024", "5.3"), combination, 0, u, new CalcStep { Id = "t", Title = "t" })], notes)
        { Group = ProjectMemorial.SteelGroup, Member = member };

    [Fact]
    public void Failing_elements_open_the_summary_worst_first()
    {
        var elements = new[] { Element(1, 0.5, "ELU 1"), Element(2, 1.10, "ELU 1"), Element(3, 1.45, "ELU 2") };

        var chapter = ProjectMemorial.Summary(new StructuralModel(), elements, new HashSet<string> { "ELU 1", "ELU 2" }, [], 0);

        var table = chapter.Tables[1]; // depois do quadro "Situação dos elementos"
        Assert.Equal("Situação dos elementos", chapter.Tables[0].Title);
        Assert.Equal("Elementos que não atendem (2)", table.Title);
        Assert.Equal(["Barra 3", "Barra 2"], table.Rows.Select(r => r[0]));
        Assert.Equal("1,45", table.Rows[0][4]);
        Assert.Equal(2, table.Failing.Count);
    }

    [Fact]
    public void Summary_level_keeps_every_remark_and_only_the_governing_combinations()
    {
        var torsion = new CriteriaIssue(CriteriaIssueKind.Note, "TORCAO", "Torção uniforme desprezada.");
        var error = new CriteriaIssue(CriteriaIssueKind.Error, "PERFIL", "Perfil fora do catálogo.");
        var m = new StructuralModel();
        var g = new LoadCase("G") { Nature = LoadNature.Permanent };
        m.AddLoadCase(g);
        m.AddCombination(new LoadCombination("ELU 1", [(g, 1.4)]) { Kind = CombinationKind.UltimateNormal });
        m.AddCombination(new LoadCombination("ELU 2", [(g, 1.0)]) { Kind = CombinationKind.UltimateNormal });
        var elements = new[] { Element(1, 0.5, "ELU 1", torsion), Element(2, 0.4, "ELU 1", torsion, error) };

        var summary = new ApostilaDocument(ApostilaLevel.Summary, MemorialBuilder.Build(m), elements).ToHtml();
        var technical = new ApostilaDocument(ApostilaLevel.Technical, MemorialBuilder.Build(m), elements).ToHtml();

        Assert.Contains("Ressalvas das verificações", summary, StringComparison.Ordinal);
        Assert.Contains("Perfil fora do catálogo. — 1 elemento: Barra 2.", summary, StringComparison.Ordinal);
        Assert.Contains("Torção uniforme desprezada. — 2 elementos: Barra 1, Barra 2.", summary, StringComparison.Ordinal);
        Assert.Contains("2 combinações no cálculo; abaixo só as 1 que governam", summary, StringComparison.Ordinal);
        Assert.DoesNotContain("<td>ELU 2</td>", summary, StringComparison.Ordinal);
        Assert.Contains("<td>ELU 2</td>", technical, StringComparison.Ordinal); // o técnico segue com todas
    }
}

public sealed class WindFigureNumberTests
{
    // Galpão 20 × 18 m de WindMemorialTraceTests: as coordenadas da prancha saíam "372,5" (vírgula) e o polígono virava outro.
    [Fact]
    public void Wind_board_coordinates_use_a_decimal_point()
    {
        var w = SampleModels.Frame().Members.First();
        var d = Reacao.Editor.Editing.GeneratorEdits.Shed(new Reacao.Editor.Scene.Vec3(0, 0, 0), 20, [6, 6, 6], 6, 8, 2, w.Section, w.Section, w.Section, w.Section, w.Material,
            Reacao.Editor.Editing.SupportType.Fixed, loadPanels: true).Apply(Reacao.Editor.Document.ModelDocument.Empty());
        var model = Reacao.Editor.Document.ModelBridge.ToModel(d with { Wind = new WindSettings { V0 = 30, Cpi = [0.2, -0.3] } });

        var figures = ProjectMemorial.WindFigures(model);

        Assert.NotEmpty(figures);
        foreach (var svg in figures)
        {
            foreach (System.Text.RegularExpressions.Match a in System.Text.RegularExpressions.Regex.Matches(svg, "\\b(x|y|x1|y1|x2|y2)=\"([^\"]*)\""))
                Assert.Matches(@"^-?\d+(\.\d+)?$", a.Groups[2].Value);
            foreach (System.Text.RegularExpressions.Match p in System.Text.RegularExpressions.Regex.Matches(svg, "points=\"([^\"]*)\""))
                Assert.All(p.Groups[1].Value.Split(' '), pair => Assert.Matches(@"^-?\d+(\.\d+)?,-?\d+(\.\d+)?$", pair));
        }
    }
}
