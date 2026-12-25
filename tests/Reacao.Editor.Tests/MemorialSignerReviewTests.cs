using Reacao.Codes;
using Reacao.Codes.Design;
using Reacao.Codes.Memorial;
using Reacao.Codes.Trail;
using Reacao.Core.Model;
using Reacao.Editor.Reports;
using Xunit;

namespace Reacao.Editor.Tests;

// Leitura dos memoriais dos modelos de teste como quem assina (25/12): a conclusão dizia "todos atendem" com laje em vermelho
// no capítulo de lajes, e a mesma nota se repetia em centenas de barras.
public sealed class MemorialSignerReviewTests
{
    private static ApostilaElement Element(int member, params CriteriaIssue[] notes) =>
        new($"Barra {member}", "ABNT NBR 8800", [new MemberCheck("t", "Compressão", new NormReference("ABNT NBR 8800", "2024", "5.3"), "ELU 1", 0, 0.5, new CalcStep { Id = "t", Title = "t" })], notes)
        { Group = ProjectMemorial.SteelGroup, Member = member };

    [Fact]
    public void Red_row_in_a_chapter_table_keeps_the_conclusion_from_saying_everything_passes()
    {
        var slabs = new MemorialChapter("Lajes e punção", [], [new MemorialTable("Punção", ["Pilar", "Situação"], [["P1", "não atende"]]) { Failing = new HashSet<int> { 0 } }]);

        var chapter = ProjectMemorial.Summary(new StructuralModel(), [Element(1)], new HashSet<string> { "ELU 1" }, [], 0, chapters: [slabs]);

        Assert.Contains("Lajes e punção: 1 linha(s) em vermelho (Punção).", chapter.Paragraphs);
        Assert.StartsWith("Conclusão: há itens que não atendem", chapter.Paragraphs[^1], StringComparison.Ordinal);
    }

    [Fact]
    public void Note_shared_by_three_elements_is_printed_once_with_the_count()
    {
        var note = new CriteriaIssue(CriteriaIssueKind.Note, "TORCAO", "Torção uniforme desprezada.");
        var doc = new ApostilaDocument(ApostilaLevel.Technical, MemorialBuilder.Build(new StructuralModel()), [Element(1, note), Element(2, note), Element(3, note)]);

        var html = doc.ToHtml();

        Assert.Equal(1, html.Split("Torção uniforme desprezada.").Length - 1);
        Assert.Contains("Torção uniforme desprezada. — 3 elementos.", html, StringComparison.Ordinal);
    }
}
