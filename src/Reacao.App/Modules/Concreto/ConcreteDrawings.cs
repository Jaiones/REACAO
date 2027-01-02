using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Reacao.Codes.Concrete;

namespace Reacao.App.Modules.Concreto;

/// <summary>
/// Seção transversal da viga (ou do pilar) em escala: contorno, estribo a um cobrimento da face e as barras no lugar,
/// com a posição de cada uma na viga; cotas b e h.
/// </summary>
public sealed class ConcreteSectionView : Control
{
    public static readonly StyledProperty<ConcreteBeamDetail?> DetailProperty = AvaloniaProperty.Register<ConcreteSectionView, ConcreteBeamDetail?>(nameof(Detail));

    public static readonly StyledProperty<(double B, double H, double Cover, int Count, double Diameter, bool Circle, IReadOnlyList<(double Y, double Z)> Positions)?> ColumnProperty =
        AvaloniaProperty.Register<ConcreteSectionView, (double B, double H, double Cover, int Count, double Diameter, bool Circle, IReadOnlyList<(double Y, double Z)> Positions)?>(nameof(Column));

    public static readonly StyledProperty<IReadOnlyList<BeamCutBar>?> CutProperty = AvaloniaProperty.Register<ConcreteSectionView, IReadOnlyList<BeamCutBar>?>(nameof(Cut));

    static ConcreteSectionView() => AffectsRender<ConcreteSectionView>(DetailProperty, CutProperty, ColumnProperty);

    /// <summary>Barras da viga cortadas nesta seção (ConcreteMemberDesigner.CutBars), no lugar em que vão para o Revit.</summary>
    public IReadOnlyList<BeamCutBar>? Cut { get => GetValue(CutProperty); set => SetValue(CutProperty, value); }

    public ConcreteBeamDetail? Detail { get => GetValue(DetailProperty); set => SetValue(DetailProperty, value); }

    public (double B, double H, double Cover, int Count, double Diameter, bool Circle, IReadOnlyList<(double Y, double Z)> Positions)? Column { get => GetValue(ColumnProperty); set => SetValue(ColumnProperty, value); }

    public override void Render(DrawingContext context)
    {
        var (b, h, cover, stirrup) = Detail is { } d ? (d.Width, d.Height, d.Cover, d.Stirrups.Diameter)
            : Column is { } c ? (c.B, c.H, c.Cover, 0.005) : (0, 0, 0, 0);
        if (!(b > 0 && h > 0))
            return;
        // Na viga, a cota de h fica à esquerda e as chamadas das barras à direita.
        var (left, right) = Detail is null ? (30, 30) : (32, 86);
        var scale = Math.Min((Bounds.Width - left - right) / b, (Bounds.Height - 40) / h);
        var origin = new Point(left + (Bounds.Width - left - right - b * scale) / 2, (Bounds.Height - h * scale) / 2);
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
        if (Detail is not null)
        {
            foreach (var k in Cut ?? [])
                context.DrawEllipse(bar, null, P(k.Y, k.Z), Math.Max(2, k.Diameter / 2 * scale), Math.Max(2, k.Diameter / 2 * scale));
            // Uma chamada por altura, com a quantidade de cada posição: "2 N1". Alturas a menos de 1,5 cm são a mesma linha.
            var rows = new List<List<BeamCutBar>>();
            foreach (var k in (Cut ?? []).OrderByDescending(k => k.Z))
                if (rows is [.., var last] && last[0].Z - k.Z < 0.015)
                    last.Add(k);
                else
                    rows.Add([k]);
            var free = double.NegativeInfinity;
            foreach (var row in rows)
            {
                var y = Math.Max(free, P(0, row.Average(k => k.Z)).Y - 7);
                Text(context, string.Join(" + ", row.GroupBy(k => k.Mark).Select(g => $"{g.Count()} {g.Key}")), new Point(origin.X + b * scale + 5, y), bar, 10);
                free = y + 12;
            }
        }
        else if (Column is { } col)
        {
            foreach (var (y, z) in col.Positions)
                context.DrawEllipse(bar, null, P(y, z), Math.Max(2, col.Diameter / 2 * scale), Math.Max(2, col.Diameter / 2 * scale));
        }

        var text = Brushes.Gray;
        Text(context, $"{b * 100:0.#}", new Point(origin.X + b * scale / 2 - 10, origin.Y + h * scale + 4), text);
        Text(context, $"{h * 100:0.#}", new Point(Detail is null ? origin.X + b * scale + 6 : origin.X - 22, origin.Y + h * scale / 2 - 8), text);
    }

