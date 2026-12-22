using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Reacao.Codes.Concrete;

namespace Reacao.App.Modules.Concreto;

/// <summary>
/// Seção transversal da viga (ou do pilar) em escala: contorno, estribo a um cobrimento da face e as barras adotadas,
/// as de baixo em camadas como cabem e as de cima numa linha; cotas b e h.
/// </summary>
public sealed class ConcreteSectionView : Control
{
    public static readonly StyledProperty<ConcreteBeamDetail?> DetailProperty = AvaloniaProperty.Register<ConcreteSectionView, ConcreteBeamDetail?>(nameof(Detail));

    public static readonly StyledProperty<(double B, double H, double Cover, int Count, double Diameter, bool Circle)?> ColumnProperty =
        AvaloniaProperty.Register<ConcreteSectionView, (double B, double H, double Cover, int Count, double Diameter, bool Circle)?>(nameof(Column));

    static ConcreteSectionView() => AffectsRender<ConcreteSectionView>(DetailProperty, ColumnProperty);

    public ConcreteBeamDetail? Detail { get => GetValue(DetailProperty); set => SetValue(DetailProperty, value); }

    public (double B, double H, double Cover, int Count, double Diameter, bool Circle)? Column { get => GetValue(ColumnProperty); set => SetValue(ColumnProperty, value); }

    public override void Render(DrawingContext context)
    {
        var (b, h, cover, stirrup) = Detail is { } d ? (d.Width, d.Height, d.Cover, d.Stirrups.Diameter)
            : Column is { } c ? (c.B, c.H, c.Cover, 0.005) : (0, 0, 0, 0);
        if (!(b > 0 && h > 0))
            return;
        var scale = Math.Min((Bounds.Width - 60) / b, (Bounds.Height - 40) / h);
        var origin = new Point((Bounds.Width - b * scale) / 2, (Bounds.Height - h * scale) / 2);
        Point P(double y, double z) => new(origin.X + y * scale, origin.Y + (h - z) * scale);
        var concrete = new Pen(Brushes.Gray, 1.5);
        var fill = new SolidColorBrush(Color.FromArgb(40, 160, 160, 160));
        var s = cover + stirrup / 2;
        var stirrupPen = new Pen(Brushes.SteelBlue, Math.Max(1, stirrup * scale));
        var bar = Brushes.IndianRed;
        if (Column is { Circle: true } circle)
        {
            context.DrawEllipse(fill, concrete, P(b / 2, b / 2), b / 2 * scale, b / 2 * scale);
            context.DrawEllipse(null, stirrupPen, P(b / 2, b / 2), (b / 2 - s) * scale, (b / 2 - s) * scale);
            foreach (var (y, z) in Reacao.Codes.Concrete.Detailing.ColumnDetailing.CircularPositions(b, cover, stirrup, circle.Diameter, circle.Count))
                context.DrawEllipse(bar, null, P(y, z), Math.Max(2, circle.Diameter / 2 * scale), Math.Max(2, circle.Diameter / 2 * scale));
            Text(context, $"Ø {b * 100:0.#}", new Point(origin.X + b * scale / 2 - 14, origin.Y + h * scale + 4), Brushes.Gray);
            return;
        }

        context.DrawRectangle(fill, concrete, new Rect(P(0, h), P(b, 0)));
        context.DrawRectangle(null, stirrupPen, new Rect(P(s, h - s), P(b - s, s)));
        void Row(int count, double diameter, double z)
        {
            var free = b - 2 * (cover + stirrup) - diameter;
            for (var i = 0; i < count; i++)
            {
                var y = cover + stirrup + diameter / 2 + (count == 1 ? free / 2 : free * i / (count - 1));
                context.DrawEllipse(bar, null, P(y, z), Math.Max(2, diameter / 2 * scale), Math.Max(2, diameter / 2 * scale));
            }
        }

        if (Detail is { } detail)
        {
            // Camadas de baixo: o que cabe numa linha com o espaçamento livre de 2 cm, φ ou 1,2·agregado.
            var phi = detail.Bottom.Diameter;
            var gap = Math.Max(Math.Max(0.020, phi), 1.2 * 0.019);
            var perLayer = Math.Max(2, (int)Math.Floor((b - 2 * (cover + stirrup) + gap) / (phi + gap)));
            for (int left = detail.Bottom.Count, layer = 0; left > 0; layer++, left -= perLayer)
                Row(Math.Min(left, perLayer), phi, cover + stirrup + phi / 2 + layer * (phi + gap));
            var top = detail.Top ?? new Reacao.Codes.Concrete.Detailing.AdoptedBars(2, 0.008);
            Row(top.Count, top.Diameter, h - cover - stirrup - top.Diameter / 2);
        }
        else if (Column is { } col)
        {
            foreach (var (y, z) in Reacao.Codes.Concrete.Detailing.ColumnDetailing.Positions(b, h, cover, stirrup, col.Diameter, col.Count))
                context.DrawEllipse(bar, null, P(y, z), Math.Max(2, col.Diameter / 2 * scale), Math.Max(2, col.Diameter / 2 * scale));
        }

        var text = Brushes.Gray;
        Text(context, $"{b * 100:0.#}", new Point(origin.X + b * scale / 2 - 10, origin.Y + h * scale + 4), text);
        Text(context, $"{h * 100:0.#}", new Point(origin.X + b * scale + 6, origin.Y + h * scale / 2 - 8), text);
    }

