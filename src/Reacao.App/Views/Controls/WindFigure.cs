using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Reacao.App.Views.Controls;

/// <summary>
/// Figuras de ajuda da tela de vento, desenhadas aqui (nada copiado da norma): categoria de rugosidade
/// (<c>category.I</c> a <c>category.V</c>), classe (<c>class.A/B/C/auto</c>), fator topográfico
/// (<c>s1.flat/valley/slope/custom</c>) e pressão interna (<c>cpi.two/four/custom</c>). Os desenhos são esquemas:
/// os perfis de velocidade mostram a tendência, não os expoentes da norma.
/// </summary>
public sealed class WindFigure : Control
{
    public static readonly StyledProperty<string?> KindProperty = AvaloniaProperty.Register<WindFigure, string?>(nameof(Kind));

    static WindFigure() => AffectsRender<WindFigure>(KindProperty);

    public string? Kind
    {
        get => GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    private IBrush Res(string key, IBrush fallback) =>
        this.TryFindResource(key, ActualThemeVariant, out var r) && r is IBrush b ? b : fallback;

    public override void Render(DrawingContext c)
    {
        double w = Bounds.Width, h = Bounds.Height;
        if (w < 40 || h < 30 || Kind is not { } kind)
            return;
        var ink = Res("R.Text2", Brushes.Gray);
        var accent = Res("R.Accent", Brushes.SteelBlue);
        var fill = Res("R.Bg2", Brushes.WhiteSmoke);
        var pen = new Pen(ink, 1.2);
        var wind = new Pen(accent, 1.6);
        c.DrawRectangle(Res("R.Bg1", Brushes.White), new Pen(ink, 0.5), new Rect(0, 0, w, h), 4, 4);

        void Text(string s, double x, double y, IBrush? b = null, double size = 10)
        {
            var t = new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Inter"), size, b ?? ink);
            c.DrawText(t, new Point(x - t.Width / 2, y - t.Height / 2));
        }

        void Arrow(Point a, Point b)
        {
            c.DrawLine(wind, a, b);
            var dx = b.X - a.X;
            var dy = b.Y - a.Y;
            var len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 1e-6)
                return;
            dx /= len;
            dy /= len;
            c.DrawLine(wind, b, new Point(b.X - 6 * dx + 3 * dy, b.Y - 6 * dy - 3 * dx));
            c.DrawLine(wind, b, new Point(b.X - 6 * dx - 3 * dy, b.Y - 6 * dy + 3 * dx));
        }

        void Box(double x, double baseY, double bw, double bh) => c.DrawRectangle(fill, pen, new Rect(x, baseY - bh, bw, bh));

        void Poly(IBrush? f, Pen? p, params Point[] pts)
        {
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(pts[0], f is not null);
                foreach (var q in pts.Skip(1))
                    ctx.LineTo(q);
                ctx.EndFigure(f is not null);
            }

            c.DrawGeometry(f, p, g);
        }

        var parts = kind.Split('.');
        var option = parts.Length > 1 ? parts[1] : "";
        switch (parts[0])
        {
            case "category":
                Category(option);
                break;
            case "class":
                Class(option);
                break;
            case "s1":
                Topography(option);
                break;
            case "cpi":
                Internal(option);
                break;
        }

        // Perfil de velocidade à esquerda e obstáculos à direita; quanto mais rugoso, mais o vento perde perto do chão.
        void Category(string cat)
        {
            var ground = h * 0.82;
            c.DrawLine(pen, new Point(6, ground), new Point(w - 6, ground));
            var exponent = cat switch { "I" => 0.08, "II" => 0.18, "III" => 0.3, "IV" => 0.45, _ => 0.65 };
            const double x0 = 12;
            var maxL = w * 0.28;
            for (var i = 1; i <= 5; i++)
            {
                var y = ground - (ground - 8) * i / 5.0;
                Arrow(new Point(x0, y), new Point(x0 + maxL * Math.Pow(i / 5.0, exponent), y));
            }

            c.DrawLine(pen, new Point(x0, ground), new Point(x0, 6));
            var left = w * 0.4;
            var span = w - 10 - left;
            switch (cat)
            {
                case "I":
                    for (var x = left; x < w - 14; x += 16)
                        c.DrawGeometry(null, new Pen(accent, 1), StreamGeometry.Parse(
                            FormattableString.Invariant($"M {x},{ground - 3} q 4,-4 8,0 q 4,4 8,0")));
                    break;
                case "II":
                    foreach (var f in new[] { 0.15, 0.6 })
                    {
                        var x = left + span * f;
                        c.DrawLine(pen, new Point(x, ground), new Point(x, ground - 8));
                        c.DrawEllipse(fill, pen, new Point(x, ground - 12), 5, 5);
                    }

                    break;
                case "III":
                    for (var k = 0; k < 4; k++)
                    {
                        var x = left + span * k / 4.0;
                        Box(x, ground, 14, 10);
                        Poly(fill, pen, new Point(x - 1, ground - 10), new Point(x + 7, ground - 17), new Point(x + 15, ground - 10));
                    }

                    break;
                case "IV":
                    for (var k = 0; k < 7; k++)
                        Box(left + span * k / 7.0, ground, span / 8.0, 18 + 8 * (k % 3));
                    break;
                default:
                    for (var k = 0; k < 7; k++)
                        Box(left + span * k / 7.0, ground, span / 8.0, (ground - 12) * (0.6 + 0.4 * ((k * 5) % 3) / 2.0));
                    break;
            }
        }

