using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using Reacao.App.Localization;
using Reacao.Codes.Concrete;
using Reacao.Core.Model;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;

namespace Reacao.App.Modules.Concreto;

/// <summary>O que a planta das lajes mostra, na ordem das abas do desenho.</summary>
public enum SlabPlanLayer { Joists, Bottom, Top, Topping }

/// <summary>
/// Pavimento em planta: vigas, pilares, lajes com as vigotas e o sentido, e as barras no lugar em que vão, com uma de cada conjunto
/// em destaque, a chamada "9 N1 φ5.0 c/42 C=386" (cm) e a linha da faixa em que se repete.
/// </summary>
public sealed class SlabPlanView : Control
{
    public static readonly StyledProperty<SlabFloor?> FloorProperty = AvaloniaProperty.Register<SlabPlanView, SlabFloor?>(nameof(Floor));

    public static readonly StyledProperty<int> SelectedProperty = AvaloniaProperty.Register<SlabPlanView, int>(nameof(Selected), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<int> LayerProperty = AvaloniaProperty.Register<SlabPlanView, int>(nameof(Layer));

    public static readonly StyledProperty<bool> NearProperty = AvaloniaProperty.Register<SlabPlanView, bool>(nameof(Near));

    static SlabPlanView()
    {
        AffectsRender<SlabPlanView>(FloorProperty, SelectedProperty, LayerProperty, NearProperty);
        ClipToBoundsProperty.OverrideDefaultValue<SlabPlanView>(true);
    }

    public SlabFloor? Floor { get => GetValue(FloorProperty); set => SetValue(FloorProperty, value); }

    public int Selected { get => GetValue(SelectedProperty); set => SetValue(SelectedProperty, value); }

    public int Layer { get => GetValue(LayerProperty); set => SetValue(LayerProperty, value); }

    public bool Near { get => GetValue(NearProperty); set => SetValue(NearProperty, value); }

    // Aproximação e deslocamento do mouse por cima do enquadramento automático.
    private double _zoom = 1;
    private Vector _pan;
    private Point? _press;
    private bool _dragged;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == NearProperty || change.Property == FloorProperty || change.Property == SelectedProperty && Near)
            (_zoom, _pan) = (1, default);
    }

    /// <summary>Chamada do conjunto: "9 N1 φ5.0 c/42 C=386" (cm); "2×9" com duas barras juntas por vigota.</summary>
    public static string Callout(RebarPlacement b, int together = 1)
    {
        var length = b.Points.Zip(b.Points.Skip(1), (p, q) => (q - p).Length).Sum();
        var count = together > 1 ? $"{together}×{b.Count}" : $"{b.Count}";
        return FormattableString.Invariant($"{count} {b.Mark} φ{b.Diameter * 1000:0.0}{(b.Count > 1 ? FormattableString.Invariant($" c/{b.Spacing * 100:0.#}") : "")} C={Math.Round(length * 100):0}");
    }

    /// <summary>Barras da laje na camada (na das vigotas, as das nervuras de travamento), com quantos conjuntos iguais correm lado a lado (as duas barras de uma vigota).</summary>
    public static IReadOnlyList<(RebarPlacement Bar, int Together)> BarsOf(FloorSlab slab, SlabPlanLayer layer)
    {
        var list = new List<(RebarPlacement Bar, int Together)>();
        foreach (var bar in slab.Bars.Where(b => b.Kind == RebarKind.Longitudinal && (slab.IsCrossRib(b) ? SlabPlanLayer.Joists : slab.IsTopping(b) ? SlabPlanLayer.Topping : slab.IsTop(b) ? SlabPlanLayer.Top : SlabPlanLayer.Bottom) == layer))
        {
            var twin = list.FindIndex(x => x.Bar.Mark == bar.Mark && x.Bar.Count == bar.Count && (bar.Count > 1 || slab.IsCrossRib(bar)) && x.Bar.Points.Count == bar.Points.Count
                && (bar.Points[0] - x.Bar.Points[0]).Length < 0.75 * bar.Spacing && Math.Abs(bar.Spacing - x.Bar.Spacing) < 1e-6);
            if (twin >= 0)
                list[twin] = (list[twin].Bar, list[twin].Together + 1);
            else
                list.Add((bar, 1));
        }

        return list;
    }

    private (double Scale, Point Origin) Fit(SlabFloor floor)
    {
        var near = Near ? floor.Slabs.Where(s => s.Id == Selected).ToList() : [];
        var points = (near.Count > 0 ? near : floor.Slabs).SelectMany(s => s.Plate.Outline).ToList();
        var (x0, x1, y0, y1) = (points.Min(p => p.X), points.Max(p => p.X), points.Min(p => p.Y), points.Max(p => p.Y));
        const double Edge = 34;
        var scale = Math.Max(1, Math.Min((Bounds.Width - 2 * Edge) / Math.Max(x1 - x0, 0.1), (Bounds.Height - 2 * Edge) / Math.Max(y1 - y0, 0.1))) * _zoom;
        return (scale, new Point(Bounds.Width / 2 - (x0 + x1) / 2 * scale, Bounds.Height / 2 + (y0 + y1) / 2 * scale) + _pan);
    }

    /// <summary>Laje embaixo do ponto da tela; 0 fora delas.</summary>
    public int SlabAt(Point at)
    {
        if (Floor is not { Slabs.Count: > 0 } floor)
            return 0;
        var (scale, origin) = Fit(floor);
        var (x, y) = ((at.X - origin.X) / scale, (origin.Y - at.Y) / scale);
        return floor.Slabs.FirstOrDefault(s =>
        {
            var (inside, o) = (false, s.Plate.Outline);
            for (int i = 0, j = o.Count - 1; i < o.Count; j = i++)
                if (o[i].Y > y != o[j].Y > y && x < (o[j].X - o[i].X) * (y - o[i].Y) / (o[j].Y - o[i].Y) + o[i].X)
                    inside = !inside;
            return inside;
        })?.Id ?? 0;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var zoom = Math.Clamp(_zoom * Math.Pow(1.2, e.Delta.Y), 0.5, 40);
        // O ponto embaixo do mouse fica parado.
        var from = e.GetPosition(this) - new Point(Bounds.Width / 2, Bounds.Height / 2);
        _pan = from - (from - _pan) * (zoom / _zoom);
        _zoom = zoom;
        e.Handled = true;
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        (_press, _dragged) = (e.GetPosition(this), false);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_press is not { } from)
            return;
        var step = e.GetPosition(this) - from;
        if (!_dragged && Math.Abs(step.X) + Math.Abs(step.Y) < 5)
            return;
        (_dragged, _press, _pan) = (true, e.GetPosition(this), _pan + step);
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_press is { } at && !_dragged && SlabAt(at) is > 0 and var id)
            Selected = id;
        _press = null;
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size)); // para o clique e a roda valerem no fundo
        if (Floor is not { Slabs.Count: > 0 } floor || Bounds.Width < 80 || Bounds.Height < 80)
            return;
        IBrush Theme(string key, IBrush fallback) => this.TryFindResource(key, ActualThemeVariant, out var r) && r is IBrush b ? b : fallback;
        var (scale, origin) = Fit(floor);
        Point P(double x, double y) => new(origin.X + x * scale, origin.Y - y * scale);
        Point At(Vector3 v) => P(v.X, v.Y);
        Point Of(Vec3 v) => P(v.X, v.Y);
        Geometry Shape(IEnumerable<Point> points)
        {
            var g = new StreamGeometry();
            using var c = g.Open();
            var first = true;
            foreach (var p in points)
            {
                if (first)
                    c.BeginFigure(p, true);
                else
                    c.LineTo(p);
                first = false;
            }

            c.EndFigure(true);
            return g;
        }

        var layer = (SlabPlanLayer)Math.Clamp(Layer, 0, 3);
        var ink = Theme("R.Text", Brushes.Gray);
        var soft = Theme("R.Text2", Brushes.Gray);
        var selected = floor.Slabs.FirstOrDefault(s => s.Id == Selected);

        // Lajes, aberturas e vigotas; na armadura elas ficam apagadas embaixo das barras.
        foreach (var slab in floor.Slabs)
        {
            context.DrawGeometry(new SolidColorBrush(Color.FromArgb((byte)(slab == selected ? 60 : 22), 90, 150, 220)), null, Shape(slab.Plate.Outline.Select(At)));
            var alpha = (byte)(layer == SlabPlanLayer.Joists ? 150 : 45);
            var rib = new SolidColorBrush(Color.FromArgb((byte)(alpha * 0.6), 90, 150, 220));
            var side = new Pen(new SolidColorBrush(Color.FromArgb(alpha, 120, 175, 235)), 1);
            foreach (var r in slab.Drawing?.Ribs ?? [])
            {
                var half = Vec3.Cross(r.Up, (r.B - r.A).Normalized()) * (r.BottomWidth / 2);
                context.DrawGeometry(rib, side, Shape([Of(r.A - half), Of(r.B - half), Of(r.B + half), Of(r.A + half)]));
                if (layer == SlabPlanLayer.Joists && slab.Plate.System?.Type == SlabType.Lattice && r.BottomWidth * scale >= 5)
                    Zigzag(context, new Pen(side.Brush, 0.8), Of(r.A), Of(r.B), r.BottomWidth * scale * 0.3);
            }

            foreach (var (outline, _) in slab.Drawing?.Blocks ?? [])
                context.DrawGeometry(rib, side, Shape(outline.Select(Of)));
            foreach (var hole in slab.Plate.Openings ?? [])
                context.DrawGeometry(Theme("R.Bg1", Brushes.Black), new Pen(soft, 1), Shape(hole.Select(At)));
        }

        foreach (var beam in floor.Beams)
            context.DrawGeometry(new SolidColorBrush(Color.FromArgb(70, 160, 160, 160)), new Pen(soft, 0.8), Shape(beam.Select(At)));
        foreach (var column in floor.Columns)
            context.DrawGeometry(soft, null, Shape(column.Select(At)));
        if (selected is not null)
            context.DrawGeometry(null, new Pen(Theme("R.Accent", Brushes.IndianRed), 2), Shape(selected.Plate.Outline.Select(At)));

        var paper = new SolidColorBrush((Theme("R.Bg1", Brushes.Black) as ISolidColorBrush)?.Color ?? Colors.Black, 0.72);

        // Textos já postos, para uma chamada não cair em cima da outra.
        var taken = new List<Rect>();
        bool Free(Rect r) => !taken.Any(t => t.Intersects(r));
        FormattedText Text(string s, double size, IBrush brush, FontWeight weight = FontWeight.Normal) =>
            new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default, weight: weight), size, brush);

        // Nome, tipo e sentido no meio de cada laje.
        foreach (var slab in floor.Slabs)
        {
            var o = slab.Plate.Outline;
            var center = P((o.Min(p => p.X) + o.Max(p => p.X)) / 2, (o.Min(p => p.Y) + o.Max(p => p.Y)) / 2);
            // Com nervura de travamento no meio do vão, o nome vai para entre duas delas.
            if (layer == SlabPlanLayer.Joists && slab.Bars.FirstOrDefault(slab.IsCrossRib) is { } cross && cross.Count % 2 == 1)
                center += new Vector(cross.Direction.X, -cross.Direction.Y) * (cross.Spacing / 2 * scale);
            var (width, height) = ((o.Max(p => p.X) - o.Min(p => p.X)) * scale, (o.Max(p => p.Y) - o.Min(p => p.Y)) * scale);
            var name = Text($"L{slab.Id}", 14, ink, FontWeight.SemiBold);
            var note = Text(TypeOf(slab), 11, ink);
            var full = layer == SlabPlanLayer.Joists && note.Width < width - 8 && height > 74;
            var box = new Rect(center.X - Math.Max(name.Width, full ? note.Width : 0) / 2 - 3, center.Y - 34, Math.Max(name.Width, full ? note.Width : 0) + 6, full ? 66 : 50);
            context.FillRectangle(paper, box, 3);
            context.DrawText(name, new Point(center.X - name.Width / 2, center.Y - 34));
            if (full)
                context.DrawText(note, new Point(center.X - note.Width / 2, center.Y + 16));
            var green = new Pen(Brushes.MediumSeaGreen, 1.8);
            foreach (var d in slab.Drawing?.Directions ?? [])
                Arrow(context, green, center, new Vector(d.X, -d.Y) * Math.Min(14, Math.Min(width, height) / 3));
            taken.Add(box);
        }

        // Barras: todas finas no lugar; da laje escolhida primeiro, uma de cada conjunto em destaque, com a chamada e a faixa.
        var color = layer switch { SlabPlanLayer.Bottom => Color.FromRgb(230, 95, 95), SlabPlanLayer.Top => Color.FromRgb(240, 165, 60), _ => Color.FromRgb(110, 175, 225) };
        var strong = new SolidColorBrush(color);
        foreach (var slab in floor.Slabs.OrderByDescending(s => s == selected))
        {
            var mine = slab == selected;
            var thin = new Pen(new SolidColorBrush(color, (layer == SlabPlanLayer.Bottom ? 0.8 : 0.5) * (mine ? 1 : 0.6)), 1);
            var bold = new Pen(new SolidColorBrush(color, mine ? 1 : 0.7), mine ? 2.2 : 1.4);
            var bars = BarsOf(slab, layer);
            foreach (var (bar, _) in bars)
                for (var i = 0; i < Math.Min(bar.Count, 500); i++)
                    Path(bar, i, thin, ends: false);

            foreach (var (bar, together) in bars)
            {
                var (a, b) = Longest(bar);
                var text = Text(Callout(bar, together), mine ? 12 : 10.5, strong);
                Vector span = At(b) - At(a);
                // Fora da laje escolhida, só as chamadas que cabem na barra.
                if (span.Length < (mine ? 4 : text.Width))
                    continue;
                var angle = Math.Atan2(span.Y, span.X);
                if (angle is > Math.PI / 2 - 1e-6 or < -Math.PI / 2 - 1e-6) // texto de lado se lê de baixo para cima
                    angle += angle > 0 ? -Math.PI : Math.PI;
                var place = Places(bar, text, angle).Cast<(int Index, Point Center, Rect Box)?>().FirstOrDefault(p => Free(p!.Value.Box));
                if (place is null && !mine)
                    continue;
                var (index, middle, box) = place ?? Places(bar, text, angle).First();
                taken.Add(box);
                Path(bar, index, bold, ends: true);
                using (context.PushTransform(Matrix.CreateRotation(angle) * Matrix.CreateTranslation(middle.X, middle.Y)))
                {
                    context.FillRectangle(paper, new Rect(-text.Width / 2 - 2, -text.Height - 1, text.Width + 4, text.Height - 1));
                    context.DrawText(text, new Point(-text.Width / 2, -text.Height - 1));
                }

                if (mine && bar.Count > 1)
                    Range(bar, index, a, b);
            }
        }

        // Laje escolhida sem barra na camada: dizer, em vez de deixar em branco.
        if (selected is not null && layer != SlabPlanLayer.Joists && BarsOf(selected, layer).Count == 0)
        {
            var o = selected.Plate.Outline;
            // O negativo comum sai na lista de uma das duas lajes: dizer em qual.
            var shared = layer == SlabPlanLayer.Top ? floor.Slabs.Where(s => s != selected && BarsOf(s, layer).Any(b => b.Bar.Points.Any(p =>
                Within(p, o) || Within(p + b.Bar.Direction * ((b.Bar.Count - 1) * b.Bar.Spacing), o)))).Select(s => $"L{s.Id}").ToList() : [];
            var none = Text(shared.Count > 0 ? Localizer.Instance.Format("slabPlan.sharedTop", string.Join(", ", shared)) : Localizer.Instance[selected.Bars.Count == 0 ? "slabPlan.noBars" : layer switch { SlabPlanLayer.Top => "slabPlan.noTop", SlabPlanLayer.Topping => "slabPlan.noTopping", _ => "slabPlan.noBottom" }], 12, strong);
            context.DrawText(none, P((o.Min(p => p.X) + o.Max(p => p.X)) / 2, (o.Min(p => p.Y) + o.Max(p => p.Y)) / 2) + new Vector(-none.Width / 2, 14));
        }

        static bool Within(Vector3 p, IReadOnlyList<Vector3> o) => p.X > o.Min(v => v.X) + 0.05 && p.X < o.Max(v => v.X) - 0.05 && p.Y > o.Min(v => v.Y) + 0.05 && p.Y < o.Max(v => v.Y) - 0.05;

        Vector3 Shift(RebarPlacement bar, int i) => bar.Direction * (i * bar.Spacing);

        (Vector3 A, Vector3 B) Longest(RebarPlacement bar) => bar.Points.Zip(bar.Points.Skip(1)).MaxBy(s => double.Hypot(s.Second.X - s.First.X, s.Second.Y - s.First.Y));

        void Path(RebarPlacement bar, int i, IPen pen, bool ends)
        {
            for (var k = 0; k + 1 < bar.Points.Count; k++)
                context.DrawLine(pen, At(bar.Points[k] + Shift(bar, i)), At(bar.Points[k + 1] + Shift(bar, i)));
            if (!ends)
                return;
            // Dobra na espessura não aparece em planta: um traço de lado na ponta.
            var (a, b) = Longest(bar);
            Vector along = At(b) - At(a);
            var side = new Vector(-along.Y, along.X) / Math.Max(along.Length, 1e-6) * 7;
            if (bar.Points[0] != a)
                context.DrawLine(pen, At(a + Shift(bar, i)), At(a + Shift(bar, i)) + side);
            if (bar.Points[^1] != b)
                context.DrawLine(pen, At(b + Shift(bar, i)), At(b + Shift(bar, i)) + side);
        }

        // Lugares da chamada, do meio do conjunto para as pontas; a caixa é a do texto girado, por cima da barra.
        IEnumerable<(int Index, Point Center, Rect Box)> Places(RebarPlacement bar, FormattedText text, double angle)
        {
            var (a, b) = Longest(bar);
            foreach (var across in new[] { 0.35, 0.65, 0.5, 0.2, 0.8, 0.08, 0.92 })
                foreach (var along in new[] { 0.5, 0.35, 0.65, 0.25, 0.75 })
                {
                    var i = (int)Math.Round((bar.Count - 1) * across);
                    var middle = At(a + (b - a) * along + Shift(bar, i));
                    var up = new Vector(Math.Sin(angle), -Math.Cos(angle)) * (text.Height / 2 + 1);
                    var (cos, sin) = (Math.Abs(Math.Cos(angle)), Math.Abs(Math.Sin(angle)));
                    var size = new Size(text.Width * cos + text.Height * sin, text.Width * sin + text.Height * cos);
                    yield return (i, middle, new Rect(middle + up - new Vector(size.Width / 2, size.Height / 2), size));
                }
        }

        // Faixa em que a barra se repete: linha fina de ponta a ponta, com a bolinha na barra em destaque.
        void Range(RebarPlacement bar, int index, Vector3 a, Vector3 b)
        {
            var at = a + (b - a) * 0.12;
            var pen = new Pen(soft, 0.9);
            var (p, q) = (At(at + Shift(bar, 0)), At(at + Shift(bar, bar.Count - 1)));
            context.DrawLine(pen, p, q);
            foreach (var end in new[] { p, q })
                context.DrawLine(pen, end + new Vector(-4, 4), end + new Vector(4, -4));
            context.DrawEllipse(strong, null, At(at + Shift(bar, index)), 3.2, 3.2);
        }
    }

    // "treliçada TB 12M c/42 h=12+4" (cm), ou só o tipo e a altura.
    private static string TypeOf(FloorSlab slab)
    {
        var s = slab.Plate.System;
        var name = Localizer.Instance["slab.type." + (s?.Type ?? SlabType.Solid)];
        var c = CultureInfo.CurrentCulture;
        string Cm(double v) => (v * 100).ToString("0.#", c);
        return s is { RibSpacing: { } step, TotalHeight: { } h, Topping: { } top }
            ? string.Join(' ', new[] { name, s.Type == SlabType.Lattice ? s.Product : null, $"c/{Cm(step)}", $"h={Cm(h - top)}+{Cm(top)}" }.Where(t => !string.IsNullOrEmpty(t)))
            : s is { Type: SlabType.PrecastPlank, Topping: { } capa } ? $"{name} {s.Product} h={Cm(slab.Plate.PlankThickness)}+{Cm(capa)}"
            : $"{name} h={Cm(slab.Plate.Thickness)}";
    }

    private static void Arrow(DrawingContext context, IPen pen, Point center, Vector half)
    {
        context.DrawLine(pen, center - half, center + half);
        var (u, n) = (half / Math.Max(half.Length, 1e-6) * 5, new Vector(-half.Y, half.X) / Math.Max(half.Length, 1e-6) * 3.5);
        foreach (var side in new[] { 1, -1 })
        {
            context.DrawLine(pen, center + half * side, center + half * side - u * side + n);
            context.DrawLine(pen, center + half * side, center + half * side - u * side - n);
        }
    }

    // Diagonais da treliça da vigota.
    private static void Zigzag(DrawingContext context, IPen pen, Point a, Point b, double half)
    {
        Vector span = b - a;
        var n = Math.Clamp((int)(span.Length / (4 * half)), 1, 200);
        var side = new Vector(-span.Y, span.X) / Math.Max(span.Length, 1e-6) * half;
        var last = a - side;
        for (var i = 1; i <= n; i++)
        {
            var next = a + span * ((double)i / n) + side * (i % 2 == 0 ? -1 : 1);
            context.DrawLine(pen, last, next);
            last = next;
        }
    }
}
