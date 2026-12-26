using UglyToad.PdfPig;
using UglyToad.PdfPig.Annotations;
using Xunit;

namespace Reacao.App.Tests;

// Memorial em PDF: a linha do quadro leva à verificação do elemento, e a verificação volta ao sumário (coordenador, 26/12).
public sealed class MemorialPdfLinkTests
{
    [Fact]
    public void Table_row_links_to_the_element_and_element_links_back_to_contents()
    {
        var rows = string.Concat(Enumerable.Range(1, 3).Select(i => $"<tr><td>Barra {i}</td><td>0,50</td></tr>"));
        var filler = string.Concat(Enumerable.Range(1, 90).Select(i => $"<p>Linha {i} do texto.</p>"));
        var html = "<html><body><h1>Memorial técnico</h1><section class=\"capa\"><p><b>Obra:</b> Galpão</p></section>" +
                   $"<h2>1. Quadro de aproveitamentos</h2><table><thead><tr><th>Elemento</th><th>η</th></tr></thead><tbody>{rows}</tbody></table>" +
                   $"<h2>2. Verificações</h2>{filler}<h3>Barra 2</h3><p>Compressão.</p></body></html>";
        using var stream = new MemoryStream();

        Reacao.App.Services.MemorialPdf.Write(html, stream);

        using var pdf = PdfDocument.Open(stream.ToArray());
        int PageOf(string word) => Enumerable.Range(1, pdf.NumberOfPages).First(n => pdf.GetPage(n).GetWords().Any(w => w.Text == word));
        int Links(int page) => pdf.GetPage(page).GetAnnotations().Count(a => a.Type == AnnotationType.Link);
        var contents = PageOf("Sumário");
        var quadro = PageOf("η");
        var element = PageOf("Compressão.");
        Assert.True(element > quadro);
        Assert.Equal(2, Links(contents)); // um por capítulo
        Assert.Equal(1, Links(quadro)); // só a Barra 2 tem verificação por extenso
        Assert.Equal(1, Links(element)); // "↑ Sumário"
    }
}