    internal static void Text(DrawingContext context, string s, Point at, IBrush brush, double size = 12) =>
        context.DrawText(new FormattedText(s, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, size, brush), at);
}

/// <summary>
/// Elevação da viga inteira no padrão de detalhamento usual (como o Eberick): barras de cima desenhadas acima da viga e as de
/// baixo abaixo, cada uma uma vez só, com a chamada "quantidade posição φ C=comprimento" e o trecho reto em cm; os vãos com os
/// apoios, a cota e b × h; as faixas de estribo cotadas ("n Nk c/s"); as laterais e os grampos; os estribos desdobrados com as
/// medidas de fora; e a envoltória de momentos (positivo para baixo) para conferir a cobertura. O vão escolhido sai realçado.
/// </summary>
public sealed class ConcreteElevationView : Control
{
    public static readonly StyledProperty<BeamRun?> RunProperty = AvaloniaProperty.Register<ConcreteElevationView, BeamRun?>(nameof(Run));

    public static readonly StyledProperty<int> SelectedProperty = AvaloniaProperty.Register<ConcreteElevationView, int>(nameof(Selected));

    static ConcreteElevationView()
    {
        AffectsRender<ConcreteElevationView>(RunProperty, SelectedProperty);
        AffectsMeasure<ConcreteElevationView>(RunProperty);
    }

    public BeamRun? Run { get => GetValue(RunProperty); set => SetValue(RunProperty, value); }

    /// <summary>Peça do modelo escolhida na lista, um dos vãos.</summary>
    public int Selected { get => GetValue(SelectedProperty); set => SetValue(SelectedProperty, value); }

    private const double Row = 30, BeamHeight = 36, Envelope = 110, Shape = 100;
    internal const double Left = 40, StirrupWidth = 110;

    /// <summary>Trecho em x que cabe no quadro, o mesmo da elevação e do gráfico de As: a viga, os apoios e as pontas das barras.</summary>
    public static (double From, double To) Range(BeamRun run) =>
        (run.Bars.Select(b => b.Bar.Start).Concat(run.Supports.Select(s => s.From)).Min(), run.Bars.Select(b => b.Bar.End).Concat(run.Supports.Select(s => s.To)).Max());

    /// <summary>Chamada da barra: "2 N1 φ16.0 C=721 (1c)" (comprimento desenvolvido em cm; camadas nas de cima e de baixo; "(U)" no grampo).</summary>
    public static string Callout(BeamRunBar b) =>
        FormattableString.Invariant($"{b.Bar.Quantity} {b.Bar.Mark} φ{b.Bar.Diameter * 1000:0.0} C={Math.Round(b.Bar.Length * 100):0}")
        + (b.Loop ? " (U)" : b.Layers.Count > 0 ? $" ({string.Join("/", b.Layers.Select(x => x + "c"))})" : "");

    /// <summary>Faixa de estribos: "32 N3 c/16"; com estribo de dentro, "32 N3 + 32 N4 c/16".</summary>
    public static string Callout(BeamRunStirrups z) =>
        string.Join(" + ", z.Sets.GroupBy(s => s.Mark).Select(g => $"{g.Sum(s => s.Count)} {g.Key}")) + (z.Sets[0].Count > 1 ? FormattableString.Invariant($" c/{z.Spacing * 100:0.#}") : "");

