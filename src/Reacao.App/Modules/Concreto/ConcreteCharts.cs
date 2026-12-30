using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Reacao.App.Localization;
using Reacao.Codes.Concrete;

namespace Reacao.App.Modules.Concreto;

/// <summary>Base dos gráficos do concreto: cores do tema, eixo com valores redondos e leitura no ponteiro.</summary>
public abstract class ConcreteChart : Control
{
    /// <summary>Ponteiro sobre o gráfico; nulo fora dele.</summary>
    protected Point? Pointer { get; private set; }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        Pointer = e.GetPosition(this);
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        Pointer = null;
        InvalidateVisual();
    }

    protected IBrush ThemeBrush(string key, IBrush fallback) => this.TryFindResource(key, ActualThemeVariant, out var r) && r is IBrush b ? b : fallback;

    protected IBrush Ink => ThemeBrush("R.Text2", Brushes.Gray);

    protected IBrush Mute => ThemeBrush("R.Mute", Brushes.Gray);

    protected IBrush Red => ThemeBrush("R.Danger", Brushes.Red);

    protected IBrush Green => ThemeBrush("R.Ok", Brushes.Green);

    protected Pen GridPen => new(ThemeBrush("R.Line2", Brushes.DimGray), 0.8);

    protected static string T(string key) => Localizer.Instance[key];

    protected static string Num(double v, string f = "0.##") => (v + 0.0).ToString(f, Localizer.Instance.Culture); // + 0.0: sem "-0" no eixo

    /// <summary>Passo redondo (1, 2 ou 5 × 10ⁿ) para umas <paramref name="lines"/> divisões.</summary>
    internal static double Step(double span, int lines)
    {
        var raw = span / lines;
        var ten = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        return new[] { 1, 2, 5, 10 }.First(k => k * ten >= raw - 1e-12 * ten) * ten;
    }

    protected static void Polyline(DrawingContext context, Pen pen, IEnumerable<Point> points, IBrush? fill = null)
    {
        var list = points.ToList();
        if (list.Count < 2)
            return;
        var figure = new StreamGeometry();
        using (var g = figure.Open())
        {
            g.BeginFigure(list[0], fill is not null);
            foreach (var p in list.Skip(1))
                g.LineTo(p);
            g.EndFigure(false);
        }

        context.DrawGeometry(fill, pen, figure);
    }

    // Etiqueta da leitura, sempre dentro do quadro.
    protected void Readout(DrawingContext context, Point at, string text)
    {
        var label = new FormattedText(text, Localizer.Instance.Culture, FlowDirection.LeftToRight, Typeface.Default, 11, ThemeBrush("R.Text", Brushes.White));
        var x = Math.Clamp(at.X + 12, 0, Math.Max(0, Bounds.Width - label.Width - 12));
        var y = Math.Clamp(at.Y - label.Height - 14, 0, Math.Max(0, Bounds.Height - label.Height - 8));
        context.DrawRectangle(ThemeBrush("R.Bg3", Brushes.Black), GridPen, new Rect(x, y, label.Width + 12, label.Height + 8), 3, 3);
        context.DrawText(label, new Point(x + 6, y + 4));
    }
}

/// <summary>
/// As ao longo da viga no x da elevação: necessária em vermelho e efetiva em verde, a de cima para cima do eixo e a de baixo
/// para baixo; tracejado, a mínima da seção. O trecho em que falta aço sai preenchido de vermelho.
/// </summary>
public sealed class BeamSteelChartView : ConcreteChart
{
    public static readonly StyledProperty<BeamRun?> RunProperty = AvaloniaProperty.Register<BeamSteelChartView, BeamRun?>(nameof(Run));

    static BeamSteelChartView() => AffectsRender<BeamSteelChartView>(RunProperty);

    /// <summary>A viga inteira: cada vão tem a sua mínima e a leitura é no x da viga.</summary>
    public BeamRun? Run { get => GetValue(RunProperty); set => SetValue(RunProperty, value); }

