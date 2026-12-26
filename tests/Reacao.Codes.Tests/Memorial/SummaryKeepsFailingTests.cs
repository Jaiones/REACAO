using Reacao.Codes.Design;
using Reacao.Codes.Memorial;
using Reacao.Codes.Trail;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Memorial;

/// <summary>
/// Memorial de entrega (resumido, coordenador 26/12): o que não atende ou não foi verificado aparece sempre, item por item,
/// mesmo em tabela longa; por extenso, só a conta do elemento que governa cada grupo.
/// </summary>
public class SummaryKeepsFailingTests
{
    private static ApostilaElement Element(int id, double u) =>
        new($"Barra {id}", "ABNT NBR 8800",
            [new MemberCheck("FLEXAO", "Flexão", new NormReference("ABNT NBR 8800", "2024", "5.4.2"), "ELU", 0, u, new CalcStep { Id = "FLEXAO", Title = "Flexão" })], []);

    private static ApostilaDocument Doc(IReadOnlyList<ApostilaElement> elements) =>
        new(ApostilaLevel.Summary, MemorialBuilder.Build(new StructuralModel()), elements);

    [Fact]
    public void Every_failing_and_unchecked_element_stays_in_the_table()
    {
        var elements = Enumerable.Range(1, 30).Select(i => Element(i, 1.0 + 0.01 * i))
            .Append(new ApostilaElement("Barra 99", null, [], [new CriteriaIssue(CriteriaIssueKind.Error, "X", "Sem norma.")]))
            .Concat(Enumerable.Range(100, 10).Select(i => Element(i, 0.5))).ToList();

        var html = Doc(elements).ToHtml();

        Assert.All(Enumerable.Range(1, 30), i => Assert.Contains($"<td>Barra {i}</td>", html, StringComparison.Ordinal));
        Assert.Contains("<td>Barra 99</td>", html, StringComparison.Ordinal);
        Assert.Contains("5 de 41 elementos ficam só no quadro do memorial técnico; todos atendem", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Long_opening_table_keeps_every_failing_row()
    {
        var rows = Enumerable.Range(0, 40).Select(i => (IReadOnlyList<string>)[$"E{i}"]).ToList();
        var table = new MemorialTable("Quadro", ["Elemento"], rows) { Failing = new HashSet<int> { 3, 25, 39 } };

        var html = (Doc([Element(1, 0.5)]) with { Opening = [new MemorialChapter("Resumo", [], [table])] }).ToHtml();

        Assert.Contains("22 de 40, todas as que não atendem", html, StringComparison.Ordinal);
        Assert.Contains("<td>E25</td>", html, StringComparison.Ordinal);
        Assert.Contains("<td>E39</td>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<td>E30</td>", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Only_the_governing_element_is_written_out()
    {
        var html = Doc([Element(1, 0.3), Element(2, 0.9), Element(3, 0.6)]).ToHtml();

        Assert.Contains("Verificação do elemento que governa cada grupo", html, StringComparison.Ordinal);
        Assert.Contains("<h3>Barra 2</h3>", html, StringComparison.Ordinal);
        Assert.Equal(1, html.Split("<h3>").Length - 1);
    }
}
