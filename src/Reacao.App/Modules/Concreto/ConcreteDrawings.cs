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

    public static readonly StyledProperty<(double B, double H, double Cover, int Count, double Diameter, bool Circle, bool LongFaces)?> ColumnProperty =
        AvaloniaProperty.Register<ConcreteSectionView, (double B, double H, double Cover, int Count, double Diameter, bool Circle, bool LongFaces)?>(nameof(Column));

    static ConcreteSectionView() => AffectsRender<ConcreteSectionView>(DetailProperty, ColumnProperty);

    public ConcreteBeamDetail? Detail { get => GetValue(DetailProperty); set => SetValue(DetailProperty, value); }

    public (double B, double H, double Cover, int Count, double Diameter, bool Circle, bool LongFaces)? Column { get => GetValue(ColumnProperty); set => SetValue(ColumnProperty, value); }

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
        if (Detail is { } legs)
            foreach (var (from, to) in Reacao.Codes.Concrete.Detailing.BeamDetailing.InnerLegs(b, cover, legs.Stirrups))
                context.DrawRectangle(null, stirrupPen, new Rect(P(from, h - s), P(to, s)));
        void Row(int count, double diameter, double z, double vibrator)
        {
            var free = b - 2 * (cover + stirrup) - diameter;
            for (var i = 0; i < count; i++)
            {
                var y = cover + stirrup + diameter / 2 + Reacao.Codes.Concrete.Detailing.BarChoice.Place(i, count, free, diameter, vibrator);
                context.DrawEllipse(bar, null, P(y, z), Math.Max(2, diameter / 2 * scale), Math.Max(2, diameter / 2 * scale));
            }
        }

        if (Detail is { } detail)
        {
            // Camadas a partir da face: o que cabe numa linha com o espaçamento livre de 2 cm, φ ou 1,2·agregado.
            void Face(Reacao.Codes.Concrete.Detailing.AdoptedBars bars, Func<double, double> z, double vibrator)
            {
                var phi = bars.Diameter;
                var gap = Math.Max(Math.Max(0.020, phi), 1.2 * detail.Aggregate);
                var perLayer = Math.Max(2, Reacao.Codes.Concrete.Detailing.BarChoice.PerLayer(b - 2 * (cover + stirrup), phi, detail.Aggregate, vibrator));
                for (int left = bars.Count, layer = 0; left > 0; layer++, left -= perLayer)
                    Row(Math.Min(left, perLayer), phi, z(cover + stirrup + phi / 2 + layer * (phi + gap)), vibrator);
            }

            Face(detail.Bottom, depth => depth, 0);
            var top = detail.Top ?? new Reacao.Codes.Concrete.Detailing.AdoptedBars(2, 0.008);
            Face(top, depth => h - depth, detail.VibratorGap);
        }
        else if (Column is { } col)
        {
            foreach (var (y, z) in Reacao.Codes.Concrete.Detailing.ColumnDetailing.Positions(b, h, cover, stirrup, col.Diameter, col.Count, col.LongFaces))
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
/// Elevação da viga no padrão de detalhamento usual (como o Eberick): barras de cima desenhadas acima da viga e as de baixo
/// abaixo, cada uma com a chamada "quantidade posição φ C=comprimento" e o trecho reto em cm; viga com os apoios, cota do
/// vão e b × h; faixa de estribos cotada ("n Nk c/s"); estribo desdobrado com as medidas internas; e a envoltória de
/// momentos (positivo para baixo) para conferir a cobertura.
/// </summary>
public sealed class ConcreteElevationView : Control
{
    public static readonly StyledProperty<ConcreteBeamDetail?> DetailProperty = AvaloniaProperty.Register<ConcreteElevationView, ConcreteBeamDetail?>(nameof(Detail));

    static ConcreteElevationView()
    {
        AffectsRender<ConcreteElevationView>(DetailProperty, BandsProperty, LayersProperty, SteelProperty);
        AffectsMeasure<ConcreteElevationView>(DetailProperty, SteelProperty);
    }

    public ConcreteBeamDetail? Detail { get => GetValue(DetailProperty); set => SetValue(DetailProperty, value); }

    public static readonly StyledProperty<IReadOnlyList<(double From, double To, double Spacing)>?> BandsProperty =
        AvaloniaProperty.Register<ConcreteElevationView, IReadOnlyList<(double From, double To, double Spacing)>?>(nameof(Bands));

    /// <summary>Faixas de estribo (ConcreteMemberDesigner.StirrupBands); nulas = o espaçamento do detalhamento na viga toda.</summary>
    public IReadOnlyList<(double From, double To, double Spacing)>? Bands { get => GetValue(BandsProperty); set => SetValue(BandsProperty, value); }

    /// <summary>Trechos cotados da faixa de estribos ("4 N5 c/13"), com a contagem ⌊(fim − início)/s⌋ ≥ 1 de cada faixa.</summary>
    public static IReadOnlyList<(double From, double To, string Text)> Zones(ConcreteBeamDetail d, IReadOnlyList<(double From, double To, double Spacing)>? bands)
    {
        var mark = $"N{d.Result.Bars.Count + 1}";
        if (bands is not { Count: > 1 })
            return [(d.Faces.Start, d.Envelope[^1].X - d.Faces.End, Stirrups(d).Zone)];
        return [.. bands.Select(b => (b.From, b.To, FormattableString.Invariant(
            $"{Math.Max(1, (int)Math.Floor((b.To - b.From) / b.Spacing + 1e-9))} {mark} c/{b.Spacing * 100:0.#}")))];
    }

    private const double Row = 30, BeamHeight = 36, Envelope = 110;
    internal const double Left = 40, StirrupWidth = 110;

    public static readonly StyledProperty<BeamSteelChart?> SteelProperty = AvaloniaProperty.Register<ConcreteElevationView, BeamSteelChart?>(nameof(Steel));

    /// <summary>Barras no lugar que vão para o Revit e as faces dos apoios; nulo = as posições do detalhamento do vão isolado.</summary>
    public BeamSteelChart? Steel { get => GetValue(SteelProperty); set => SetValue(SteelProperty, value); }

    /// <summary>
    /// Trecho em x que cabe no quadro, o mesmo da elevação e do gráfico de As: a viga, os apoios e as pontas das barras, até
    /// um quarto do vão para cada lado (a barra que segue pela vizinha aparece cortada na borda).
    /// </summary>
    public static (double From, double To) Range(double length, IEnumerable<Reacao.Codes.Concrete.Detailing.DetailedBar> bars, BeamSteelChart? steel) =>
        (Math.Max(-length / 4, bars.Select(b => b.Start).Append(-(steel?.Start.Outer ?? 0)).Append(0).Min()),
            Math.Min(1.25 * length, bars.Select(b => b.End).Append(length + (steel?.End.Outer ?? 0)).Append(length).Max()));

    public static readonly StyledProperty<IReadOnlyDictionary<string, IReadOnlyList<int>>?> LayersProperty =
        AvaloniaProperty.Register<ConcreteElevationView, IReadOnlyDictionary<string, IReadOnlyList<int>>?>(nameof(Layers));

    /// <summary>Camadas de cada posição (1 junto à face); nulas = chamada sem camada.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<int>>? Layers { get => GetValue(LayersProperty); set => SetValue(LayersProperty, value); }

    /// <summary>Chamada da barra: "2 N1 φ16.0 C=721 (1c)" (comprimento desenvolvido em cm; camada quando conhecida).</summary>
    public static string Callout(Reacao.Codes.Concrete.Detailing.DetailedBar b, IReadOnlyDictionary<string, IReadOnlyList<int>>? layers = null) =>
        FormattableString.Invariant($"{b.Quantity} {b.Mark} φ{b.Diameter * 1000:0.0} C={Math.Round(b.Length * 100):0}")
        + (layers?.GetValueOrDefault(b.Mark) is { Count: > 0 } l ? $" ({string.Join("/", l.Select(x => x + "c"))})" : "");

    /// <summary>Faixa de estribos ("32 N3 c/16") e chamada do estribo desdobrado ("32 N3 φ5.0 C=127").</summary>
    public static (string Zone, string Callout) Stirrups(ConcreteBeamDetail d)
    {
        var mark = $"N{d.Result.Bars.Count + 1}";
        var s = d.Stirrups;
        return (FormattableString.Invariant($"{d.Result.StirrupCount} {mark} c/{s.Spacing * 100:0.#}"),
            FormattableString.Invariant($"{d.Result.StirrupCount} {mark} φ{s.Diameter * 1000:0.0} C={Math.Round(d.Result.StirrupLength * 100):0}")
                + (d.Result.InnerStirrups is { Count: > 0 } i ? FormattableString.Invariant($"\n{d.Result.StirrupCount * i.Count} N{d.Result.Bars.Count + 3} φ{s.Diameter * 1000:0.0} C={Math.Round(i.Length * 100):0}") : ""));
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var bars = (Steel?.Bars ?? Detail?.Result.Bars)?.Count ?? 0;
        return new Size(0, 20 + bars * Row + BeamHeight + 70 + Envelope);
    }

    public override void Render(DrawingContext context)
    {
        if (Detail is not { } d || d.Envelope.Count < 2)
            return;
        var length = d.Envelope[^1].X;
        if (!(length > 0))
            return;
        var width = Bounds.Width - Left - 14 - StirrupWidth;
        if (width < 100)
            return;
        var bars = Steel?.Bars ?? d.Result.Bars;
        var (from0, to0) = Range(length, bars, Steel);
        double X(double x) => Left + (Math.Clamp(x, from0, to0) - from0) / (to0 - from0) * width;
        var pen = new Pen(Brushes.IndianRed, 1.8);
        var line = new Pen(Brushes.Gray, 0.8);
        var gray = Brushes.Gray;
        var red = Brushes.IndianRed;
        const double hook = 8;
        var top = bars.Where(b => !b.Bottom).ToList();
        var bottom = bars.Where(b => b.Bottom).ToList();

        // Barra desenhada fora da viga: chamada acima, trecho reto (cm) abaixo, ganchos para o lado da viga.
        void Bar(Reacao.Codes.Concrete.Detailing.DetailedBar b, double y, bool hooksDown)
        {
            var (x0, x1) = (X(b.Start), X(b.End));
            context.DrawLine(pen, new Point(x0, y), new Point(x1, y));
            var dy = hooksDown ? hook : -hook;
            if (b.HookStart && b.Start >= from0 - 1e-9) context.DrawLine(pen, new Point(x0, y), new Point(x0, y + dy));
            if (b.HookEnd && b.End <= to0 + 1e-9) context.DrawLine(pen, new Point(x1, y), new Point(x1, y + dy));
            var mid = (x0 + x1) / 2;
            ConcreteSectionView.Text(context, Callout(b, Layers), new Point(mid - 50, y - 16), red, 11);
            ConcreteSectionView.Text(context, FormattableString.Invariant($"{Math.Round((b.End - b.Start) * 100):0}"),
                new Point(mid - 10, y + (hooksDown ? 1 : 1)), gray, 10);
        }

        var y = 20.0;
        for (var i = top.Count - 1; i >= 0; i--, y += Row)
            Bar(top[i], y + 12, hooksDown: true);

        // Viga, apoios (da face de fora à de dentro, ou um traço no nó sem pilar) e as barras dentro dela.
        var beamTop = y + 4;
        context.DrawRectangle(new SolidColorBrush(Color.FromArgb(40, 160, 160, 160)), new Pen(Brushes.Gray, 1.2),
            new Rect(X(0), beamTop, X(length) - X(0), BeamHeight));
        foreach (var (x, a, b) in new[] { (0.0, -(Steel?.Start.Outer ?? 0), Steel?.Start.Inner ?? 0), (length, length - (Steel?.End.Inner ?? 0), length + (Steel?.End.Outer ?? 0)) })
            if (b - a > 1e-6)
                context.DrawRectangle(new SolidColorBrush(Color.FromArgb(70, 160, 160, 160)), new Pen(Brushes.Gray, 1.2), new Rect(X(a), beamTop - 5, X(b) - X(a), BeamHeight + 10));
            else
                context.DrawLine(new Pen(Brushes.Gray, 3), new Point(X(x), beamTop + BeamHeight), new Point(X(x), beamTop + BeamHeight + 8));
        var inside = new Pen(Brushes.IndianRed, 1.2);
        for (var i = 0; i < top.Count; i++)
            context.DrawLine(inside, new Point(X(top[i].Start), beamTop + 4 + i * 3), new Point(X(top[i].End), beamTop + 4 + i * 3));
        for (var i = 0; i < bottom.Count; i++)
            context.DrawLine(inside, new Point(X(bottom[i].Start), beamTop + BeamHeight - 4 - i * 3), new Point(X(bottom[i].End), beamTop + BeamHeight - 4 - i * 3));

        // Cota do vão com b × h e a faixa de estribos cotada.
        void Dimension(double yd, string text, double from, double to)
        {
            context.DrawLine(line, new Point(X(from), yd), new Point(X(to), yd));
            context.DrawLine(line, new Point(X(from), yd - 4), new Point(X(from), yd + 4));
            context.DrawLine(line, new Point(X(to), yd - 4), new Point(X(to), yd + 4));
            ConcreteSectionView.Text(context, text, new Point(X((from + to) / 2) - 26, yd - 15), gray, 11);
        }

        y = beamTop + BeamHeight + 26;
        Dimension(y, FormattableString.Invariant($"{length * 100:0} · {d.Width * 100:0} × {d.Height * 100:0}"), 0, length);
        y += 24;
        var callout = Stirrups(d).Callout;
        foreach (var (from, to, text) in Zones(d, Bands))
            Dimension(y, text, from, to);
        y += 14;

        for (var i = 0; i < bottom.Count; i++, y += Row)
            Bar(bottom[i], y + 16, hooksDown: false);

        // Estribo desdobrado: medidas internas (cm) e a chamada.
        var inner = (B: d.Width - 2 * d.Cover, H: d.Height - 2 * d.Cover);
        var k = Math.Min(60 / inner.H, 50 / inner.B);
        var sx = Bounds.Width - StirrupWidth + 20;
        context.DrawRectangle(null, new Pen(Brushes.SteelBlue, 1.6), new Rect(sx, beamTop - 20, inner.B * k, inner.H * k));
        foreach (var (from, to) in Reacao.Codes.Concrete.Detailing.BeamDetailing.InnerLegs(d.Width, d.Cover, d.Stirrups))
            context.DrawRectangle(null, new Pen(Brushes.SteelBlue, 1.6), new Rect(sx + (from - d.Cover) * k, beamTop - 20, (to - from) * k, inner.H * k));
        ConcreteSectionView.Text(context, FormattableString.Invariant($"{inner.H * 100:0}"), new Point(sx + inner.B * k + 4, beamTop - 20 + inner.H * k / 2 - 7), gray, 10);
        ConcreteSectionView.Text(context, FormattableString.Invariant($"{inner.B * 100:0}"), new Point(sx + inner.B * k / 2 - 6, beamTop - 18 + inner.H * k), gray, 10);
        ConcreteSectionView.Text(context, callout, new Point(sx - 14, beamTop - 2 + inner.H * k + 12), Brushes.SteelBlue, 10);

        // Envoltória de momentos abaixo de tudo (kN·m em escala própria).
        var baseY = y + 8 + Envelope / 2;
        var mMax = Math.Max(d.Envelope.Max(p => Math.Max(p.MPositive, -p.MNegative)), 1e-9);
        var mScale = (Envelope / 2 - 6) / mMax;
        context.DrawLine(line, new Point(X(0), baseY), new Point(X(length), baseY));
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
