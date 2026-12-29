using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Reacao.Editor.Results;

namespace Reacao.App.Modules.Concreto;

/// <summary>
/// Corte longitudinal da escada no padrão usual: o concreto com os degraus e as barras dentro, e cada posição repetida para fora com a
/// chamada (as de baixo embaixo, as negativas em cima), mais as cotas dos patamares, do lance e do desnível.
/// </summary>
public sealed class StairSectionView : Control
{
    public static readonly StyledProperty<StairDetail?> DetailProperty = AvaloniaProperty.Register<StairSectionView, StairDetail?>(nameof(Detail));

    static StairSectionView()
    {
        AffectsRender<StairSectionView>(DetailProperty);
        AffectsMeasure<StairSectionView>(DetailProperty);
    }

    public StairDetail? Detail { get => GetValue(DetailProperty); set => SetValue(DetailProperty, value); }

    // Distância (m) das barras repetidas para fora do concreto e a sobra do desenho em cima e embaixo.
    private const double Above = 0.40, Margin0 = 46, Dimensions = 44;

    /// <summary>Chamada da barra: "11 N1 φ12.5 c/11 C=612" (cm).</summary>
    public static string Callout(StairBar b) =>
        FormattableString.Invariant($"{b.Count} {b.Mark} φ{b.Diameter * 1000:0.0} c/{b.Spacing * 100:0.#} C={Math.Round(b.Length * 100):0}");

    // As barras repetidas passam por baixo das vigas dos apoios.
    private static double Below(StairDetail d) => d.Beams.Select(b => b.Top - b.Bottom - d.Stair.Thickness + 0.15).Append(0.45).Max();

    private static (double Scale, double Top, double Bottom) Fit(StairDetail d, double width)
    {
        var top = d.Outline.Max(p => p.Z) + Above + 0.25;
        var bottom = d.Outline.Min(p => p.Z) - (d.Bars.Any(b => b.Starter) ? 2 : 1) * Below(d) - 0.25;
        return (Math.Min((width - 2 * Margin0) / d.Stair.Span, 460 / (top - bottom)), top, bottom);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Detail is not { } d)
            return default;
        var (scale, top, bottom) = Fit(d, double.IsFinite(availableSize.Width) ? availableSize.Width : 700);
        return new Size(0, Math.Max((top - bottom) * scale, 0) + Dimensions);
    }

    public override void Render(DrawingContext context)
    {
        if (Detail is not { } d)
            return;
        var (scale, top, bottom) = Fit(d, Bounds.Width);
        if (scale < 10)
            return;
        Point P((double X, double Z) p, double dz = 0) => new(Margin0 + p.X * scale, (top - p.Z - dz) * scale);
        var red = Brushes.IndianRed;
        var gray = Brushes.Gray;
        var line = new Pen(gray, 0.8);

        var shape = new StreamGeometry();
        using (var g = shape.Open())
        {
            g.BeginFigure(P(d.Outline[0]), true);
            foreach (var p in d.Outline.Skip(1))
                g.LineTo(P(p));
            g.EndFigure(true);
        }

        foreach (var b in d.Beams)
            context.DrawRectangle(new SolidColorBrush(Color.FromArgb(70, 160, 160, 160)), new Pen(gray, 1.2), new Rect(P((b.X0, b.Top)), P((b.X1, b.Bottom))));
        context.DrawGeometry(new SolidColorBrush(Color.FromArgb(50, 160, 160, 160)), new Pen(gray, 1.2), shape);
        void Path(StairBar b, IPen pen, double dz)
        {
            for (var i = 0; i + 1 < b.Path.Count; i++)
                context.DrawLine(pen, P(b.Path[i], dz), P(b.Path[i + 1], dz));
        }

        var inside = new Pen(red, 1.2);
        var outside = new Pen(red, 1.8);
        var middle = d.Stair.Span / 2;
        foreach (var b in d.Bars.Where(b => b.Path.Count > 0))
        {
            Path(b, inside, 0);
            var dz = b.Top ? Above : ReferenceEquals(b, d.Bars[0]) ? -Below(d) : -2 * Below(d);
            Path(b, outside, dz);
            var (p, q) = b.Path.Zip(b.Path.Skip(1)).MaxBy(s => double.Hypot(s.Second.X - s.First.X, s.Second.Z - s.First.Z));
            if (q.X < p.X)
                (p, q) = (q, p);
            var text = new FormattedText(Callout(b), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, 11, red);
            var (a, c) = (P(p, dz), P(q, dz));
            // Centrado no trecho mais comprido, sem passar das bordas do quadro.
            var angle = Math.Atan2(c.Y - a.Y, c.X - a.X);
            var x = Math.Clamp((a.X + c.X) / 2, text.Width / 2 * Math.Cos(angle) + 2, Math.Max(Bounds.Width - text.Width / 2 * Math.Cos(angle) - 2, text.Width));
            using (context.PushTransform(Matrix.CreateRotation(angle) * Matrix.CreateTranslation(x, (a.Y + c.Y) / 2 + (x - (a.X + c.X) / 2) * Math.Tan(angle))))
                context.DrawText(text, new Point(-text.Width / 2, b.Top || ReferenceEquals(b, d.Bars[0]) ? -text.Height - 2 : 2));
        }

        foreach (var p in d.Distribution)
            context.DrawEllipse(red, null, P(p), 2, 2);
        // Distribuição: chamada com a linha até a barra do meio.
        var dot = d.Distribution.MinBy(p => Math.Abs(p.X - middle * 0.6));
        var note = new Point(P(dot).X + 60, P(dot, -0.22).Y + 12);
        context.DrawLine(line, P(dot), note);
        ConcreteSectionView.Text(context, Callout(d.Bars[^1]), new Point(note.X + 2, note.Y - 7), red, 11);

        // Cotas: patamares e lance na horizontal, desnível na vertical.
        var s = d.Stair;
        var y = (top - bottom) * scale + 18;
        foreach (var (from, to, extra) in new[] { (0.0, s.StartLanding, ""), (s.StartLanding, s.StartLanding + s.Flight, string.Create(CultureInfo.CurrentCulture, $" ({s.Risers - 1} × {s.Tread * 100:0.0})")), (s.Span - s.EndLanding, s.Span, "") })
        {
            if (to - from < 1e-6)
                continue;
            var (x0, x1) = (P((from, 0)).X, P((to, 0)).X);
            context.DrawLine(line, new Point(x0, y), new Point(x1, y));
            foreach (var x in new[] { x0, x1 })
                context.DrawLine(line, new Point(x, y - 4), new Point(x, y + 4));
            ConcreteSectionView.Text(context, FormattableString.Invariant($"{(to - from) * 100:0}") + extra, new Point((x0 + x1) / 2 - 10 - extra.Length * 2.6, y + 4), gray, 11);
        }

        var side = P((d.Beams.Select(b => b.X1).Append(s.Span).Max(), 0)).X + 12;
        var (low, high) = (P((0, 0)).Y, P((0, s.End.Z - s.Start.Z)).Y);
        context.DrawLine(line, new Point(side, low), new Point(side, high));
        foreach (var v in new[] { low, high })
            context.DrawLine(line, new Point(side - 4, v), new Point(side + 4, v));
        ConcreteSectionView.Text(context, FormattableString.Invariant($"{(s.End.Z - s.Start.Z) * 100:0}"), new Point(side + 6, (low + high) / 2 - 7), gray, 11);
    }
}
