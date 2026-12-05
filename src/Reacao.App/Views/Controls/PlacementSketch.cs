using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using Reacao.Core.Model;
using Reacao.Editor.Scene;

namespace Reacao.App.Views.Controls;

/// <summary>
/// Desenho da disposição da seção (janela Tipo de barra, ADR 0034), como no CYPE 3D: o perfil real visto do nó inicial
/// para o final, com o z local para cima e o y local para a esquerda, girado pelo giro da barra; as linhas de referência
/// pelas bordas e pelo meio da seção, uma cruz em cada ponto de inserção e os eixos y e z no ponto escolhido.
/// Clicar numa cruz escolhe o ponto. No modo compacto (botões de giro) desenha só o perfil.
/// </summary>
public sealed class PlacementSketch : Control
{
    public static readonly StyledProperty<ProfileOutline?> OutlineProperty =
        AvaloniaProperty.Register<PlacementSketch, ProfileOutline?>(nameof(Outline));

    public static readonly StyledProperty<double> RollProperty = AvaloniaProperty.Register<PlacementSketch, double>(nameof(Roll));

    public static readonly StyledProperty<InsertionPoint?> PointProperty =
        AvaloniaProperty.Register<PlacementSketch, InsertionPoint?>(nameof(Point), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<bool> CompactProperty = AvaloniaProperty.Register<PlacementSketch, bool>(nameof(Compact));

    static PlacementSketch() => AffectsRender<PlacementSketch>(OutlineProperty, RollProperty, PointProperty, CompactProperty);

    public ProfileOutline? Outline
    {
        get => GetValue(OutlineProperty);
        set => SetValue(OutlineProperty, value);
    }

    /// <summary>Giro da barra (rad).</summary>
    public double Roll
    {
        get => GetValue(RollProperty);
        set => SetValue(RollProperty, value);
    }

    public InsertionPoint? Point
    {
        get => GetValue(PointProperty);
        set => SetValue(PointProperty, value);
    }

    public bool Compact
    {
        get => GetValue(CompactProperty);
        set => SetValue(CompactProperty, value);
    }

    /// <summary>
    /// Posição no desenho (x para a direita, para cima positivo) de um ponto da seção (u = y local, v = z local) com o
    /// giro: a barra é vista do nó inicial, então o y local fica à esquerda.
    /// </summary>
    public static (double X, double Up) ToSketch(double u, double v, double roll)
    {
        double c = Math.Cos(roll), s = Math.Sin(roll);
        return (-(u * c - v * s), u * s + v * c);
    }

    /// <summary>Os 9 pontos de inserção e o centroide, em coordenadas da seção (u, v), pelo retângulo envolvente.</summary>
    public static IReadOnlyList<(InsertionPoint Point, double U, double V)> InsertionPoints(ProfileOutline outline)
    {
        var pts = outline.Loops.SelectMany(l => l.Points).ToList();
        var bounds = new SectionBounds(pts.Min(p => p.U), pts.Max(p => p.U), pts.Min(p => p.V), pts.Max(p => p.V));
        return Enum.GetValues<InsertionPoint>().Select(ip =>
        {
            var (y, z) = bounds.PointOf(ip);
            return (ip, y, z);
        }).ToList();
    }

    private (double Scale, double Cx, double Cy) Layout(ProfileOutline o, Size size)
    {
        var drawn = o.Loops.SelectMany(l => l.Points).Select(p => ToSketch(p.U, p.V, Roll)).ToList();
        double minX = drawn.Min(p => p.X), maxX = drawn.Max(p => p.X), minUp = drawn.Min(p => p.Up), maxUp = drawn.Max(p => p.Up);
        var margin = Compact ? 6.0 : 74.0;
        var scale = Math.Min((size.Width - 2 * margin) / Math.Max(maxX - minX, 1e-9), (size.Height - 2 * margin) / Math.Max(maxUp - minUp, 1e-9));
        return (scale, size.Width / 2 - (minX + maxX) / 2 * scale, size.Height / 2 + (minUp + maxUp) / 2 * scale);
    }

    private Point Screen((double X, double Up) p, (double Scale, double Cx, double Cy) l) => new(l.Cx + p.X * l.Scale, l.Cy - p.Up * l.Scale);

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Compact || Outline is not { } o || Bounds.Width < 40)
            return;
        var at = e.GetPosition(this);
        var l = Layout(o, Bounds.Size);
        var best = InsertionPoints(o)
            .Select(p => (p.Point, D: Distance(Screen(ToSketch(p.U, p.V, Roll), l), at)))
            .MinBy(p => p.D);
        if (best.D < 18)
        {
            Point = best.Point;
            e.Handled = true;
        }
    }

    private static double Distance(Point a, Point b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    public override void Render(DrawingContext context)
    {
        if (Outline is not { } o || Bounds.Width < 16 || Bounds.Height < 16)
            return;
        IBrush Res(string key, IBrush fallback) => this.TryFindResource(key, ActualThemeVariant, out var r) && r is IBrush b ? b : fallback;
        var l = Layout(o, Bounds.Size);
        Point S(double u, double v) => Screen(ToSketch(u, v, Roll), l);

        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.SetFillRule(FillRule.EvenOdd);
            foreach (var loop in o.Loops)
            {
                g.BeginFigure(S(loop.Points[0].U, loop.Points[0].V), true);
                foreach (var p in loop.Points.Skip(1))
                    g.LineTo(S(p.U, p.V));
                g.EndFigure(true);
            }
        }

        context.DrawGeometry(Res("R.Steel", Brushes.LightSlateGray), new Pen(Res("R.Text2", Brushes.Gray), 1), geometry);
        if (Compact)
            return;

        // Linhas de referência (traço e ponto) pelas bordas e pelo meio do retângulo envolvente, um pouco além dele.
        var points = InsertionPoints(o);
        var grid = points.Where(p => p.Point != InsertionPoint.Centroid).ToList();
        var us = grid.Select(p => p.U).Distinct().OrderBy(x => x).ToArray();
        var vs = grid.Select(p => p.V).Distinct().OrderBy(x => x).ToArray();
        double ext = 0.25 * Math.Max(us[^1] - us[0], vs[^1] - vs[0]);
        var dash = new Pen(Res("R.Mute", Brushes.Gray), 0.8, new DashStyle([8, 3, 2, 3], 0));
        foreach (var u in us)
            context.DrawLine(dash, S(u, vs[0] - ext), S(u, vs[^1] + ext));
        foreach (var v in vs)
            context.DrawLine(dash, S(us[0] - ext, v), S(us[^1] + ext, v));

        // Cruzes nos pontos; a escolhida em destaque, com os eixos locais y (verde) e z (azul).
        var cross = new Pen(Res("R.Joint.Semi", new SolidColorBrush(Color.FromRgb(0x7F, 0x77, 0xDD))), 2);
        var chosen = new Pen(Res("R.Accent", Brushes.Red), 2.6);
        foreach (var p in points)
        {
            var c = S(p.U, p.V);
            var pen = p.Point == Point ? chosen : cross;
            var r = p.Point == Point ? 8 : 6;
            context.DrawLine(pen, c + new Vector(-r, 0), c + new Vector(r, 0));
            context.DrawLine(pen, c + new Vector(0, -r), c + new Vector(0, r));
        }

        if (Point is { } sel && points.FirstOrDefault(p => p.Point == sel) is { } at)
        {
            var origin = S(at.U, at.V);
            var len = Math.Min(Bounds.Width, Bounds.Height) * 0.16;
            var yDir = Screen(ToSketch(1, 0, Roll), (1, 0, 0)) - new Point(0, 0);
            var zDir = Screen(ToSketch(0, 1, Roll), (1, 0, 0)) - new Point(0, 0);
            Arrow(context, origin, yDir, len, new SolidColorBrush(Color.FromRgb(0x63, 0x99, 0x22)), "y");
            Arrow(context, origin, zDir, len, new SolidColorBrush(Color.FromRgb(0x37, 0x8A, 0xDD)), "z");
        }
    }

    private static void Arrow(DrawingContext context, Point from, Vector dir, double length, IBrush brush, string label)
    {
        var u = dir / Math.Max(dir.Length, 1e-9);
        var to = from + u * length;
        var pen = new Pen(brush, 2);
        context.DrawLine(pen, from, to);
        var n = new Vector(-u.Y, u.X);
        context.DrawLine(pen, to, to - u * 8 + n * 4);
        context.DrawLine(pen, to, to - u * 8 - n * 4);
        context.DrawText(new FormattedText(label, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            Typeface.Default, 12, brush), to + u * 6 - new Vector(4, 8));
    }
}
