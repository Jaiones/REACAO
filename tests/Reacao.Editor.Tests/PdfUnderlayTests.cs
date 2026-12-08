using Reacao.Editor.Underlays;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// PDF vetorial como máscara (ADR 0095, revisão de 08/12/2026). Os PDFs são gerados na hora pela própria PdfPig, com
/// cotas em pontos do papel; nada de planta no repositório.
/// </summary>
public sealed class PdfUnderlayTests
{
    private static string Pdf(Action<PdfDocumentBuilder> draw)
    {
        var builder = new PdfDocumentBuilder();
        draw(builder);
        var path = Path.Combine(Path.GetTempPath(), "reacao-pdf-" + Guid.NewGuid().ToString("N") + ".pdf");
        File.WriteAllBytes(path, builder.Build());
        return path;
    }

    [Fact]
    public void Linha_retangulo_e_texto_viram_linhas_e_textos_na_camada_da_pagina()
    {
        var path = Pdf(b =>
        {
            var page = b.AddPage(PageSize.A4);
            page.DrawLine(new PdfPoint(100, 100), new PdfPoint(400, 100));
            page.DrawRectangle(new PdfPoint(500, 500), 20, 20);
            page.AddText("P1", 12, new PdfPoint(505, 530), b.AddStandard14Font(Standard14Font.Helvetica));
        });

        var d = DwgDrawing.Read(path);

        Assert.Equal(0.0254 / 72, d.MetersPerUnit);
        Assert.Equal(["Página 1"], d.Layers);
        Assert.Contains(d.Segments, s => (s.A.X, s.A.Y, s.B.X, s.B.Y) == (100.0, 100.0, 400.0, 100.0));
        Assert.Equal(1 + 4, d.Segments.Count);
        var text = Assert.Single(d.Texts);
        Assert.Equal("P1", text.Value);
        Assert.Equal(505, text.At.X, 6);
    }

    [Fact]
    public void Circulo_em_curvas_cai_todo_a_um_raio_do_centro()
    {
        const double cx = 300, cy = 300, r = 50;
        var path = Pdf(b => b.AddPage(PageSize.A4).DrawCircle(new PdfPoint(cx, cy), 2 * r));

        var d = DwgDrawing.Read(path);

        Assert.True(d.Segments.Count >= 16); // 4 curvas de Bézier em 8 pedaços cada
        // A Bézier cúbica de um quarto de círculo erra no máximo ~0,03 % do raio.
        Assert.All(d.Segments, s => Assert.InRange(Math.Sqrt(Math.Pow(s.A.X - cx, 2) + Math.Pow(s.A.Y - cy, 2)), r * 0.999, r * 1.001));
    }

    [Fact]
    public void Cada_pagina_e_uma_camada()
    {
        var path = Pdf(b =>
        {
            b.AddPage(PageSize.A4).DrawLine(new PdfPoint(0, 0), new PdfPoint(10, 0));
            b.AddPage(PageSize.A4).DrawLine(new PdfPoint(0, 0), new PdfPoint(0, 10));
        });

        Assert.Equal(["Página 1", "Página 2"], DwgDrawing.Read(path).Layers);
    }

    [Fact]
    public void Pdf_sem_linhas_vetoriais_e_explicado()
    {
        var path = Pdf(b => b.AddPage(PageSize.A4).AddText("so texto", 12, new PdfPoint(100, 100), b.AddStandard14Font(Standard14Font.Helvetica)));

        Assert.Contains("não tem linhas vetoriais", Assert.Throws<InvalidDataException>(() => DwgDrawing.Read(path)).Message);
    }
}