    /// <summary>Estribo desdobrado: "32 N3 φ5.0 C=127".</summary>
    public static string Callout(BeamStirrupShape s) => FormattableString.Invariant($"{s.Count} {s.Mark} φ{s.Diameter * 1000:0.0} C={Math.Round(s.Length * 100):0}");

    private static double WidthOf(string text, double size) =>
        new FormattedText(text, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, size, Brushes.Gray).Width;

    // Linha de cada item, na ordem dada: a primeira em que o trecho dele não encosta em outro.
    private static List<(T Item, int Row)> Rows<T>(IEnumerable<T> items, Func<T, (double From, double To)> extent)
    {
        var rows = new List<List<(double From, double To)>>();
        var list = new List<(T, int)>();
        foreach (var item in items)
        {
            var (from, to) = extent(item);
            var at = rows.FindIndex(r => r.All(o => o.To <= from || o.From >= to));
            if (at < 0)
            {
                at = rows.Count;
                rows.Add([]);
            }

            rows[at].Add((from, to));
            list.Add((item, at));
        }

        return list;
    }

    private sealed record Dimension(double From, double To, string Text, bool Strong);

    private sealed record Plan(Func<double, double> X, List<(BeamRunBar Item, int Row)> Top, List<(BeamRunBar Item, int Row)> Bottom, List<(BeamRunBar Item, int Row)> Side,
        IReadOnlyList<List<(Dimension Item, int Row)>> Dimensions)
    {
        // A cota com o texto por cima e, nas linhas seguintes, os textos que não couberam ali.
        public static double Tall(List<(Dimension Item, int Row)> line) => 24 + (Lines(line) - 1) * 12;

        public double Height => 20 + (Lines(Top) + Lines(Bottom) + Lines(Side)) * Row + BeamHeight + 26 + Dimensions.Sum(Tall) + Envelope;
    }

    // As barras mais compridas primeiro; a barra e a chamada dela ocupam a linha.
    private Plan Arrange(BeamRun run, double width)
    {
        var (from, to) = Range(run);
        double X(double x) => Left + (x - from) / (to - from) * Math.Max(width, 100);
        (double, double) Text(double a, double b, string text) => ((X(a) + X(b) - WidthOf(text, 11)) / 2 - 4, (X(a) + X(b) + WidthOf(text, 11)) / 2 + 4);
        List<(BeamRunBar, int)> Bars(Func<BeamRunBar, bool> which) => Rows(run.Bars.Where(which).OrderByDescending(b => Math.Round(b.Bar.End - b.Bar.Start, 2)).ThenBy(b => b.Bar.Start),
            b => Text(b.Bar.Start, b.Bar.End, Callout(b)) is var (a, z) ? (Math.Min(a, X(b.Bar.Start) - 6), Math.Max(z, X(b.Bar.End) + 6)) : default);
        List<(Dimension, int)> Line(IEnumerable<Dimension> items) => Rows(items.OrderBy(d => d.From), d => Text(d.From, d.To, d.Text));
        var stirrups = run.Stirrups.ToLookup(z => z.Lap, z => new Dimension(z.From, z.To, (z.Lap ? "+ " : "") + Callout(z), false));
        return new Plan(X, Bars(b => !b.Side && !b.Bar.Bottom), Bars(b => !b.Side && b.Bar.Bottom), Bars(b => b.Side),
        [
            Line(run.Spans.Select(s => new Dimension(s.From, s.To, FormattableString.Invariant($"{(s.To - s.From) * 100:0} · {s.Detail.Width * 100:0} × {s.Detail.Height * 100:0}"), s.Member == Selected))),
            Line(stirrups[false]), .. stirrups[true].Any() ? [Line(stirrups[true])] : Array.Empty<List<(Dimension, int)>>(),
        ]);
    }

