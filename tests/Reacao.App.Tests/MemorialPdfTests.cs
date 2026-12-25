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
        Assert.Contains("(continuação)", last, StringComparison.Ordinal); // título da tabela repetido
        Assert.Contains($"de {pdf.NumberOfPages}", last, StringComparison.Ordinal);
    }

    [Fact]
    public void Delivered_pdf_has_cover_contents_with_page_numbers_header_and_uncut_figure()
    {
        var rows = string.Concat(Enumerable.Range(1, 80).Select(i => $"<tr><td>Barra {i}</td><td>0,50</td></tr>"));
        var svg = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 400 300\" width=\"400\" height=\"300\"><rect x=\"10\" y=\"10\" width=\"380\" height=\"280\" fill=\"none\" stroke=\"#000\"/>" +
                  "<circle cx=\"200\" cy=\"150\" r=\"40\" fill=\"none\" stroke=\"#000\"/><text x=\"200\" y=\"290\" text-anchor=\"middle\">Planta: a = 2,00 m²</text></svg>";
        var html = "<html><body><h1>Memorial técnico</h1><section class=\"capa\"><p><b>Obra:</b> Galpão Teste</p><p><b>Revisão:</b> R01</p></section>" +
                   $"<h2>1. Resumo</h2><table><caption>Quadro</caption><thead><tr><th>Elemento</th><th>η</th></tr></thead><tbody>{rows}</tbody></table>" +
                   $"<h2>2. Fundações</h2><figure class=\"fig\">{svg}</figure><h2>3. Responsável técnico</h2><section class=\"assinatura\"><p>Fulano</p></section></body></html>";
        using var stream = new MemoryStream();

        Reacao.App.Services.MemorialPdf.Write(html, stream);

        using var pdf = PdfDocument.Open(stream.ToArray());
        string Page(int n) => string.Join(" ", pdf.GetPage(n).GetWords().Select(w => w.Text));
        Assert.Contains("Galpão Teste", Page(1), StringComparison.Ordinal);
        Assert.DoesNotContain("Resumo", Page(1), StringComparison.Ordinal); // capa sozinha
        var contents = Page(2);
        Assert.Contains("Sumário", contents, StringComparison.Ordinal);
        // O número no sumário é a página onde o capítulo de fato está.
        var fundacoes = Enumerable.Range(1, pdf.NumberOfPages).First(n => n > 2 && Page(n).Contains("2. Fundações", StringComparison.Ordinal));
        Assert.Matches($@"Fundações[ .]*{fundacoes}\b", contents);
        Assert.Contains("Galpão Teste — Memorial técnico", Page(3), StringComparison.Ordinal); // cabeçalho
        Assert.Contains("Rev. R01", Page(3), StringComparison.Ordinal);
        Assert.Contains("Planta: a = 2,00 m²", Page(fundacoes) + Page(Math.Min(fundacoes + 1, pdf.NumberOfPages)), StringComparison.Ordinal);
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
            var cover = string.Join(" ", pdf.GetPage(1).GetWords().Select(w => w.Text));
            Assert.Contains("Obra:", cover, StringComparison.Ordinal);
            var contents = string.Join(" ", pdf.GetPage(2).GetWords().Select(w => w.Text));
            Assert.Contains("Sumário", contents, StringComparison.Ordinal);
            Assert.Contains("Resumo", contents, StringComparison.Ordinal);
            Assert.StartsWith("Memorial gravado em", screen.Message, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
