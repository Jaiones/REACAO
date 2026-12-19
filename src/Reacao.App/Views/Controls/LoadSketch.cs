using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Reacao.Editor.Editing;

namespace Reacao.App.Views.Controls;

/// <summary>O que o <see cref="LoadSketch"/> desenha.</summary>
public enum SketchMode
{
    /// <summary>Ícone do tipo de carga (uniforme, trapezoidal, pontual, momento, temperatura).</summary>
    Type,

    /// <summary>Tríade de eixos com a seta da direção e do sentido (como os botões do CYPE 3D).</summary>
    Direction,

    /// <summary>Prévia da carga sobre uma barra, com o trecho e os valores.</summary>
    Preview,
}

/// <summary>
/// Desenhos da janela de carga em barra: ícones dos tipos, botões de direção e a prévia da carga escolhida. Tudo
/// desenhado aqui (sem imagens de terceiros).
/// </summary>
public sealed class LoadSketch : Control
{
    public static readonly StyledProperty<SketchMode> ModeProperty = AvaloniaProperty.Register<LoadSketch, SketchMode>(nameof(Mode));
    public static readonly StyledProperty<MemberLoadType> TypeProperty = AvaloniaProperty.Register<LoadSketch, MemberLoadType>(nameof(Type));
    public static readonly StyledProperty<int> AxisProperty = AvaloniaProperty.Register<LoadSketch, int>(nameof(Axis), 2);
    public static readonly StyledProperty<int> SignProperty = AvaloniaProperty.Register<LoadSketch, int>(nameof(Sign), -1);
    public static readonly StyledProperty<bool> IsLocalProperty = AvaloniaProperty.Register<LoadSketch, bool>(nameof(IsLocal));
    public static readonly StyledProperty<MemberLoadSpec?> SpecProperty = AvaloniaProperty.Register<LoadSketch, MemberLoadSpec?>(nameof(Spec));
    public static readonly StyledProperty<IBrush?> ColorProperty = AvaloniaProperty.Register<LoadSketch, IBrush?>(nameof(Color));

    static LoadSketch() =>
        AffectsRender<LoadSketch>(ModeProperty, TypeProperty, AxisProperty, SignProperty, IsLocalProperty, SpecProperty, ColorProperty);

    public SketchMode Mode { get => GetValue(ModeProperty); set => SetValue(ModeProperty, value); }

    public MemberLoadType Type { get => GetValue(TypeProperty); set => SetValue(TypeProperty, value); }

    public int Axis { get => GetValue(AxisProperty); set => SetValue(AxisProperty, value); }

    public int Sign { get => GetValue(SignProperty); set => SetValue(SignProperty, value); }

    public bool IsLocal { get => GetValue(IsLocalProperty); set => SetValue(IsLocalProperty, value); }

    public MemberLoadSpec? Spec { get => GetValue(SpecProperty); set => SetValue(SpecProperty, value); }

    /// <summary>Cor da carga (a do caso ativo); nula usa a cor de carga do tema.</summary>
    public IBrush? Color { get => GetValue(ColorProperty); set => SetValue(ColorProperty, value); }

    private IBrush Res(string key, IBrush fallback) =>
        this.TryFindResource(key, ActualThemeVariant, out var r) && r is IBrush b ? b : fallback;