    public override void Render(DrawingContext context)
    {
        // Fundo transparente: sem ele o ponteiro só é visto em cima das linhas.
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        var width = Bounds.Width - ConcreteElevationView.Left - 14 - ConcreteElevationView.StirrupWidth;
        if (Run is not { } run || run.Spans.Any(s => s.Steel.Points.Count < 2) || width < 100 || Bounds.Height < 80)
            return;
        var (from, to) = ConcreteElevationView.Range(run);
        // A mínima só vale na face que tem momento: o porta-estribos não precisa dela.
        double Minimum(BeamSteelChart s, bool top) => s.Points.Any(p => (top ? p.NeedTop : p.NeedBottom) > 0) ? top ? s.MinimumTop : s.MinimumBottom : 0;
        var up = run.Spans.Max(s => Math.Max(s.Steel.Points.Max(p => Math.Max(p.NeedTop, p.HaveTop)), Minimum(s.Steel, true))) * 1e4 * 1.08;
        var down = run.Spans.Max(s => Math.Max(s.Steel.Points.Max(p => Math.Max(p.NeedBottom, p.HaveBottom)), Minimum(s.Steel, false))) * 1e4 * 1.08;
        var scale = (Bounds.Height - 30) / (up + down);
        var zero = 8 + up * scale;
        double X(double x) => ConcreteElevationView.Left + (x - from) / (to - from) * width;
        double Y(double m2, bool top) => zero + (top ? -1 : 1) * m2 * 1e4 * scale;

        var step = Step(up + down, Math.Clamp((int)(Bounds.Height / 32), 3, 8));
        for (var k = -(int)(down / step); k <= (int)(up / step); k++)
        {
            var y = zero - k * step * scale;
            context.DrawLine(k == 0 ? new Pen(Mute, 1) : GridPen, new Point(X(from), y), new Point(X(to), y));
            ConcreteSectionView.Text(context, Num(Math.Abs(k * step)), new Point(6, y - 7), Mute, 10);
        }

        foreach (var x in run.Spans.SelectMany(s => new[] { s.Steel.Points[0].X, s.Steel.Points[^1].X }))
            context.DrawLine(GridPen, new Point(X(x), 8), new Point(X(x), Bounds.Height - 22));
        var xStep = Step(to - from, 8);
        for (var x = 0.0; x <= run.Spans[^1].To + 1e-9; x += xStep)
            ConcreteSectionView.Text(context, Num(x) + (x == 0 ? " m" : ""), new Point(X(x) - 4, Bounds.Height - 17), Mute, 10);

        foreach (var (top, need, have) in new (bool, Func<BeamSteelPoint, double>, Func<BeamSteelPoint, double>)[] { (true, p => p.NeedTop, p => p.HaveTop), (false, p => p.NeedBottom, p => p.HaveBottom) })
        {
            foreach (var steel in run.Spans.Select(s => s.Steel))
            {
                var points = steel.Points;
                if (Minimum(steel, top) is > 0 and var minimum)
                    context.DrawLine(new Pen(Red, 1, new DashStyle([5, 4], 0)), new Point(X(points[0].X), Y(minimum, top)), new Point(X(points[^1].X), Y(minimum, top)));
                using (context.PushOpacity(0.35))
                    foreach (var (p, q) in points.Zip(points.Skip(1)).Where(s => need(s.First) > have(s.First) + 1e-7 || need(s.Second) > have(s.Second) + 1e-7))
                        context.FillRectangle(Red, new Rect(new Point(X(p.X), Y(Math.Min(have(p), have(q)), top)), new Point(X(q.X), Y(Math.Max(need(p), need(q)), top))).Normalize());
                Polyline(context, new Pen(Red, 2), points.Select(p => new Point(X(p.X), Y(need(p), top))));
                Polyline(context, new Pen(Green, 2), points.Select(p => new Point(X(p.X), Y(have(p), top))));
            }

            ConcreteSectionView.Text(context, T(top ? "concreteCharts.top" : "concreteCharts.bottom"), new Point(X(to) + 8, top ? 6 : Bounds.Height - 38), Ink, 11);
        }

        // Legenda na faixa do estribo desdobrado da elevação.
        foreach (var (i, pen, key) in new[] { (0, new Pen(Red, 2), "need"), (1, new Pen(Green, 2), "have"), (2, new Pen(Red, 1, new DashStyle([5, 4], 0)), "minimum") })
        {
            var y = Bounds.Height / 2 - 22 + i * 17;
            context.DrawLine(pen, new Point(X(to) + 8, y), new Point(X(to) + 26, y));
            ConcreteSectionView.Text(context, T("concreteCharts.legend." + key), new Point(X(to) + 31, y - 7), Ink, 10.5);
        }

        if (Pointer is not { } at || at.X < X(run.Spans[0].Steel.Points[0].X) || at.X > X(run.Spans[^1].Steel.Points[^1].X))
            return;
        var near = run.Spans.SelectMany(s => s.Steel.Points).MinBy(p => Math.Abs(X(p.X) - at.X))!;
        var isTop = at.Y < zero;
        var (n, h) = isTop ? (near.NeedTop, near.HaveTop) : (near.NeedBottom, near.HaveBottom);
        context.DrawLine(new Pen(Mute, 1), new Point(X(near.X), 8), new Point(X(near.X), Bounds.Height - 22));
        context.DrawEllipse(Red, null, new Point(X(near.X), Y(n, isTop)), 4, 4);
        context.DrawEllipse(Green, null, new Point(X(near.X), Y(h, isTop)), 4, 4);
        Readout(context, at, Localizer.Instance.Format("concreteCharts.readout.beam", T(isTop ? "concreteCharts.top" : "concreteCharts.bottom"), Num(near.X, "0.00"), Num(n * 1e4), Num(h * 1e4)));
    }
}

