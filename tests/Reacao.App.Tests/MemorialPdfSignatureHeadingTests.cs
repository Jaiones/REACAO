using UglyToad.PdfPig;
using Xunit;

namespace Reacao.App.Tests;

// Conferência da Testes (27/12): o título "Responsável técnico" ficava no pé da página e a assinatura ia sozinha para a seguinte.
public sealed class MemorialPdfSignatureHeadingTests
{
    [Fact]
    public void Signature_heading_stays_on_the_page_of_the_signature()
    {
        // Varre quanto texto vem antes, para o título cair em todas as alturas do pé da página.
        for (var n = 30; n <= 70; n++)
        {
            var filler = string.Concat(Enumerable.Range(1, n).Select(i => $"<p>Linha {i}</p>"));
            var html = $"<!DOCTYPE html><html><body><h1>Memorial</h1><h2>1. Texto</h2>{filler}" +
                "<h2>2. Responsável técnico</h2><section class=\"assinatura\"><p>____ de ____ de ____.</p><p>Assinatura</p></section></body></html>";
            using var stream = new MemoryStream();

            Reacao.App.Services.MemorialPdf.Write(html, stream);

            using var pdf = PdfDocument.Open(stream.ToArray());
            var page = Enumerable.Range(1, pdf.NumberOfPages).Select(p => string.Join(" ", pdf.GetPage(p).GetWords().Select(w => w.Text)))
                .Single(t => t.Contains("Responsável", StringComparison.Ordinal));
            Assert.Contains("Assinatura", page, StringComparison.Ordinal);
        }
    }
}