        // A rajada que pega o prédio inteiro é mais longa quanto maior a edificação.
        void Class(string cls)
        {
            var ground = h * 0.8;
            c.DrawLine(pen, new Point(6, ground), new Point(w - 6, ground));
            var size = cls switch { "A" => 0.22, "B" => 0.45, "C" => 0.75, _ => 0.45 };
            var bw = (w - 30) * size;
            var x = (w - bw) / 2;
            Box(x, ground, bw, h * 0.35);
            var dim = ground + 8;
            c.DrawLine(pen, new Point(x, dim), new Point(x + bw, dim));
            c.DrawLine(pen, new Point(x, dim - 3), new Point(x, dim + 3));
            c.DrawLine(pen, new Point(x + bw, dim - 3), new Point(x + bw, dim + 3));
            var label = cls switch { "A" => "≤ 20 m", "B" => "20 – 50 m", "C" => "> 50 m", _ => "A · B · C" };
            Text(label, w / 2, ground - h * 0.175);
            Poly(null, new Pen(accent, 1, DashStyle.Dash), new Point(x - 6, ground - h * 0.42), new Point(x + bw + 6, ground - h * 0.42),
                new Point(x + bw + 6, ground - 2), new Point(x - 6, ground - 2), new Point(x - 6, ground - h * 0.42));
            Arrow(new Point(4, ground - h * 0.2), new Point(x - 8, ground - h * 0.2));
        }

        void Topography(string mode)
        {
            var ground = h * 0.85;
            switch (mode)
            {
                case "valley":
                {
                    Poly(fill, pen, new Point(4, h * 0.25), new Point(w * 0.35, ground), new Point(w * 0.65, ground), new Point(w - 4, h * 0.25),
                        new Point(w - 4, h - 2), new Point(4, h - 2));
                    Box(w / 2 - 9, ground, 18, 14);
                    Arrow(new Point(8, h * 0.15), new Point(w - 10, h * 0.15));
                    break;
                }
                case "slope":
                {
                    var foot = w * 0.22;
                    var top = w * 0.52;
                    var crest = h * 0.38;
                    Poly(fill, pen, new Point(4, ground), new Point(foot, ground), new Point(top, crest), new Point(w - 4, crest),
                        new Point(w - 4, h - 2), new Point(4, h - 2));
                    Text("A", foot, ground + 7);
                    Text("B", top, crest - 8);
                    Text("C", w * 0.88, crest - 8);
                    var arc = new StreamGeometry();
                    using (var ctx = arc.Open())
                    {
                        var r = 16.0;
                        var a = Math.Atan2(ground - crest, top - foot);
                        ctx.BeginFigure(new Point(foot + r, ground), false);
                        ctx.ArcTo(new Point(foot + r * Math.Cos(a), ground - r * Math.Sin(a)), new Size(r, r), 0, false, SweepDirection.CounterClockwise);
                    }

                    c.DrawGeometry(null, pen, arc);
                    Text("θ", foot + 24, ground - 6);
                    var dx = w * 0.62;
                    c.DrawLine(pen, new Point(dx, crest), new Point(dx, ground));
                    c.DrawLine(new Pen(ink, 0.6, DashStyle.Dash), new Point(foot, ground), new Point(dx + 4, ground));
                    Text("d", dx + 7, (crest + ground) / 2);
                    Box(top + 4, crest, 14, 18);
                    c.DrawLine(pen, new Point(top + 24, crest), new Point(top + 24, crest - 14));
                    Text("z", top + 30, crest - 8);
                    Arrow(new Point(6, h * 0.22), new Point(w * 0.4, h * 0.22));
                    break;
                }
                default:
                {
                    c.DrawLine(pen, new Point(4, ground), new Point(w - 4, ground));
                    Box(w * 0.55, ground, 22, 20);
                    for (var i = 0; i < 3; i++)
                        Arrow(new Point(8, ground - 10 - 12 * i), new Point(w * 0.45, ground - 10 - 12 * i));
                    if (mode == "custom")
                        Text("S1 = ?", w * 0.8, h * 0.25, accent, 11);
                    break;
                }
            }
        }

        // Planta: faces tracejadas são permeáveis (janelas, portas, frestas); a seta é o vento.
        void Internal(string mode)
        {
            var s = Math.Min(w * 0.45, h * 0.7);
            var x0 = w * 0.45;
            var y0 = (h - s) / 2;
            var solid = new Pen(ink, 2.2);
            var open = new Pen(accent, 2.2, DashStyle.Dash);
            var a = new Point(x0, y0);
            var b = new Point(x0 + s, y0);
            var cc = new Point(x0 + s, y0 + s);
            var d = new Point(x0, y0 + s);
            c.DrawRectangle(fill, null, new Rect(a, cc));
            var west = mode is "two" or "four" ? open : solid;
            var north = mode == "four" ? open : solid;
            c.DrawLine(west, a, d);
            c.DrawLine(west, b, cc);
            c.DrawLine(north, a, b);
            c.DrawLine(north, d, cc);
            if (mode == "custom")
            {
                c.DrawLine(new Pen(Res("R.Bg1", Brushes.White), 3), new Point(x0, y0 + s * 0.35), new Point(x0, y0 + s * 0.65));
                Text("?", x0 + s / 2, y0 + s / 2, accent, 14);
            }
            else
            {
                Text("Cpi", x0 + s / 2, y0 + s / 2, ink, 11);
            }

            for (var i = 1; i <= 3; i++)
                Arrow(new Point(8, y0 + s * i / 4), new Point(x0 - 8, y0 + s * i / 4));
        }
    }
}
