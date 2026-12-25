using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Reacao.App.ViewModels.Panes;

namespace Reacao.App.Views.Controls;

/// <summary>Esboço em elevação do pórtico do gerador: pilares, vigas, apoios da base e as cotas dos vãos e das alturas.</summary>
public sealed class FrameSketch : Control
{
    public static readonly StyledProperty<GeneratorsViewModel?> ModelProperty = AvaloniaProperty.Register<FrameSketch, GeneratorsViewModel?>(nameof(Model));

    static FrameSketch() => AffectsRender<FrameSketch>(ModelProperty);

    public GeneratorsViewModel? Model
    {
        get => GetValue(ModelProperty);
        set => SetValue(ModelProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != ModelProperty)
            return;
        if (change.OldValue is GeneratorsViewModel o)
            o.PropertyChanged -= Changed;
        if (change.NewValue is GeneratorsViewModel n)
            n.PropertyChanged += Changed;
    }

    private void Changed(object? s, PropertyChangedEventArgs e) => InvalidateVisual();

    private Color Res(string key, Color fallback) =>
        this.TryFindResource(key, ActualThemeVariant, out var v) ? v switch { Color c => c, ISolidColorBrush b => b.Color, _ => fallback } : fallback;

    public override void Render(DrawingContext ctx)
    {
        if (Model is not { } m || m.Lines.Count == 0)
            return;
        var (spans, heights) = (m.Spans, m.Heights);
        double total = spans.Sum(), tall = Math.Max(heights.Sum(), m.Lines.Max(l => Math.Max(l.Start.Z, l.End.Z)) - m.Lines.Min(l => l.Start.Z));
        const double pad = 56;
        var k = Math.Min((Bounds.Width - 2 * pad) / total, (Bounds.Height - 2 * pad) / tall);
        if (k <= 0)
            return;
        var x0 = (Bounds.Width - total * k) / 2;
        var y0 = (Bounds.Height + tall * k) / 2;
        Point P(double x, double z) => new(x0 + x * k, y0 - z * k);

        var mute = Res("R.Mute", Colors.Gray);
        var col = new Pen(new SolidColorBrush(Res("R.Text", Colors.White)), 3);
        var beam = new Pen(new SolidColorBrush(Res("R.Accent", Color.FromRgb(0xE5, 0x48, 0x4D))), 3);
        var dim = new Pen(new SolidColorBrush(mute), 1);
        var face = new Typeface(FontFamily.Default);
        void Label(string s, Point at, bool vertical = false)
        {
            var ft = new FormattedText(s, m.L.Culture, FlowDirection.LeftToRight, face, 11.5, new SolidColorBrush(mute));
            var t = Matrix.CreateTranslation(-ft.Width / 2, -ft.Height / 2) * (vertical ? Matrix.CreateRotation(-Math.PI / 2) : Matrix.Identity)
                    * Matrix.CreateTranslation(at.X, at.Y);
            using (ctx.PushTransform(t))
                ctx.DrawText(ft, default);
        }

        // Elevação: abscissa ao longo do pórtico a partir da primeira linha.
        var alongY = m.SketchAlongY;
        var first = m.Lines[0].Start;
        // Torre: o primeiro canto não fica à esquerda; a abscissa parte do canto de menor X.
        var left = m.IsTower ? m.Lines.Min(l => Math.Min(l.Start.X, l.End.X)) : first.X;
        double A(Vec v) => alongY ? v.Y - first.Y : v.X - left;
        foreach (var l in m.Lines)
            ctx.DrawLine(l.IsColumn ? col : beam, P(A(new(l.Start.X, l.Start.Y)), l.Start.Z - first.Z), P(A(new(l.End.X, l.End.Y)), l.End.Z - first.Z));

        // Apoios: hachura (engaste) ou triângulo (rótula).
        var fixedBase = m.Support.Value is Reacao.Editor.Editing.SupportType.Fixed;
        var x = 0.0;
        for (var i = 0; i <= spans.Count; i++)
        {
            var b = P(x, 0);
            if (fixedBase)
            {
                ctx.DrawLine(dim, b + new Vector(-10, 0), b + new Vector(10, 0));
                for (var j = -10; j < 10; j += 5)
                    ctx.DrawLine(dim, b + new Vector(j, 0), b + new Vector(j - 5, 6));
            }
            else
            {
                var g = new StreamGeometry();
                using (var c = g.Open())
                {
                    c.BeginFigure(b, true);
                    c.LineTo(b + new Vector(-8, 12));
                    c.LineTo(b + new Vector(8, 12));
                    c.EndFigure(true);
                }

                ctx.DrawGeometry(null, dim, g);
            }

            if (i < spans.Count)
                x += spans[i];
        }

        void Dimension(Point a, Point b)
        {
            ctx.DrawLine(dim, a, b);
            ctx.DrawLine(dim, a + new Vector(-4, 4), a + new Vector(4, -4));
            ctx.DrawLine(dim, b + new Vector(-4, 4), b + new Vector(4, -4));
        }

        // Cotas: vãos embaixo, pavimentos à esquerda.
        x = 0;
        foreach (var s in spans)
        {
            Dimension(new Point(x0 + x * k, y0 + 30), new Point(x0 + (x + s) * k, y0 + 30));
            Label(s.ToString("0.##", m.L.Culture), new Point(x0 + (x + s / 2) * k, y0 + 20));
            x += s;
        }

        var z = 0.0;
        foreach (var h in heights)
        {
            Dimension(new Point(x0 - 30, y0 - z * k), new Point(x0 - 30, y0 - (z + h) * k));
            Label(h.ToString("0.##", m.L.Culture), new Point(x0 - 42, y0 - (z + h / 2) * k), vertical: true);
            z += h;
        }
    }

    private readonly record struct Vec(double X, double Y);
}
