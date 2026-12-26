using Reacao.Codes;
using Reacao.Codes.Design;
using Reacao.Codes.Memorial;
using Reacao.Codes.Trail;
using Reacao.Core.Model;
using Reacao.Editor.Reports;
using Xunit;

namespace Reacao.Editor.Tests;

// Conferência dos PDFs da v1.0 pela frente Testes (26/12): a conclusão dizia só "todos atendem" com pendência escrita em
// capítulo (γz sem P-Delta, espaçamento das barras), e a faixa "acima de 100 %" saía em vermelho com zero peças.
public sealed class MemorialConclusionChapterPendingTests
{
    private static ApostilaElement Element(int member, double u) =>
        new($"Barra {member}", "ABNT NBR 6118", [new MemberCheck("t", "Flexão", new NormReference("ABNT NBR 6118", "2023", "17"), "ELU 1", 0, u, new CalcStep { Id = "t", Title = "t" })], [])
        { Group = ProjectMemorial.ConcreteGroup, Member = member };

    [Fact]
    public void Conclusion_cites_chapter_pending_and_band_is_red_only_with_pieces()
    {
        var stability = new MemorialChapter("Estabilidade global", ["Pendência: análise linear com γz = 1,104: calcule com P-Delta."], []);

        var chapter = ProjectMemorial.Summary(new StructuralModel(), [Element(1, 0.5), Element(2, 0.9)], new HashSet<string> { "ELU 1" }, [], 0, chapters: [stability]);

        var conclusion = Assert.Single(chapter.Paragraphs, p => p.StartsWith("Conclusão:", StringComparison.Ordinal));
        Assert.Contains("todos os elementos verificados atendem", conclusion, StringComparison.Ordinal);
        Assert.Contains("Também há pendência em \"Estabilidade global\"", conclusion, StringComparison.Ordinal);
        Assert.Empty(Assert.Single(chapter.Tables, t => t.Title == "Elementos por faixa de aproveitamento").Failing);
    }

    [Fact]
    public void Band_above_100_is_red_with_a_failing_piece()
    {
        var chapter = ProjectMemorial.Summary(new StructuralModel(), [Element(1, 1.2)], new HashSet<string> { "ELU 1" }, [], 0);

        Assert.Equal([5], Assert.Single(chapter.Tables, t => t.Title == "Elementos por faixa de aproveitamento").Failing);
        Assert.DoesNotContain(chapter.Paragraphs, p => p.Contains("Também há pendência", StringComparison.Ordinal));
    }
}
