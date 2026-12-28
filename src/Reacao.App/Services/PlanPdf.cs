using Avalonia;
using Avalonia.Skia.Helpers;
using Reacao.App.Localization;
using Reacao.App.ViewModels.Panes;
using Reacao.App.Views.Controls;
using Reacao.Editor.Document;
using Reacao.Editor.Scene;
using SkiaSharp;

namespace Reacao.App.Services;

/// <summary>
/// Plantas do modelo em PDF, uma folha por nível, em escala: o mesmo desenho da vista de planta (nomes, seções, cargas,
/// lajes pelo tipo, eixos e máscara), em vetor e com as cores do tema claro. É a planta do modelo de cálculo, não a de forma.
/// </summary>
public static class PlanPdf
{
    /// <summary>Folha: nome, lados (mm) e a escala 1:<paramref name="Scale"/>.</summary>
    public sealed record Sheet(string Name, double Width, double Height, int Scale);

    // Medidas em mm: margem da folha, faixa do carimbo e folga em volta do modelo (bolinhas dos eixos e nomes).
    private const double Margin = 10, Strip = 16, Room = 14;
    private const double Dip = 96 / 25.4, Point = 72 / 25.4;

    /// <summary>
    /// Menor folha, de A3 a A1, em que o modelo cabe a 1:50; se nem no A1 couber, a primeira escala menor que couber.
    /// Lados do modelo em m.
    /// </summary>
    public static Sheet Fit(double width, double height)
    {
        Sheet? last = null;
        foreach (var scale in new[] { 50, 75, 100, 125, 200, 250, 500, 1000, 2000, 5000 })
            foreach (var (name, w, h) in new[] { ("A3", 420, 297), ("A3", 297, 420), ("A2", 594, 420), ("A2", 420, 594), ("A1", 841, 594), ("A1", 594, 841) })
            {
                last = new Sheet(name, w, h, scale);
                if (width * 1000 / scale <= w - 2 * (Margin + Room) && height * 1000 / scale <= h - 2 * (Margin + Room) - Strip)
                    return last;
            }

        return last!;
    }

    /// <summary>Grava as plantas dos níveis que têm viga, pilar ou laje; devolve as folhas gravadas (vazio: nada a desenhar).</summary>
    public static IReadOnlyList<(string Level, Sheet Sheet)> Write(ModelDocument document, ViewDisplaySettings screen, string project, Stream output, Localizer l)
    {
        var view = new ViewDocumentViewModel(l, ViewKind.Plan, new ViewDisplaySettings
        {
            ShowNodeNumbers = screen.ShowNodeNumbers,
            ShowSupports = screen.ShowSupports,
            ShowLoads = screen.ShowLoads,
            ShowLayerColors = screen.ShowLayerColors,
            ShowUnderlay = screen.ShowUnderlay,
            Underlay = screen.Underlay,
            Units = screen.Units,
            ActiveCaseKey = screen.ActiveCaseKey,
            ActiveCaseColor = screen.ActiveCaseColor,
            // Pano de carga é ferramenta de lançamento, e o nome dele (P1, P2…) se confunde com o do pilar.
            HiddenKinds = new HashSet<string>(screen.HiddenKinds) { "panels" },
        }) { ForPaper = true };
        view.SetDocument(document, refit: false);
        try
        {
            var bounds = document.GridAxes.Aggregate(view.Scene.Bounds, (b, a) =>
                b.Include(new Vec3(a.StartX, a.StartY, b.IsEmpty ? 0 : b.Min.Z)).Include(new Vec3(a.EndX, a.EndY, b.IsEmpty ? 0 : b.Min.Z)));
            bounds = view.Scene.Plates.SelectMany(p => p.Corners).Aggregate(bounds, (b, c) => b.Include(c));
            if (bounds.IsEmpty)
                return [];
            var sheet = Fit(bounds.Size.X, bounds.Size.Y);
            var (w, h) = (sheet.Width * Dip, sheet.Height * Dip);
            view.BuildFrame(w, h); // o primeiro quadro enquadra o modelo; a escala da folha vem depois
            view.Camera.ViewHeight = sheet.Height / 1000 * sheet.Scale;
            // O carimbo ocupa a parte de baixo: o centro do modelo sobe meia faixa.
            view.Camera.Target = bounds.Center - new Vec3(0, Strip / 2 / 1000 * sheet.Scale, 0);
            var viewport = new ModelViewport { DataContext = view, Width = w, Height = h };
            viewport.Measure(new Size(w, h));
            viewport.Arrange(new Rect(0, 0, w, h));

            var levels = new List<PlaneChoice>();
            foreach (var level in view.Planes.Where(p => p.Value is not null).ToList())
            {
                view.SelectedPlane = level;
                var f = view.BuildFrame(w, h);
                if (f.BeamLabels.Count > 0 || f.ColumnLabels.Count > 0 || f.Plates.Count > 0)
                    levels.Add(level);
            }

            if (levels.Count == 0)
                return [];
            using var stream = new SKManagedWStream(output);
            using var pdf = SKDocument.CreatePdf(stream, new SKDocumentPdfMetadata { Title = project, Creator = "Reação", Producer = "Reação" });
            for (var i = 0; i < levels.Count; i++)
            {
                view.SelectedPlane = levels[i];
                var canvas = pdf.BeginPage((float)(sheet.Width * Point), (float)(sheet.Height * Point));
                canvas.Save();
                // A máscara pode ser maior que o modelo: nada passa da moldura.
                canvas.ClipRect(new SKRect((float)(Margin * Point), (float)(Margin * Point), (float)((sheet.Width - Margin) * Point), (float)((sheet.Height - Margin - Strip) * Point)));
                // O Avalonia desenha em 1/96 de polegada e troca a matriz da tela; gravar o desenho e só depois reduzir a pontos.
                using var recorder = new SKPictureRecorder();
                DrawingContextHelper.RenderAsync(recorder.BeginRecording(new SKRect(0, 0, (float)w, (float)h)), viewport, new Rect(0, 0, w, h), new Vector(96, 96)).GetAwaiter().GetResult();
                using var picture = recorder.EndRecording();
                canvas.Scale((float)(Point / Dip));
                canvas.DrawPicture(picture);
                canvas.Restore();
                Stamp(canvas, sheet, document.Project, project, levels[i].Label, i + 1, levels.Count, l);
                pdf.EndPage();
            }

            pdf.Close();
            return [.. levels.Select(x => (x.Label, sheet))];
        }
        finally
        {
            view.Detach();
        }
    }

