using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace Reacao.App.Views.Controls;

/// <summary>
/// Milhares de trechos de reta de uma cor e espessura num desenho só, direto no Skia. Uma geometria com caneta obriga o
/// Avalonia a medir o contorno do traço (centenas de milissegundos com dezenas de milhares de trechos), e um DrawLine por
/// trecho custa o mesmo na gravação do quadro; aqui o limite é a área da vista.
/// <c>fast</c>: um pixel sem suavização, para a câmera em movimento.
/// </summary>
internal sealed class StrokeBatch(Rect bounds, uint argb, double thickness, float[] segments, bool fast = false) : ICustomDrawOperation
{
    public Rect Bounds => bounds;

    public bool HitTest(Point p) => false;

    public bool Equals(ICustomDrawOperation? other) => false;

    public void Dispose()
    {
    }

    public void Render(ImmediateDrawingContext context)
    {
        if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } feature)
        {
            // Sem Skia: trecho a trecho.
            var pen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromUInt32(argb)), thickness, lineCap: PenLineCap.Round);
            for (var i = 0; i + 3 < segments.Length; i += 4)
                context.DrawLine(pen, new Point(segments[i], segments[i + 1]), new Point(segments[i + 2], segments[i + 3]));
            return;
        }

        using var lease = feature.Lease();
        using var paint = new SKPaint
        {
            Color = new SKColor(argb),
            StrokeWidth = fast ? 0 : (float)thickness, // zero: um pixel, o traço mais barato
            StrokeCap = fast ? SKStrokeCap.Butt : SKStrokeCap.Round,
            IsAntialias = !fast,
            Style = SKPaintStyle.Stroke,
        };
        var points = new SKPoint[segments.Length / 2];
        for (var i = 0; i < points.Length; i++)
            points[i] = new SKPoint(segments[2 * i], segments[2 * i + 1]);
        lease.SkCanvas.DrawPoints(SKPointMode.Lines, points, paint);
    }
}
