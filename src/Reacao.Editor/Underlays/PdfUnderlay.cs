using Reacao.Editor.Scene;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Graphics;

namespace Reacao.Editor.Underlays;

/// <summary>
/// Leitura de PDF vetorial como máscara (ADR 0095, revisão de 08/12/2026), com a PdfPig (Apache-2.0). Devolve a mesma
/// estrutura do DWG: os traços das páginas viram linhas (curvas em pedaços), as palavras viram textos, e cada página é
/// uma camada ("Página 1", "Página 2"...), para esconder as que não interessam. A unidade é o ponto do papel (1/72 pol);
/// a escala da planta vem da calibração da máscara (medir uma cota conhecida).
/// </summary>
public static class PdfDrawing
{
    /// <summary>Metros por ponto do papel (1/72 de polegada).</summary>
    public const double MetersPerPoint = 0.0254 / 72;

    /// <summary>Pedaços por curva de Bézier: deixa o arco com erro bem abaixo da espessura da linha impressa.</summary>
    private const int CurveSteps = 8;

    private const uint Black = 0x000000;

    public static DwgDrawing Read(string path)
    {
        var lines = new List<DwgLine>();
        var texts = new List<DwgText>();
        using (var pdf = PdfDocument.Open(path))
        {
            foreach (var page in pdf.GetPages())
            {
                var pageLayer = $"Página {page.Number}";
                var (pathLayer, letterLayer) = CadLayers(page);
                // Só traços: preenchimento puro é hachura ou texto convertido em curva, que só faria ruído no encaixe.
                foreach (var p in page.Paths.Where(p => p.IsStroked))
                {
                    var color = Rgb(p.StrokeColor);
                    var layer = pathLayer.GetValueOrDefault(p, pageLayer);
                    foreach (var sub in p)
                        Add(sub, layer, color, lines);
                }

                foreach (var w in page.GetWords().Where(w => !string.IsNullOrWhiteSpace(w.Text)))
                    texts.Add(new DwgText(new Vec2(w.BoundingBox.BottomLeft.X, w.BoundingBox.BottomLeft.Y), w.BoundingBox.Height, 0, w.Text,
                        w.Letters.Count > 0 ? letterLayer.GetValueOrDefault(w.Letters[0], pageLayer) : pageLayer, Black));
            }
        }

        if (lines.Count == 0)
            throw new InvalidDataException("O PDF não tem linhas vetoriais (pode ser uma imagem digitalizada). Use um PDF exportado do CAD ou converta para DWG.");
        return new DwgDrawing(Path.GetFileNameWithoutExtension(path), lines, MetersPerPoint) { Texts = texts };
    }

    /// <summary>
    /// Camadas do CAD gravadas no PDF (conteúdo opcional): qual traço e qual letra estão em cada uma. O que não está em
    /// camada nenhuma fica na camada da página. Conteúdo opcional dentro de XObject ainda não é lido pela PdfPig.
    /// </summary>
    private static (Dictionary<PdfPath, string> Paths, Dictionary<UglyToad.PdfPig.Content.Letter, string> Letters) CadLayers(UglyToad.PdfPig.Content.Page page)
    {
        var paths = new Dictionary<PdfPath, string>(ReferenceEqualityComparer.Instance);
        var letters = new Dictionary<UglyToad.PdfPig.Content.Letter, string>(ReferenceEqualityComparer.Instance);
        void Collect(UglyToad.PdfPig.Content.MarkedContentElement e, string layer)
        {
            foreach (var p in e.Paths)
                paths.TryAdd(p, layer);
            foreach (var l in e.Letters)
                letters.TryAdd(l, layer);
            foreach (var child in e.Children)
                Collect(child, layer);
        }

        foreach (var (name, groups) in page.GetOptionalContents())
            foreach (var g in groups)
                if (g.MarkedContent is { } mc)
                    Collect(mc, string.IsNullOrWhiteSpace(g.Name) ? name : g.Name);
        return (paths, letters);
    }

    private static void Add(PdfSubpath sub, string layer, uint color, List<DwgLine> lines)
    {
        PdfPoint? start = null, at = null;
        void To(PdfPoint p)
        {
            if (at is { } a && (a.X != p.X || a.Y != p.Y))
                lines.Add(new DwgLine(new Vec2(a.X, a.Y), new Vec2(p.X, p.Y), layer, color));
            at = p;
        }

        foreach (var c in sub.Commands)
        {
            switch (c)
            {
                case PdfSubpath.Move m:
                    at = start = m.Location;
                    break;
                case PdfSubpath.Line l:
                    if (at is null)
                        at = start = l.From;
                    To(l.To);
                    break;
                case PdfSubpath.CubicBezierCurve b:
                    at ??= start = b.StartPoint;
                    for (var i = 1; i <= CurveSteps; i++)
                        To(Bezier(b, (double)i / CurveSteps));
                    break;
                case PdfSubpath.Close when start is { } s:
                    To(s);
                    break;
            }
        }
    }

    private static PdfPoint Bezier(PdfSubpath.CubicBezierCurve b, double t)
    {
        double u = 1 - t, a = u * u * u, c1 = 3 * u * u * t, c2 = 3 * u * t * t, d = t * t * t;
        return new PdfPoint(
            a * b.StartPoint.X + c1 * b.FirstControlPoint.X + c2 * b.SecondControlPoint.X + d * b.EndPoint.X,
            a * b.StartPoint.Y + c1 * b.FirstControlPoint.Y + c2 * b.SecondControlPoint.Y + d * b.EndPoint.Y);
    }

    private static uint Rgb(UglyToad.PdfPig.Graphics.Colors.IColor? c)
    {
        if (c is null)
            return Black;
        var (r, g, b) = c.ToRGBValues();
        return ((uint)Math.Round(r * 255) << 16) | ((uint)Math.Round(g * 255) << 8) | (uint)Math.Round(b * 255);
    }
}