    private static int Lines<T>(List<(T Item, int Row)> rows) => rows.Count == 0 ? 0 : rows.Max(r => r.Row) + 1;

    private static double WidthFor(double total) => total - Left - 14 - StirrupWidth;

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Run is not { } run)
            return default;
        return new Size(0, Math.Max(Arrange(run, WidthFor(double.IsFinite(availableSize.Width) ? availableSize.Width : 900)).Height, 20 + run.Shapes.Count * Shape));
    }

    public override void Render(DrawingContext context)
    {
        var width = WidthFor(Bounds.Width);
        if (Run is not { } run || width < 100)
            return;
        var plan = Arrange(run, width);
        var (X, top, bottom, side) = (plan.X, plan.Top, plan.Bottom, plan.Side);
        var pen = new Pen(Brushes.IndianRed, 1.8);
        var line = new Pen(Brushes.Gray, 0.8);
        var gray = Brushes.Gray;
        var red = Brushes.IndianRed;
        const double hook = 8;

        void Centered(string text, double x, double y, IBrush brush, double size) => ConcreteSectionView.Text(context, text, new Point(x - WidthOf(text, size) / 2, y), brush, size);

        // Barra desenhada fora da viga: chamada acima, trecho reto (cm) abaixo, ganchos para o lado da viga.
        void Bar(BeamRunBar b, double y, bool hooksDown)
        {
            var (x0, x1) = (X(b.Bar.Start), X(b.Bar.End));
            context.DrawLine(pen, new Point(x0, y), new Point(x1, y));
            var dy = hooksDown ? hook : -hook;
            if (b.Bar.HookStart) context.DrawLine(pen, new Point(x0, y), new Point(x0, y + dy));
            if (b.Bar.HookEnd) context.DrawLine(pen, new Point(x1, y), new Point(x1, y + dy));
            Centered(Callout(b), (x0 + x1) / 2, y - 16, red, 11);
            Centered(FormattableString.Invariant($"{Math.Round((b.Bar.End - b.Bar.Start) * 100):0}"), (x0 + x1) / 2, y + 1, gray, 10);
        }

        // A primeira linha de cada face fica junto à viga.
        foreach (var (b, row) in top)
            Bar(b, 32 + (Lines(top) - 1 - row) * Row, hooksDown: true);
        var beamTop = 24.0 + Lines(top) * Row;

        // Vãos, apoios (da face de fora à de dentro, ou um traço no nó sem pilar) e as barras dentro deles.
        foreach (var s in run.Spans)
            context.DrawRectangle(new SolidColorBrush(s.Member == Selected && run.Spans.Count > 1 ? Color.FromArgb(70, 70, 130, 180) : Color.FromArgb(40, 160, 160, 160)), new Pen(Brushes.Gray, 1.2),
                new Rect(X(s.From), beamTop, X(s.To) - X(s.From), BeamHeight));
        foreach (var (s, o) in run.Spans.SelectMany(s => s.Openings.Select(o => (s, o))))
        {
            double Y(double z) => beamTop + BeamHeight * (1 - z / s.Detail.Height);
            var hole = new Rect(new Point(X(o.From), Y(o.High)), new Point(X(o.To), Y(o.Low)));
            if (o.Round)
                context.DrawEllipse(null, new Pen(Brushes.Gray, 1.2), hole);
            else
                context.DrawRectangle(null, new Pen(Brushes.Gray, 1.2), hole);
        }

        foreach (var (from, to, wide) in run.Supports)
            if (wide)
                context.DrawRectangle(new SolidColorBrush(Color.FromArgb(70, 160, 160, 160)), new Pen(Brushes.Gray, 1.2), new Rect(X(from), beamTop - 5, X(to) - X(from), BeamHeight + 10));
            else
                context.DrawLine(new Pen(Brushes.Gray, 3), new Point(X(from), beamTop + BeamHeight), new Point(X(from), beamTop + BeamHeight + 8));
        var inside = new Pen(Brushes.IndianRed, 1.2);
        foreach (var (b, _) in top.Concat(bottom))
            foreach (var layer in b.Layers)
            {
                var y1 = b.Bar.Bottom ? beamTop + BeamHeight - 1 - layer * 3.5 : beamTop + 1 + layer * 3.5;
                context.DrawLine(inside, new Point(X(b.Bar.Start), y1), new Point(X(b.Bar.End), y1));
            }

        // Cota de cada vão com b × h e as faixas de estribo cotadas; o texto que encosta no vizinho desce para baixo da cota.
        var y = beamTop + BeamHeight + 26;
        foreach (var dimensions in plan.Dimensions)
        {
            foreach (var (d, row) in dimensions)
            {
                foreach (var x in new[] { X(d.From), X(d.To) })
                    context.DrawLine(line, new Point(x, y - 4), new Point(x, y + 4));
                context.DrawLine(line, new Point(X(d.From), y), new Point(X(d.To), y));
                Centered(d.Text, X((d.From + d.To) / 2), row == 0 ? y - 15 : y + 1 + (row - 1) * 12, d.Strong ? Brushes.SteelBlue : gray, 11);
            }

            y += Plan.Tall(dimensions);
        }

        y -= 6;
        foreach (var (b, row) in bottom)
            Bar(b, y + 16 + row * Row, hooksDown: false);
        y += Lines(bottom) * Row;
        foreach (var (b, row) in side)
            Bar(b, y + 16 + row * Row, hooksDown: false);
        y += Lines(side) * Row;

        // Estribos desdobrados, um por posição: medidas de fora (cm) e a chamada.
        var sx = Bounds.Width - StirrupWidth + 14;
        foreach (var (s, i) in run.Shapes.Select((s, i) => (s, i)))
        {
            var sy = 14 + i * Shape;
            var k = s is { Width: > 0, Height: > 0 } ? Math.Min(60 / s.Height, 50 / s.Width) : 0;
            context.DrawRectangle(null, new Pen(Brushes.SteelBlue, 1.6), new Rect(sx, sy, s.Width * k, s.Height * k));
            ConcreteSectionView.Text(context, FormattableString.Invariant($"{s.Height * 100:0}"), new Point(sx + s.Width * k + 4, sy + s.Height * k / 2 - 7), gray, 10);
            Centered(FormattableString.Invariant($"{s.Width * 100:0}"), sx + s.Width * k / 2, sy + 1 + s.Height * k, gray, 10);
            ConcreteSectionView.Text(context, Callout(s), new Point(sx - 10, sy + 13 + s.Height * k), Brushes.SteelBlue, 10);
        }

        // Envoltória de momentos abaixo de tudo (kN·m em escala própria).
        var baseY = y + 8 + Envelope / 2;
        var mMax = Math.Max(run.Spans.SelectMany(s => s.Detail.Envelope).Max(p => Math.Max(p.MPositive, -p.MNegative)), 1e-9);
        var mScale = (Envelope / 2 - 6) / mMax;
        context.DrawLine(line, new Point(X(run.Spans[0].From), baseY), new Point(X(run.Spans[^1].To), baseY));
        var positive = new Pen(Brushes.SteelBlue, 1.6);
        var negative = new Pen(Brushes.DarkOrange, 1.6);
        foreach (var (p, q) in run.Spans.SelectMany(s => s.Detail.Envelope.Zip(s.Detail.Envelope.Skip(1))))
        {
            context.DrawLine(positive, new Point(X(p.X), baseY + p.MPositive * mScale), new Point(X(q.X), baseY + q.MPositive * mScale));
            if (p.MNegative < 0 || q.MNegative < 0)
                context.DrawLine(negative, new Point(X(p.X), baseY + p.MNegative * mScale), new Point(X(q.X), baseY + q.MNegative * mScale));
        }
    }
}
