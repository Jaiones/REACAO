using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Reacao.Editor.Editing;

namespace Reacao.App.Views.Controls;

/// <summary>
/// Linha de vigas em planta (tela Alinhar vigas): tracejado como está, cheio como fica. O desvio sai aumentado, porque em escala não se vê.
/// </summary>
public sealed class BeamLineSketch : Control
{
    public static readonly StyledProperty<BeamLine?> LineProperty = AvaloniaProperty.Register<BeamLineSketch, BeamLine?>(nameof(Line));

    static BeamLineSketch() => AffectsRender<BeamLineSketch>(LineProperty);

    public BeamLine? Line
    {
        get => GetValue(LineProperty);
        set => SetValue(LineProperty, value);
    }

    public override void Render(DrawingContext ctx)
    {
        if (Line is not { } line || Bounds.Width < 80)
            return;
        IBrush Res(string key, IBrush fallback) => this.TryFindResource(key, ActualThemeVariant, out var r) && r is IBrush b ? b : fallback;
        var (before, after, text) = (Res("R.Warn", Brushes.Orange), Res("R.Accent", Brushes.SteelBlue), Res("R.Text2", Brushes.Gray));
        const double margin = 24;
        var middle = (Bounds.Height - 14) / 2;
        var scale = (Bounds.Width - 2 * margin) / line.Ends.Max(e => e.Along);
        Point At(BeamLineEnd e, double off) => new(margin + e.Along * scale, middle - off / line.MaxShift * (middle - 8));
        foreach (var beam in line.Ends.GroupBy(e => e.Member))
        {
            var (a, b) = (beam.First(), beam.Last());
            ctx.DrawLine(new Pen(after, 4), At(a, 0), At(b, 0));
            ctx.DrawLine(new Pen(before, 2, new DashStyle([4, 3], 0)), At(a, a.Off), At(b, b.Off));
        }

        var last = double.NegativeInfinity;
        foreach (var node in line.Ends.GroupBy(e => e.Node))
        {
            var x = margin + node.Average(e => e.Along) * scale;
            var label = new FormattedText(Localization.Localizer.Instance.Format("alignBeams.node", node.Key), Localization.Localizer.Instance.Culture,
                FlowDirection.LeftToRight, Typeface.Default, 10.5, text);
            if (x - label.Width / 2 < last + 4) // não cabe ao lado do anterior
                continue;
            ctx.DrawText(label, new Point(x - label.Width / 2, Bounds.Height - 14));
            last = x + label.Width / 2;
        }
    }
}
