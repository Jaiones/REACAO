using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Reacao.App.ViewModels.Panes;

namespace Reacao.App.Views.Controls;

/// <summary>Qual desenho da janela Tipo de barra.</summary>
public enum MemberSketchMode
{
    Buckling,
    Lateral,
    Deflection,
}

/// <summary>
/// Desenhos das abas da janela Tipo de barra (ADR 0034): a barra entre os nós e o que o campo configura. Flambagem: a
/// forma flambada em cada eixo pelo K. Flambagem lateral: os travamentos de cada mesa. Flecha: a barra deformada com o
/// limite. São esquemas para entender o dado, não resultados de cálculo.
/// </summary>
public sealed class MemberSketch : Control
{
    public static readonly StyledProperty<MemberSketchMode> ModeProperty = AvaloniaProperty.Register<MemberSketch, MemberSketchMode>(nameof(Mode));

    public static readonly StyledProperty<MemberSketchData?> DataProperty = AvaloniaProperty.Register<MemberSketch, MemberSketchData?>(nameof(Data));

    static MemberSketch() => AffectsRender<MemberSketch>(ModeProperty, DataProperty);

    public MemberSketchMode Mode
    {
        get => GetValue(ModeProperty);
        set => SetValue(ModeProperty, value);
    }

    public MemberSketchData? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    /// <summary>Forma flambada (amplitude unitária) no ponto x/L para o coeficiente K: meia onda em K·L.</summary>
    public static double BuckledShape(double xOverL, double k) => Math.Sin(Math.PI * xOverL / Math.Max(k, 0.05));

    public override void Render(DrawingContext ctx)
    {
        if (Data is not { } d || Bounds.Width < 60 || Bounds.Height < 40)
            return;
        IBrush Res(string key, IBrush fallback) => this.TryFindResource(key, ActualThemeVariant, out var r) && r is IBrush b ? b : fallback;
        var bar = new Pen(Res("R.Steel", Brushes.LightSlateGray), 5) { LineCap = PenLineCap.Round };
        var text = Res("R.Text2", Brushes.Gray);
        var node = Res("R.Text2", Brushes.Gray);
        var y = new SolidColorBrush(Color.FromRgb(0xD8, 0x5A, 0x30));
        var z = new SolidColorBrush(Color.FromRgb(0x7F, 0x77, 0xDD));
        var c = Reacao.App.Localization.Localizer.Instance.Culture;
        double w = Bounds.Width, h = Bounds.Height, x0 = 30, x1 = w - 30;

        void Bar(double yy)
        {
            ctx.DrawLine(bar, new Point(x0, yy), new Point(x1, yy));
            ctx.DrawEllipse(node, null, new Point(x0, yy), 5, 5);
            ctx.DrawEllipse(node, null, new Point(x1, yy), 5, 5);
        }

        void Curve(double baseY, double amp, Func<double, double> f, IBrush brush, bool dashed)
        {
            var g = new StreamGeometry();
            using (var s = g.Open())
            {
                s.BeginFigure(new Point(x0, baseY - amp * f(0)), false);
                for (var i = 1; i <= 60; i++)
                {
                    var t = i / 60.0;
                    s.LineTo(new Point(x0 + (x1 - x0) * t, baseY - amp * f(t)));
                }
            }

            ctx.DrawGeometry(null, new Pen(brush, 1.8, dashed ? new DashStyle([5, 3], 0) : null), g);
        }

        void Label(string s, Point at, IBrush brush) =>
            ctx.DrawText(new FormattedText(s, c, FlowDirection.LeftToRight, Typeface.Default, 12, brush), at);

        switch (Mode)
        {
            case MemberSketchMode.Buckling:
            {
                // Dois quadros: flambagem em torno de y (no plano xz) e em torno de z (no plano xy).
                foreach (var (k, row, brush, axis) in new[] { (d.Ky, 0, (IBrush)y, "y"), (d.Kz, 1, z, "z") })
                {
                    var baseY = h * (row == 0 ? 0.33 : 0.8);
                    Bar(baseY);
                    Curve(baseY, h * 0.13, t => BuckledShape(t, k), brush, true);
                    Label($"K{axis} = {k.ToString("0.00", c)} · Lfl,{axis} = {(k * d.Length).ToString("0.00", c)} m",
                        new Point(x0, baseY - h * 0.27), brush);
                }

                break;
            }

            case MemberSketchMode.Lateral:
            {
                // Planta da barra: mesa superior em cima, inferior embaixo; um traço em cada travamento.
                var top = h * 0.3;
                var bottom = h * 0.7;
                var flange = new Pen(Res("R.Steel", Brushes.LightSlateGray), 3);
                ctx.DrawLine(flange, new Point(x0, top), new Point(x1, top));
                ctx.DrawLine(flange, new Point(x0, bottom), new Point(x1, bottom));
                foreach (var (braces, yy, brush, name) in new[] { (d.TopBraces, top, (IBrush)y, "superior"), (d.BottomBraces, bottom, z, "inferior") })
                {
                    var marks = new[] { 0.0 }.Concat(braces).Append(d.Length).ToList();
                    foreach (var p in marks)
                    {
                        var x = x0 + (x1 - x0) * p / d.Length;
                        ctx.DrawLine(new Pen(brush, 2.4), new Point(x, yy - 9), new Point(x, yy + 9));
                    }

                    var lb = marks.Zip(marks.Skip(1), (a, b) => b - a).Max();
                    Label($"Mesa {name}: {braces.Count} travamento(s), Lb = {lb.ToString("0.00", c)} m", new Point(x0, yy + 12), brush);
                }

                break;
            }

            case MemberSketchMode.Deflection:
            {
                var baseY = h * 0.35;
                Bar(baseY);
                Curve(baseY, -h * 0.25, t => Math.Sin(Math.PI * t), y, true);
                var limit = new List<string>();
                if (d.Ratio is { } n)
                    limit.Add($"L/{n.ToString("0", c)} = {(d.Length / n * 1000).ToString("0.0", c)} mm");
                if (d.Absolute is { } a)
                    limit.Add($"{a.ToString("0.0", c)} mm");
                Label(limit.Count == 0 ? "δ ≤ limite da norma" : "δ ≤ " + string.Join(" ou ", limit), new Point(w / 2 - 70, baseY + h * 0.3), y);
                Label($"L = {d.Length.ToString("0.00", c)} m", new Point(w / 2 - 30, baseY - 26), text);
                break;
            }
        }
    }
}