    /// <summary>Moldura e carimbo: obra, nível, escala e responsável, com o aviso de que não é planta de forma.</summary>
    private static void Stamp(SKCanvas canvas, Sheet s, Reacao.Core.Model.ProjectInfo info, string project, string level, int page, int pages, Localizer l)
    {
        const float mm = (float)Point;
        using var line = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = 0.8f, Color = SKColors.Black, IsAntialias = true };
        using var ink = new SKPaint { Color = SKColors.Black, IsAntialias = true };
        using var bold = new SKFont(SKTypeface.FromFamilyName(null, SKFontStyle.Bold), 11);
        using var small = new SKFont(SKTypeface.Default, 7.5f);
        var (x0, x1) = ((float)Margin * mm, (float)(s.Width - Margin) * mm);
        var y1 = (float)(s.Height - Margin) * mm;
        var y0 = y1 - (float)Strip * mm;
        canvas.DrawRect(x0, (float)Margin * mm, x1 - x0, y1 - (float)Margin * mm, line);
        canvas.DrawLine(x0, y0, x1, y0, line);
        var right = x1 - 62 * mm;
        canvas.DrawLine(right, y0, right, y1, line);

        // Texto maior que a coluna encolhe até caber.
        void Text(string text, float x, float y, SKFont font, float room)
        {
            var size = font.Size;
            font.Size = Math.Min(size, size * room / Math.Max(1, font.MeasureText(text, ink)));
            canvas.DrawText(text, x, y, SKTextAlign.Left, font, ink);
            font.Size = size;
        }

        static string Join(params string[] parts) => string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));
        var (left, room) = (x0 + 3 * mm, right - x0 - 6 * mm);
        Text(l.Format("planPdf.title", level), left, y0 + 5 * mm, bold, room);
        Text(Join(string.IsNullOrWhiteSpace(info.Work) ? project : info.Work, info.Client, info.Location), left, y0 + 9.5f * mm, small, room);
        Text(l["planPdf.note"], left, y0 + 13.5f * mm, small, room);
        (left, room) = (right + 3 * mm, 56 * mm);
        Text(l.Format("planPdf.scale", s.Scale, s.Name), left, y0 + 5 * mm, bold, room);
        Text(Join(info.Engineer, info.Registration), left, y0 + 9.5f * mm, small, room);
        Text(Join(info.Date, info.Revision.Length > 0 ? "Rev. " + info.Revision : "", l.Format("planPdf.page", page, pages)), left, y0 + 13.5f * mm, small, room);
    }
}
