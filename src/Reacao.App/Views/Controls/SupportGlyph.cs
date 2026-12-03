using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Reacao.Editor.Editing;

namespace Reacao.App.Views.Controls;

/// <summary>
/// Desenho de um apoio para os botões da ferramenta (engaste, rótula, móveis, deslizantes...). Nulo desenha o
/// personalizado ("?"). Desenhado aqui, sem imagens de terceiros.
/// </summary>
public sealed class SupportGlyph : Control
{
    public static readonly StyledProperty<SupportType?> TypeProperty = AvaloniaProperty.Register<SupportGlyph, SupportType?>(nameof(Type));

    static SupportGlyph() => AffectsRender<SupportGlyph>(TypeProperty);

    public SupportType? Type { get => GetValue(TypeProperty); set => SetValue(TypeProperty, value); }

    public override void Render(DrawingContext ctx)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w < 10 || h < 10)
            return;
        IBrush Res(string key, IBrush fb) => this.TryFindResource(key, ActualThemeVariant, out var r) && r is IBrush b ? b : fb;
        var green = Res("R.Support", Brushes.SeaGreen);
        var text = Res("R.Text2", Brushes.Gray);
        var pen = new Pen(green, 1.5) { LineJoin = PenLineJoin.Round, LineCap = PenLineCap.Round };
        var member = new Pen(text, 2.2) { LineCap = PenLineCap.Round };
        var cx = w / 2;
        var top = h * 0.12;
        var node = new Point(cx, h * 0.45);
        var ground = h * 0.78;
        ctx.DrawLine(member, new Point(cx, top), node);

        void Ground(double y)
        {
            ctx.DrawLine(pen, new Point(cx - w * 0.32, y), new Point(cx + w * 0.32, y));
            for (var x = cx - w * 0.3; x < cx + w * 0.32; x += w * 0.12)
                ctx.DrawLine(new Pen(green, 1), new Point(x, y), new Point(x - w * 0.08, y + h * 0.1));
        }

        void Triangle()
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(node, true);
                c.LineTo(new Point(cx + w * 0.2, ground - 1));
                c.LineTo(new Point(cx - w * 0.2, ground - 1));
                c.EndFigure(true);
            }

            ctx.DrawGeometry(null, pen, g);
        }

        void Rollers(double y)
        {
            foreach (var dx in new[] { -0.13, 0.0, 0.13 })
                ctx.DrawEllipse(null, pen, new Point(cx + w * dx, y), w * 0.045, w * 0.045);
        }

        void Letter(string s)
        {
            var ft = new FormattedText(s, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, 9, text);
            ctx.DrawText(ft, new Point(w - ft.Width - 2, 1));
        }

        switch (Type)
        {
            case SupportType.None:
                ctx.DrawLine(pen, new Point(cx - 6, ground - 12), new Point(cx + 6, ground));
                ctx.DrawLine(pen, new Point(cx + 6, ground - 12), new Point(cx - 6, ground));
                break;
            case SupportType.Fixed:
                ctx.DrawLine(member, node, new Point(cx, ground));
                Ground(ground);
                break;
            case SupportType.Pinned:
                Triangle();
                Ground(ground);
                break;
            case SupportType.PinnedRz:
                Triangle();
                Ground(ground);
                Letter("Gz");
                break;
            case SupportType.RollerZ:
                Triangle();
                Rollers(ground + 3);
                Ground(ground + 7);
                Letter("XY");
                break;
            case SupportType.RollerX:
            case SupportType.RollerY:
                Triangle();
                Rollers(ground + 3);
                Ground(ground + 7);
                Letter(Type == SupportType.RollerX ? "X" : "Y");
                break;
            case SupportType.FixedSlidingX:
            case SupportType.FixedSlidingY:
            case SupportType.FixedSlidingZ:
                ctx.DrawRectangle(null, pen, new Rect(cx - w * 0.18, node.Y, w * 0.36, ground - node.Y - 2));
                Rollers(ground + 3);
                Ground(ground + 7);
                Letter(Type == SupportType.FixedSlidingX ? "X" : Type == SupportType.FixedSlidingY ? "Y" : "Z");
                break;
            default:
                var q = new FormattedText("?", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, 16, green);
                ctx.DrawText(q, new Point(cx - q.Width / 2, ground - q.Height));
                break;
        }
    }
}