    internal static void Text(DrawingContext context, string s, Point at, IBrush brush, double size = 12) =>
        context.DrawText(new FormattedText(s, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, size, brush), at);
}

/// <summary>
/// Elevação da viga em escala horizontal: contorno, posições das barras com os pontos de corte e os ganchos, e a
/// envoltória de momentos (positivo para baixo, como se desenha no Brasil) para conferir a cobertura.
/// </summary>
public sealed class ConcreteElevationView : Control
{
    public static readonly StyledProperty<ConcreteBeamDetail?> DetailProperty = AvaloniaProperty.Register<ConcreteElevationView, ConcreteBeamDetail?>(nameof(Detail));

    static ConcreteElevationView() => AffectsRender<ConcreteElevationView>(DetailProperty);

    public ConcreteBeamDetail? Detail { get => GetValue(DetailProperty); set => SetValue(DetailProperty, value); }

    public override void Render(DrawingContext context)
    {
        if (Detail is not { } d || d.Envelope.Count < 2)
            return;
        var length = d.Envelope[^1].X;
        if (!(length > 0))
            return;
        var (left, width) = (30.0, Bounds.Width - 60);
        double X(double x) => left + x / length * width;
        var beamTop = 20.0;
        var beamHeight = Math.Min(60, Bounds.Height * 0.3);
        context.DrawRectangle(null, new Pen(Brushes.Gray, 1.2), new Rect(X(0), beamTop, width, beamHeight));

        // Barras: de cima para baixo na ordem da lista, as de cima acima e as de baixo abaixo.
        var bars = d.Result.Bars;
        var bottom = bars.Where(b => b.Bottom).ToList();
        var top = bars.Where(b => !b.Bottom).ToList();
        var pen = new Pen(Brushes.IndianRed, 2);
        var hook = 8.0;
        void Draw(Reacao.Codes.Concrete.Detailing.DetailedBar b, double y, bool down)
        {
            context.DrawLine(pen, new Point(X(b.Start), y), new Point(X(b.End), y));
            var dy = down ? -hook : hook;
            if (b.HookStart) context.DrawLine(pen, new Point(X(b.Start), y), new Point(X(b.Start), y + dy));
            if (b.HookEnd) context.DrawLine(pen, new Point(X(b.End), y), new Point(X(b.End), y + dy));
            ConcreteSectionView.Text(context, $"{b.Mark}", new Point(X((b.Start + b.End) / 2) - 8, y + (down ? 2 : -16)), Brushes.IndianRed, 11);
        }

        for (var i = 0; i < top.Count; i++)
            Draw(top[i], beamTop + 6 + i * 6, down: false);
        for (var i = 0; i < bottom.Count; i++)
            Draw(bottom[i], beamTop + beamHeight - 6 - i * 10, down: true);

        // Envoltória de momentos abaixo da viga (kN·m em escala própria).
        var baseY = beamTop + beamHeight + 20 + (Bounds.Height - beamTop - beamHeight - 30) / 2;
        var mMax = Math.Max(d.Envelope.Max(p => Math.Max(p.MPositive, -p.MNegative)), 1e-9);
        var mScale = (Bounds.Height - baseY - 8) / mMax;
        var axis = new Pen(Brushes.Gray, 0.8);
        context.DrawLine(axis, new Point(X(0), baseY), new Point(X(length), baseY));
        var positive = new Pen(Brushes.SteelBlue, 1.6);
        var negative = new Pen(Brushes.DarkOrange, 1.6);
        for (var i = 1; i < d.Envelope.Count; i++)
        {
            var (p, q) = (d.Envelope[i - 1], d.Envelope[i]);
            context.DrawLine(positive, new Point(X(p.X), baseY + p.MPositive * mScale), new Point(X(q.X), baseY + q.MPositive * mScale));
            if (p.MNegative < 0 || q.MNegative < 0)
                context.DrawLine(negative, new Point(X(p.X), baseY + p.MNegative * mScale), new Point(X(q.X), baseY + q.MNegative * mScale));
        }
    }
}
