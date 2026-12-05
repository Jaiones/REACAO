using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Reacao.App.ViewModels.Panes;

namespace Reacao.App.Views.Controls;

/// <summary>
/// Barra entre dois nós com o símbolo de cada ponta (janela Liberações, item 10 de 05/12): quadrado cheio = rígida,
/// bolinha = rótula de flexão, zigue-zague = mola, bolinha pela metade = outra liberação.
/// </summary>
public sealed class ReleaseSketch : Control
{
    public static readonly StyledProperty<ReleaseEnd> StartProperty = AvaloniaProperty.Register<ReleaseSketch, ReleaseEnd>(nameof(Start));

    public static readonly StyledProperty<ReleaseEnd> EndProperty = AvaloniaProperty.Register<ReleaseSketch, ReleaseEnd>(nameof(End));

    static ReleaseSketch() => AffectsRender<ReleaseSketch>(StartProperty, EndProperty);

    public ReleaseEnd Start
    {
        get => GetValue(StartProperty);
        set => SetValue(StartProperty, value);
    }

    public ReleaseEnd End
    {
        get => GetValue(EndProperty);
        set => SetValue(EndProperty, value);
    }

    public override void Render(DrawingContext ctx)
    {
        if (Bounds.Width < 80)
            return;
        IBrush Res(string key, IBrush fallback) => this.TryFindResource(key, ActualThemeVariant, out var r) && r is IBrush b ? b : fallback;
        var steel = Res("R.Steel", Brushes.LightSlateGray);
        var accent = Res("R.Warn", Brushes.Orange);
        var y = Bounds.Height / 2;
        double x0 = 40, x1 = Bounds.Width - 40;
        ctx.DrawLine(new Pen(steel, 6) { LineCap = PenLineCap.Flat }, new Point(x0 + 10, y), new Point(x1 - 10, y));
        Symbol(ctx, new Point(x0, y), Start, accent, -1);
        Symbol(ctx, new Point(x1, y), End, accent, 1);
        var text = Res("R.Text2", Brushes.Gray);
        ctx.DrawText(new FormattedText(Localization.Localizer.Instance["releases.short.start"], Localization.Localizer.Instance.Culture, FlowDirection.LeftToRight, Typeface.Default, 11, text),
            new Point(x0 - 14, y + 14));
        ctx.DrawText(new FormattedText(Localization.Localizer.Instance["releases.short.end"], Localization.Localizer.Instance.Culture, FlowDirection.LeftToRight, Typeface.Default, 11, text),
            new Point(x1 - 8, y + 14));
    }

    private static void Symbol(DrawingContext ctx, Point at, ReleaseEnd kind, IBrush brush, int side)
    {
        var pen = new Pen(brush, 2);
        switch (kind)
        {
            case ReleaseEnd.Rigid:
                ctx.DrawRectangle(brush, null, new Rect(at.X - 8, at.Y - 8, 16, 16));
                break;
            case ReleaseEnd.Hinge:
                ctx.DrawEllipse(null, pen, at, 8, 8);
                break;
            case ReleaseEnd.Spring:
                var g = new StreamGeometry();
                using (var s = g.Open())
                {
                    s.BeginFigure(at + new Vector(-10 * side, 0), false);
                    for (var i = 0; i < 4; i++)
                        s.LineTo(at + new Vector((-10 + 5 * i + 2.5) * side, i % 2 == 0 ? -7 : 7));
                    s.LineTo(at + new Vector(10 * side, 0));
                }

                ctx.DrawGeometry(null, pen, g);
                break;
            default:
                ctx.DrawEllipse(null, pen, at, 8, 8);
                ctx.DrawRectangle(brush, null, new Rect(at.X - 8, at.Y, 16, 8));
                break;
        }
    }
}