    public override void Render(DrawingContext ctx)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w < 8 || h < 8)
            return;
        var load = Color ?? Res("R.Load", Brushes.OrangeRed);
        var text = Res("R.Text2", Brushes.Gray);
        switch (Mode)
        {
            case SketchMode.Type:
                DrawType(ctx, Type, new Rect(3, 3, w - 6, h - 6), load, text);
                break;
            case SketchMode.Direction:
                DrawDirection(ctx, w, h, load, text);
                break;
            default:
                DrawPreview(ctx, w, h, load, text);
                break;
        }
    }

    private static void DrawType(DrawingContext ctx, MemberLoadType type, Rect r, IBrush load, IBrush beam)
    {
        var beamPen = new Pen(beam, 2);
        var pen = new Pen(load, 1.4) { LineCap = PenLineCap.Round };
        var y = r.Bottom - 3;
        ctx.DrawLine(beamPen, new Point(r.Left, y), new Point(r.Right, y));
        switch (type)
        {
            case MemberLoadType.Uniform:
                Distributed(ctx, pen, r.Left, r.Right, y, r.Height * 0.62, r.Height * 0.62);
                break;
            case MemberLoadType.Trapezoidal:
                Distributed(ctx, pen, r.Left + r.Width * 0.15, r.Right - r.Width * 0.1, y, r.Height * 0.3, r.Height * 0.72);
                break;
            case MemberLoadType.Point:
                Arrow(ctx, pen, new Point(r.Center.X, y - r.Height * 0.75), new Point(r.Center.X, y - 2));
                break;
            case MemberLoadType.Moment:
                MomentArc(ctx, pen, load, new Point(r.Center.X, y - r.Height * 0.38), r.Height * 0.3);
                break;
            case MemberLoadType.DistributedMoment:
                foreach (var f in new[] { 0.2, 0.5, 0.8 })
                    MomentArc(ctx, pen, load, new Point(r.Left + r.Width * f, y - r.Height * 0.3), r.Height * 0.2);
                break;
            case MemberLoadType.TemperatureGradient:
                // Gradiente: face quente (t₁) em cima e fria (t₂) embaixo.
                var fg = new FormattedText("t₁ ≠ t₂", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    Typeface.Default, Math.Max(8, r.Height * 0.34), load);
                ctx.DrawText(fg, new Point(r.Center.X - fg.Width / 2, y - fg.Height - 2));
                break;
            case MemberLoadType.Elongation:
                // Alongamento: setas saindo das pontas, ao longo da barra.
                var ym = y - r.Height * 0.35;
                Arrow(ctx, pen, new Point(r.Center.X - 3, ym), new Point(r.Left + 1, ym), 4);
                Arrow(ctx, pen, new Point(r.Center.X + 3, ym), new Point(r.Right - 1, ym), 4);
                break;
            default:
                // Temperatura: "Δt" sobre a barra.
                var ft = new FormattedText("Δt", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    Typeface.Default, Math.Max(9, r.Height * 0.42), load);
                ctx.DrawText(ft, new Point(r.Center.X - ft.Width / 2, y - ft.Height - 2));
                break;
        }
    }

    private static void MomentArc(DrawingContext ctx, Pen pen, IBrush load, Point c, double rad)
    {
        var arc = new StreamGeometry();
        using (var g = arc.Open())
        {
            g.BeginFigure(new Point(c.X - rad, c.Y), false);
            g.ArcTo(new Point(c.X + rad * 0.7, c.Y - rad * 0.7), new Size(rad, rad), 0, true, SweepDirection.Clockwise);
            g.EndFigure(false);
        }

        ctx.DrawGeometry(null, pen, arc);
        ctx.DrawEllipse(load, null, c, 1.6, 1.6);
    }

    /// <summary>Setas que chegam à barra (em y) no sentido <paramref name="dir"/> da tela; padrão: para baixo.</summary>
    private static void Distributed(DrawingContext ctx, Pen pen, double x0, double x1, double y, double h0, double h1, Vector? dir = null)
    {
        var u = dir ?? new Vector(0, 1);
        var n = 5;
        Point Tail(double x, double hh) => new Point(x, y) - u * (hh + 2);
        for (var i = 0; i <= n; i++)
        {
            var x = x0 + (x1 - x0) * i / n;
            var hh = h0 + (h1 - h0) * i / n;
            Arrow(ctx, pen, Tail(x, hh), new Point(x, y) - u * 2, 3);
        }

        ctx.DrawLine(pen, Tail(x0, h0), Tail(x1, h1));
    }

    /// <summary>
    /// Sentido da carga na prévia, que mostra a barra deitada em elevação: X (ou x) ao longo da barra, Z (ou z) para cima,
    /// Y (ou y) saindo do plano, desenhado na diagonal da tríade.
    /// </summary>
    private static Vector ScreenDirection(MemberLoadSpec s)
    {
        var sign = s.Sign >= 0 ? 1 : -1;
        return Math.Clamp(s.Axis, 0, 2) switch
        {
            0 => new Vector(sign, 0),
            1 => Iso[1] * sign,
            _ => new Vector(0, -sign),
        };
    }

    private static void Arrow(DrawingContext ctx, Pen pen, Point tail, Point head, double size = 4)
    {
        ctx.DrawLine(pen, tail, head);
        var d = head - tail;
        var len = Math.Sqrt(d.X * d.X + d.Y * d.Y);
        if (len < 1e-6)
            return;
        var u = new Vector(d.X / len, d.Y / len);
        var n = new Vector(-u.Y, u.X);
        ctx.DrawLine(pen, head, head - u * size + n * size * 0.6);
        ctx.DrawLine(pen, head, head - u * size - n * size * 0.6);
    }

    // Tríade isométrica: X para a direita e para baixo, Y para a direita e para cima, Z para cima.
    private static readonly Vector[] Iso = [new(0.87, 0.5), new(0.87, -0.5), new(0, -1)];

    private void DrawDirection(DrawingContext ctx, double w, double h, IBrush load, IBrush text)
    {
        var o = new Point(w * 0.42, h * 0.62);
        var l = Math.Min(w, h) * 0.34;
        var thin = new Pen(text, 1);
        string[] names = IsLocal ? ["x", "y", "z"] : ["X", "Y", "Z"];
        for (var i = 0; i < 3; i++)
        {
            var end = o + Iso[i] * l;
            ctx.DrawLine(thin, o, end);
            var ft = new FormattedText(names[i], System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                Typeface.Default, 8.5, text);
            ctx.DrawText(ft, end + new Vector(1, -5));
        }

        var dir = Iso[Math.Clamp(Axis, 0, 2)] * (Sign >= 0 ? 1 : -1);
        var pen = new Pen(load, 2.2) { LineCap = PenLineCap.Round };
        // Seta que chega ao centro, no sentido da carga.
        Arrow(ctx, pen, o - dir * (l * 0.95), o, 5);
    }

    private void DrawPreview(DrawingContext ctx, double w, double h, IBrush load, IBrush text)
    {
        if (Spec is not { } s)
            return;
        var x0 = 18.0;
        var x1 = w - 18;
        var y = h * 0.68;
        var beam = new Pen(text, 3) { LineCap = PenLineCap.Round };
        ctx.DrawLine(beam, new Point(x0, y), new Point(x1, y));
        foreach (var x in new[] { x0, x1 })
            ctx.DrawGeometry(null, new Pen(text, 1.2), Tri(new Point(x, y + 2)));
        var pen = new Pen(load, 1.5) { LineCap = PenLineCap.Round };
        double X(double t) => x0 + (x1 - x0) * Math.Clamp(t, 0, 1);
        // Posições relativas para o desenho (em metros, supõe 6 m só para mostrar o trecho).
        double Rel(double v) => s.RelativePositions ? v : v / 6.0;
        var dir = ScreenDirection(s);
        // Seta que sobe ou vai de lado chega à barra por baixo ou pelo lado; a altura disponível é a mesma.
        var hMax = h * (dir.Y > 0.5 ? 0.45 : 0.3);
        var label = s.Value.ToString("0.##", System.Globalization.CultureInfo.CurrentCulture);
        switch (s.Type)
        {
            case MemberLoadType.Uniform:
                Distributed(ctx, pen, x0, x1, y, hMax * 0.7, hMax * 0.7, dir);
                break;
            case MemberLoadType.Trapezoidal:
                var big = Math.Max(Math.Max(s.Value, s.EndValue), 1e-9);
                Distributed(ctx, pen, X(Rel(s.Start)), X(Rel(s.End ?? 1)), y, hMax * s.Value / big, hMax * s.EndValue / big, dir);
                label = $"{s.Value:0.##} → {s.EndValue:0.##}";
                break;
            case MemberLoadType.Point:
                var at = new Point(X(Rel(s.Start)), y);
                Arrow(ctx, pen, at - dir * (hMax + 3), at - dir * 3, 6);
                break;
            case MemberLoadType.Moment:
                DrawType(ctx, MemberLoadType.Moment, new Rect(X(Rel(s.Start)) - 18, y - 36, 36, 36), load, text);
                break;
            case MemberLoadType.Elongation:
                DrawType(ctx, MemberLoadType.Elongation, new Rect(x0, y - 40, x1 - x0, 40), load, text);
                break;
            case MemberLoadType.DistributedMoment:
                DrawType(ctx, MemberLoadType.DistributedMoment, new Rect(X(Rel(s.Start)), y - 40, X(Rel(s.End ?? 1)) - X(Rel(s.Start)), 40), load, text);
                label = $"{s.Value:0.##} → {s.EndValue:0.##}";
                break;
            case MemberLoadType.TemperatureGradient:
                DrawType(ctx, MemberLoadType.TemperatureGradient, new Rect(w / 2 - 40, y - 40, 80, 40), load, text);
                break;
            default:
                DrawType(ctx, MemberLoadType.Temperature, new Rect(w / 2 - 30, y - 40, 60, 40), load, text);
                break;
        }

        var unit = s.Type switch
        {
            MemberLoadType.Point => " kN",
            MemberLoadType.Moment => " kN·m",
            MemberLoadType.Temperature or MemberLoadType.TemperatureGradient => " °C",
            MemberLoadType.DistributedMoment => " kN·m/m",
            MemberLoadType.Elongation => " mm",
            _ => " kN/m",
        };
        var axis = (s.Axes == LoadAxes.Global ? "XYZ" : "xyz")[Math.Clamp(s.Axis, 0, 2)];
        var sense = s.Type is MemberLoadType.Temperature or MemberLoadType.Elongation ? "" : $"  ({(s.Sign >= 0 ? "+" : "−")}{axis})";
        var ft = new FormattedText(label + unit + sense, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            Typeface.Default, 11, load);
        ctx.DrawText(ft, new Point(w / 2 - ft.Width / 2, 4));
    }

    private static StreamGeometry Tri(Point top)
    {
        var g = new StreamGeometry();
        using var c = g.Open();
        c.BeginFigure(top, true);
        c.LineTo(top + new Vector(6, 8));
        c.LineTo(top + new Vector(-6, 8));
        c.EndFigure(true);
        return g;
    }
}
