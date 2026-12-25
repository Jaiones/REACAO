using Reacao.App.ViewModels.Panes;
using UglyToad.PdfPig;
using Xunit;

namespace Reacao.App.Tests;

// Destaque "memorial rastreável" (25/12): PDF direto do memorial, com o mesmo conteúdo do HTML, sem passar pela impressão
// do navegador.
public sealed class MemorialPdfTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public void Tables_repeat_their_header_on_each_page_and_text_keeps_accents()
    {
        var rows = string.Concat(Enumerable.Range(1, 120).Select(i => $"<tr{(i == 7 ? " class=\"falha\"" : "")}><td>Barra {i}</td><td>{i / 100.0:0.00}</td></tr>"));
        var html = $"<!DOCTYPE html><html><head><title>x</title><style>td{{}}</style></head><body><h1>Memorial técnico</h1>" +
            $"<h2>1. Resumo dos resultados</h2><p>Conclusão: γz ≤ 1,1 &amp; ação.</p><ul><li>Pendência um</li></ul>" +
            $"<table><caption>Quadro de aproveitamentos</caption><thead><tr><th>Elemento</th><th>Aproveitamento</th></tr></thead><tbody>{rows}</tbody></table></body></html>";
        using var stream = new MemoryStream();

        Reacao.App.Services.MemorialPdf.Write(html, stream);

        using var pdf = PdfDocument.Open(stream.ToArray());
        Assert.True(pdf.NumberOfPages >= 2);
        var first = string.Join(" ", pdf.GetPage(1).GetWords().Select(w => w.Text));
        Assert.Contains("técnico", first, StringComparison.Ordinal);
        Assert.Contains("ação.", first, StringComparison.Ordinal);
        Assert.DoesNotContain("DOCTYPE", first, StringComparison.Ordinal);
        Assert.DoesNotContain("td{", first, StringComparison.Ordinal);
        var last = string.Join(" ", pdf.GetPage(pdf.NumberOfPages).GetWords().Select(w => w.Text));
        Assert.Contains("Aproveitamento", last, StringComparison.Ordinal); // cabeçalho repetido
        Assert.Contains("Barra 120", last, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Screen_saves_the_pdf_of_the_project_memorial()
    {
        _s.Vm.Session.OpenJson(Examples.Read("galpao-20x18.reacao"));
        _s.Vm.RunAnalysisNow();
        var path = Path.Combine(Path.GetTempPath(), $"memorial-{Guid.NewGuid():N}.pdf");
        var model = Reacao.Editor.Document.ModelBridge.ToModel(_s.Vm.Session.Document);
        var screen = new MemorialViewModel(_s.L)
        {
            Source = () => (_s.Vm.LastResults!, model),
            PickPdfPath = _ => Task.FromResult<string?>(path),
        };

        await screen.GeneratePdfCommand.ExecuteAsync(null);

        try
        {
            using var pdf = PdfDocument.Open(path);
            var text = string.Join(" ", pdf.GetPage(1).GetWords().Select(w => w.Text));
            Assert.Contains("Resumo", text, StringComparison.Ordinal);
            Assert.StartsWith("Memorial gravado em", screen.Message, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