/// <summary>
/// Envoltória resistente do pilar com o ponto solicitante da combinação escolhida: contorno My × Mz sob o Nd dela, ou
/// (<see cref="Axial"/>) o corte M × N na direção do momento. Ponto verde dentro, vermelho fora.
/// </summary>
public sealed class ColumnInteractionView : ConcreteChart
{
    public static readonly StyledProperty<ColumnInteraction?> InteractionProperty = AvaloniaProperty.Register<ColumnInteractionView, ColumnInteraction?>(nameof(Interaction));

    public static readonly StyledProperty<string?> CombinationProperty = AvaloniaProperty.Register<ColumnInteractionView, string?>(nameof(Combination));

    public static readonly StyledProperty<bool> AxialProperty = AvaloniaProperty.Register<ColumnInteractionView, bool>(nameof(Axial));

    public static readonly StyledProperty<bool> CompactProperty = AvaloniaProperty.Register<ColumnInteractionView, bool>(nameof(Compact));

    static ColumnInteractionView() => AffectsRender<ColumnInteractionView>(InteractionProperty, CombinationProperty, AxialProperty, CompactProperty);

    /// <summary>Miniatura da prumada: só os dois eixos, sem a escala nem a leitura no ponteiro.</summary>
    public bool Compact { get => GetValue(CompactProperty); set => SetValue(CompactProperty, value); }

    public ColumnInteraction? Interaction { get => GetValue(InteractionProperty); set => SetValue(InteractionProperty, value); }

    public string? Combination { get => GetValue(CombinationProperty); set => SetValue(CombinationProperty, value); }

    public bool Axial { get => GetValue(AxialProperty); set => SetValue(AxialProperty, value); }

    // A curva pede dezenas de equilíbrios da seção: guardada para não refazer a cada movimento do ponteiro.
    private (ColumnInteraction? Source, string? Combination, bool Axial, IReadOnlyList<Point> Curve) _cache;

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        var points = Interaction?.Points.Where(p => p.Combination == Combination && double.IsFinite(p.My) && double.IsFinite(p.Mz)).ToList() ?? [];
        if (points.Count == 0 || !Compact && (Bounds.Width < 160 || Bounds.Height < 120))
            return;
        var worst = points[0];
        if (_cache.Source != Interaction || _cache.Combination != Combination || _cache.Axial != Axial)
            _cache = (Interaction, Combination, Axial, Axial
                ? [.. Interaction!.AxialCut(worst.My, worst.Mz).Select(p => new Point(p.M, p.N))]
                : [.. Interaction!.Contour(worst.Nd).Select(p => new Point(p.My, p.Mz))]);
        var curve = _cache.Curve;
        Point Value(ColumnInteractionPoint p) => Axial ? new(Math.Sqrt(p.My * p.My + p.Mz * p.Mz), p.Nd) : new(p.My, p.Mz);
        // No corte só entra o ponto que governa: os outros têm outra direção de momento.
        var shown = Axial ? [worst] : points;
        var all = curve.Concat(shown.Select(Value)).Append(default).ToList();
        var (xLow, xHigh, yLow, yHigh) = (all.Min(p => p.X), all.Max(p => p.X), all.Min(p => p.Y), all.Max(p => p.Y));
        if (xHigh - xLow < 1e-9 || yHigh - yLow < 1e-9)
            return;
        (xLow, xHigh, yLow, yHigh) = (xLow - (Axial ? 0 : 0.05 * (xHigh - xLow)), xHigh + 0.08 * (xHigh - xLow), yLow - 0.05 * (yHigh - yLow), yHigh + 0.05 * (yHigh - yLow));
        var (left, bottom, top, right) = Compact ? (6.0, 6.0, 6.0, 6.0) : (52.0, 34.0, 20.0, 10.0);
        var (sx, sy) = ((Bounds.Width - left - right) / (xHigh - xLow), (Bounds.Height - bottom - top) / (yHigh - yLow));
        Point P(Point v) => new(left + (v.X - xLow) * sx, top + (yHigh - v.Y) * sy);

