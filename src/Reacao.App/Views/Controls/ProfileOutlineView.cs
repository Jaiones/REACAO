using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Reacao.Editor.Scene;

namespace Reacao.App.Views.Controls;

/// <summary>
/// Desenho da seção na prévia do cadastro de perfis: contorno simplificado (o mesmo do desenho em perfil real), centrado
/// no centroide, com os eixos x (horizontal) e y e as medidas totais em milímetros.
/// </summary>
public sealed class ProfileOutlineView : Control
{
    public static readonly StyledProperty<ProfileOutline?> OutlineProperty =
        AvaloniaProperty.Register<ProfileOutlineView, ProfileOutline?>(nameof(Outline));

    /// <summary>Versão pequena (botões de formato): sem eixos nem medidas.</summary>
    public static readonly StyledProperty<bool> CompactProperty =
        AvaloniaProperty.Register<ProfileOutlineView, bool>(nameof(Compact));

    static ProfileOutlineView() => AffectsRender<ProfileOutlineView>(OutlineProperty, CompactProperty);

    public bool Compact
    {
        get => GetValue(CompactProperty);
        set => SetValue(CompactProperty, value);
    }

    public ProfileOutline? Outline
    {
        get => GetValue(OutlineProperty);
        set => SetValue(OutlineProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var size = Bounds.Size;
        if (Outline is not { } o || size.Width < 20 || size.Height < 20)
            return;
        var compact = Compact;

        IBrush Res(string key, IBrush fallback) =>
            this.TryFindResource(key, ActualThemeVariant, out var r) && r is IBrush b ? b : fallback;
        var fill = Res("R.Steel", Brushes.LightSlateGray);
        var edge = new Pen(Res("R.Text2", Brushes.Gray), 1.2);
        var axis = new Pen(Res("R.Accent", Brushes.Red), 1, new DashStyle([6, 4], 0));
        var mute = Res("R.Mute", Brushes.Gray);

        // Contorno: u (eixo de menor inércia, horizontal na tela) e v (vertical), em metros a partir do centroide.
        var pts = o.Loops.SelectMany(l => l.Points).ToList();
        double minU = pts.Min(p => p.U), maxU = pts.Max(p => p.U), minV = pts.Min(p => p.V), maxV = pts.Max(p => p.V);
        var margin = compact ? 8.0 : 34.0;
        var scale = Math.Min((size.Width - 2 * margin) / Math.Max(maxU - minU, 1e-9), (size.Height - 2 * margin) / Math.Max(maxV - minV, 1e-9));
        var cx = size.Width / 2 - (minU + maxU) / 2 * scale;
        var cy = size.Height / 2 + (minV + maxV) / 2 * scale;
        Point P((double U, double V) p) => new(cx + p.U * scale, cy - p.V * scale);

        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.SetFillRule(FillRule.EvenOdd);
            foreach (var loop in o.Loops)
            {
                g.BeginFigure(P(loop.Points[0]), true);
                foreach (var p in loop.Points.Skip(1))
                    g.LineTo(P(p));
                g.EndFigure(true);
            }
        }

        context.DrawGeometry(fill, edge, geometry);
        if (compact)
            return;

        // Eixos pelo centroide.
        context.DrawLine(axis, new Point(cx + minU * scale - 16, cy), new Point(cx + maxU * scale + 16, cy));
        context.DrawLine(axis, new Point(cx, cy - maxV * scale - 16), new Point(cx, cy - minV * scale + 16));
        Text(context, "x", new Point(cx + maxU * scale + 18, cy - 8), mute);
        Text(context, "y", new Point(cx + 4, cy - maxV * scale - 26), mute);

        // Medidas totais.
        var w = (maxU - minU) * 1000;
        var h = (maxV - minV) * 1000;
        Text(context, $"{w:0.#} mm", new Point(size.Width / 2 - 20, size.Height - 22), mute);
        Text(context, $"{h:0.#} mm", new Point(6, size.Height / 2 - 8), mute);
    }

    private static void Text(DrawingContext context, string text, Point at, IBrush brush) =>
        context.DrawText(new FormattedText(text, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            Typeface.Default, 11, brush), at);
}
