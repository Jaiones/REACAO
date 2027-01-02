using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Reacao.App.Localization;
using Reacao.Core.Model;

namespace Reacao.App.Modules.Fundacoes;

/// <summary>Corte da sapata corrida: parede, aterro, medidas em cm e as duas armaduras, na mesma escala.</summary>
public sealed class StripSectionView : Control
{
    public static readonly StyledProperty<StripFooting?> FootingProperty = AvaloniaProperty.Register<StripSectionView, StripFooting?>(nameof(Footing));

    static StripSectionView() => AffectsRender<StripSectionView>(FootingProperty);

    public StripFooting? Footing { get => GetValue(FootingProperty); set => SetValue(FootingProperty, value); }

    public override void Render(DrawingContext context)
    {
        if (Footing is not { } f || Bounds.Width <= 0 || Bounds.Height <= 0)
            return;
        var culture = Localizer.Instance.Culture;
        IBrush Theme(string key) => this.TryFindResource(key, ActualThemeVariant, out var found) && found is IBrush brush ? brush : Brushes.Gray;
        var ink = Theme("R.Text");
        void Text(string t, double x, double y, IBrush color)
        {
            var text = new FormattedText(t, culture, FlowDirection.LeftToRight, Typeface.Default, 11, color);
            context.DrawText(text, new Point(Math.Clamp(x - text.Width / 2, 0, Math.Max(Bounds.Width - text.Width, 0)), y));
        }

        const double foot = 50, top = 8, side = 52;
        var fill = f.FillHeight ?? 0;
        var above = Math.Max(fill + 0.12, 0.35);
        var scale = Math.Min((Bounds.Width - 2 * side) / f.B, (Bounds.Height - foot - top) / (f.H + above));
        if (!(scale > 0))
            return;
        var (cx, y0) = (Bounds.Width / 2, top + above * scale);
        var outline = new Pen(new SolidColorBrush(Color.FromRgb(0x30, 0x36, 0x40)), 1);
        void Box(double b, double y, double h, Color color, double at = 0) => context.DrawRectangle(new SolidColorBrush(color), outline, new Rect(cx + at - b * scale / 2, y, b * scale, h * scale));
        var wall = -f.Offset * scale; // a esquerda de quem olha ao longo da parede fica à esquerda do corte
        if (f.Tie is { } tie)
        {
            // Travessa saindo da face de dentro, cortada na borda do desenho.
            var (inner, reach) = (wall < 0 ? cx + f.B * scale / 2 : cx - f.B * scale / 2, Math.Min(side, Bounds.Width / 2 - f.B * scale / 2));
            context.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xAF, 0xB6, 0xC0)), outline,
                new Rect(wall < 0 ? inner : inner - reach, y0, reach, Math.Min(tie.Height, f.H) * scale));
        }

        if (fill > 0)
            Box(f.B, y0 - fill * scale, fill, Color.FromRgb(0xD9, 0xC6, 0xA3));
        Box(f.WallThickness, top, above, Color.FromRgb(0x7F, 0x8A, 0x99), wall);
        Box(f.B, y0, f.H, Color.FromRgb(0xC4, 0xC9, 0xD0));

        var (main, along) = (Theme("R.Danger"), new SolidColorBrush(Color.FromRgb(0x3B, 0x8E, 0xEA)));
        var (half, bar) = ((f.B / 2 - f.Cover) * scale, y0 + (f.H - f.Cover) * scale);
        if (f.Main is { } m)
        {
            var leg = Math.Min(f.H - 2 * f.Cover, 11 * m.Diameter) * scale;
            if (f.Tie is not null)
                context.DrawRectangle(null, new Pen(main, 2), new Rect(cx - half, y0 + f.Cover * scale, 2 * half, bar - y0 - f.Cover * scale));
            else
                context.DrawGeometry(null, new Pen(main, 2), new PolylineGeometry([new(cx - half, bar - leg), new(cx - half, bar), new(cx + half, bar), new(cx + half, bar - leg)], false));
        }

        if (f.Distribution is { } d && half > 0)
        {
            var n = Math.Max(1, (int)Math.Ceiling((f.B - 2 * f.Cover) / d.Spacing - 1e-6));
            for (var i = 0; i <= n; i++)
            {
                context.DrawEllipse(along, null, new Point(cx - half + 2 * half * i / n, bar - 4), 2.5, 2.5);
                if (f.Tie is not null)
                    context.DrawEllipse(along, null, new Point(cx - half + 2 * half * i / n, y0 + f.Cover * scale + 4), 2.5, 2.5);
            }
        }

        string Cm(double v) => (v * 100).ToString("0.#", culture);
        string Bars(StripBars b) => $"φ {(b.Diameter * 1000).ToString("0.#", culture)} c/{Cm(b.Spacing)}";
        var bottom = y0 + f.H * scale;
        Text(Cm(f.B), cx, bottom + 2, ink);
        Text(Cm(f.H), cx + (f.Tie is not null && wall > 0 ? 1 : f.Tie is not null ? -1 : 1) * (f.B * scale / 2 + 18), y0 + f.H * scale / 2 - 7, ink);
        Text(Cm(f.WallThickness), cx + wall + f.WallThickness * scale / 2 + 16, top, ink);
        if (f.Main is { } a)
            Text(Bars(a), cx, bottom + 17, main);
        if (f.Distribution is { } s)
            Text(Bars(s), cx, bottom + 32, along);
    }
}
