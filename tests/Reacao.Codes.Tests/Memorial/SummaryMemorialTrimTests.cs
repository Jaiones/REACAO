using Reacao.Codes.Design;
using Reacao.Codes.Memorial;
using Reacao.Codes.Trail;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Memorial;

/// <summary>
/// Memorial resumido em poucas páginas (pedido do coordenador, 26/12): no quadro só os que não atendem, os com pendência e
/// os cinco mais solicitados de cada grupo; tabela longa de capítulo fica no técnico; o técnico vai como anexo, se pedido.
/// </summary>
public class SummaryMemorialTrimTests
{
    private static ApostilaElement Element(int id, double u) =>
        new($"Barra {id}", "ABNT NBR 8800",
            [new MemberCheck("FLEXAO", "Flexão", new NormReference("ABNT NBR 8800", "2024", "5.4.2"), "ELU", 0, u, new CalcStep { Id = "FLEXAO", Title = "Flexão" })], []);

    private static ApostilaDocument Doc(ApostilaLevel level)
    {
        // 30 barras de 0,30 a 0,88 e uma que não atende (1,10).
        var elements = Enumerable.Range(1, 30).Select(i => Element(i, 0.28 + 0.02 * i)).Append(Element(31, 1.10)).ToList();
        var longTable = new MemorialTable("Coeficientes por pano", ["Pano", "Ce"], Enumerable.Range(1, 25).Select(i => (IReadOnlyList<string>)[$"P{i}", "0,7"]).ToList());
        return new ApostilaDocument(level, MemorialBuilder.Build(new StructuralModel()), elements)
        {
            Chapters = [new MemorialChapter("Vento", ["Vento pela NBR 6123."], [longTable])],
        };
    }

    [Fact]
    public void Cover_shows_each_line_of_the_description_as_its_own_paragraph()
    {
        // Lista de premissas a confirmar na capa (pedido do coordenador, 26/12): uma linha da descrição, um parágrafo.
        var html = (Doc(ApostilaLevel.Summary) with { Project = ProjectInfo.Empty with { Description = "Escolhas a confirmar:\n- vigas 24 × 60\n\n- solo 300 kPa" } }).ToHtml();
        Assert.Contains("<p>Escolhas a confirmar:</p><p>- vigas 24 × 60</p><p>- solo 300 kPa</p>", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Summary_keeps_the_failing_and_the_five_most_stressed_and_points_to_the_technical()
    {
        var html = Doc(ApostilaLevel.Summary).ToHtml();

        Assert.Contains("<td>Barra 31</td>", html, StringComparison.Ordinal);
        Assert.Contains("<td>Barra 30</td>", html, StringComparison.Ordinal);
        Assert.Contains("<td>Barra 26</td>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<td>Barra 25</td>", html, StringComparison.Ordinal);
        Assert.Contains("25 de 31 elementos ficam só no quadro do memorial técnico; todos atendem, com aproveitamento até 0,78.", html, StringComparison.Ordinal);
        Assert.Contains("Coeficientes por pano: 25 linhas, no memorial técnico.", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<td>P25</td>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Anexo A", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Technical_report_goes_as_annex_after_the_signature_when_asked()
    {
        var html = (Doc(ApostilaLevel.Summary) with { Annex = true }).ToHtml();

        var signature = html.IndexOf("class=\"assinatura\"", StringComparison.Ordinal);
        var annex = html.IndexOf("Anexo A — Memorial técnico completo", StringComparison.Ordinal);
        Assert.True(annex > signature);
        Assert.Contains("<h2>A.1. ", html[annex..], StringComparison.Ordinal);
        Assert.Contains("<td>P25</td>", html[annex..], StringComparison.Ordinal); // a tabela inteira, no anexo
        Assert.Contains("<details", html[annex..], StringComparison.Ordinal); // verificações por extenso
        Assert.Equal(1, html.Split("class=\"assinatura\"").Length - 1); // uma assinatura só
    }
}
