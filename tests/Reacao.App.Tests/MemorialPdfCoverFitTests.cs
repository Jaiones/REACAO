using UglyToad.PdfPig;
using Xunit;

namespace Reacao.App.Tests;

// Memorial do galpão IBLab (01/01/2027): premissas longas na capa jogavam as duas últimas linhas numa página 2 quase vazia.
public sealed class MemorialPdfCoverFitTests
{
    [Fact]
    public void Long_cover_stays_on_the_first_page()
    {
        var premises = string.Join(" ", Enumerable.Range(1, 270).Select(i => $"premissa{i}"));
        var html = "<!DOCTYPE html><html><body><section class=\"capa\"><h1>Memorial resumido</h1><p>Obra: galpão</p>" +
            $"<p>{premises} FIMDACAPA</p><p>Calculado com o Reação.</p></section><h2>1. Resumo</h2><p>Texto</p></body></html>";
        using var stream = new MemoryStream();

        Reacao.App.Services.MemorialPdf.Write(html, stream);

        using var pdf = PdfDocument.Open(stream.ToArray());
        var first = string.Join(" ", pdf.GetPage(1).GetWords().Select(w => w.Text));
        Assert.Contains("FIMDACAPA", first, StringComparison.Ordinal);
        Assert.Contains("Calculado", first, StringComparison.Ordinal);
    }
}