        if (Compact)
        {
            context.DrawLine(GridPen, P(new(xLow, 0)), P(new(xHigh, 0)));
            context.DrawLine(GridPen, P(new(0, yLow)), P(new(0, yHigh)));
            ConcreteSectionView.Text(context, "My", new Point(Bounds.Width - 20, P(default).Y - 14), Mute, 10);
            ConcreteSectionView.Text(context, "Mz", new Point(P(default).X + 3, 2), Mute, 10);
        }
        else
            Scale();

        void Scale()
        {
            var (dx, dy) = (Step(xHigh - xLow, Math.Clamp((int)(Bounds.Width / 70), 3, 8)), Step(yHigh - yLow, Math.Clamp((int)(Bounds.Height / 45), 3, 8)));
            for (var x = Math.Ceiling(xLow / dx) * dx; x <= xHigh; x += dx)
            {
                context.DrawLine(Math.Abs(x) < dx / 2 ? new Pen(Mute, 1) : GridPen, P(new(x, yLow)), P(new(x, yHigh)));
                ConcreteSectionView.Text(context, Num(Math.Round(x, 6)), P(new(x, yLow)) + new Point(-8, 3), Mute, 10);
            }

            for (var y = Math.Ceiling(yLow / dy) * dy; y <= yHigh; y += dy)
            {
                context.DrawLine(Math.Abs(y) < dy / 2 ? new Pen(Mute, 1) : GridPen, P(new(xLow, y)), P(new(xHigh, y)));
                ConcreteSectionView.Text(context, Num(Math.Round(y, 6)), new Point(4, P(new(0, y)).Y - 7), Mute, 10);
            }

            ConcreteSectionView.Text(context, T(Axial ? "concreteCharts.axis.n" : "concreteCharts.axis.mz"), new Point(4, 2), Ink, 11);
            ConcreteSectionView.Text(context, T(Axial ? "concreteCharts.axis.m" : "concreteCharts.axis.my"), new Point(Bounds.Width - (Axial ? 62 : 70), Bounds.Height - 16), Ink, 11);
        }

        var line = ThemeBrush("R.DiagramLine", Brushes.SteelBlue);
        Polyline(context, new Pen(line, 2), curve.Select(P), new SolidColorBrush((line as ISolidColorBrush)?.Color ?? Colors.SteelBlue, 0.12));
        // Raio da origem ao ponto: o aproveitamento é o quanto dele o ponto anda até a envoltória.
        if (!Axial)
            context.DrawLine(new Pen(Mute, 1, new DashStyle([4, 4], 0)), P(default), P(Value(worst)));
        var ring = new Pen(ThemeBrush("R.Bg1", Brushes.Black), 2);
        foreach (var p in shown.AsEnumerable().Reverse())
        {
            var brush = p.Utilization <= 1 ? Green : Red;
            if (p.Minimum)
                context.DrawEllipse(null, new Pen(brush, 1.6), P(Value(p)), 4, 4);
            else
                context.DrawEllipse(brush, ring, P(Value(p)), Compact ? 5 : 6, Compact ? 5 : 6);
        }

        if (!Compact && Pointer is { } at && shown.MinBy(p => Point.Distance(P(Value(p)), at)) is { } near && Point.Distance(P(Value(near)), at) < 16)
            Readout(context, at, Localizer.Instance.Format(near.Minimum ? "concreteCharts.readout.minimum" : "concreteCharts.readout.column",
                near.Combination, Num(near.Nd), Num(near.My), Num(near.Mz), Num(near.Utilization * 100, "0.#")));
    }
}
