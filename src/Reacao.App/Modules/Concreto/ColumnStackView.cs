using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Reacao.Codes.Concrete;
using Reacao.Core.Model;

namespace Reacao.App.Modules.Concreto;

/// <summary>
/// Trecho da prumada numa linha da tabela: a fôrma e as barras no lugar, as mesmas do Revit. As linhas se encostam, então o
/// traspasse aparece entrando no lance de cima. A largura tem escala própria, igual em todos os lances, para a mudança de
/// seção e o desvio das barras aparecerem.
/// </summary>
public sealed class ColumnStackView : Control
{
    public static readonly StyledProperty<StackRow?> RowProperty = AvaloniaProperty.Register<ColumnStackView, StackRow?>(nameof(Row));

    /// <summary>Cor dos medidores: vermelho quando passa do limite.</summary>
    public static readonly IValueConverter MeterBrush = new FuncValueConverter<bool, IBrush>(over => over ? Brushes.IndianRed : Brushes.SeaGreen);

    static ColumnStackView() => AffectsRender<ColumnStackView>(RowProperty);

    public StackRow? Row { get => GetValue(RowProperty); set => SetValue(RowProperty, value); }

    /// <summary>Cotas do trecho: o lance de piso a piso, o último até a ponta das barras, a fundação na altura dela.</summary>
    public static (double Low, double High) Heights(ColumnStackDetail stack, int lift)
    {
        if (lift < 0)
            return (stack.Lifts[0].Bottom - stack.Foundation!.H * 1.15, stack.Lifts[0].Bottom);
        var l = stack.Lifts[lift];
        var tip = lift == stack.Lifts.Count - 1 ? l.Bars.SelectMany(b => b.Points).Select(p => p.Z + l.Detail!.Cover).Append(l.Top).Max() : l.Top;
        return (l.Bottom, tip);
    }

    public override void Render(DrawingContext context)
    {
        if (Row is not { Stack: var stack, Lift: var index })
            return;
        var known = stack.Lifts.Where(l => l.Detail is not null).ToList();
        if (known.Count == 0 || !(Bounds.Width > 40))
            return;
        IBrush Theme(string key, IBrush fallback) => this.TryFindResource(key, ActualThemeVariant, out var r) && r is IBrush b ? b : fallback;
        var ink = Theme("R.Text2", Brushes.Gray);
        var (left, right) = (known.Min(l => l.From), known.Max(l => l.To));
        var scale = Math.Min((Bounds.Width - 84) / (right - left), 260);
        var (low, high) = Heights(stack, index);
        double X(double v) => Bounds.Width / 2 + (v - (left + right) / 2) * scale;
        double Y(double z) => Bounds.Height * (high - z) / (high - low);
        Point P(Vector3 p) => new(X(Vector3.Dot(p, stack.Along)), Y(p.Z));
        var edge = new Pen(ink, 1.3);
        var concrete = new SolidColorBrush(Color.FromArgb(45, 160, 160, 160));
        using var _ = context.PushClip(new Rect(Bounds.Size));

        if (index < 0)
            context.DrawRectangle(concrete, edge, new Rect(5, 1, Bounds.Width - 10, Y(stack.Lifts[0].Bottom - stack.Foundation!.H) - 1));
        else if (stack.Lifts[index] is { Detail: not null } lift)
        {
            var body = new Rect(new Point(X(lift.From), 0), new Point(X(lift.To), Bounds.Height));
            context.FillRectangle(concrete, body);
            context.DrawLine(edge, body.TopLeft, body.BottomLeft);
            context.DrawLine(edge, body.TopRight, body.BottomRight);
        }

        // Piso: onde a seção muda e a emenda começa.
        var floor = Math.Max(0.5, Y(index < 0 ? stack.Lifts[0].Bottom : stack.Lifts[index].Top));
        context.DrawLine(new Pen(Theme("R.Mute", Brushes.Gray), 1, new DashStyle([5, 4], 0)), new Point(0, floor), new Point(Bounds.Width, floor));

        var main = new Pen(Brushes.IndianRed, 1.8);
        var starter = new Pen(Theme("R.Warn", Brushes.DarkOrange), 1.8);
        var thin = new Pen(Brushes.SteelBlue, 1);
        foreach (var bar in stack.Lifts.SelectMany(l => l.Bars).Concat(stack.Starters))
        {
            if (bar.Kind != RebarKind.Longitudinal)
            {
                var xs = bar.Points.Select(p => P(p).X).ToList();
                var (x0, x1) = (xs.Min() - bar.Radius * scale, xs.Max() + bar.Radius * scale);
                for (var i = 0; i < bar.Count; i++)
                    if (Y(bar.Points[0].Z + i * bar.Spacing) is var y && y >= 0 && y <= Bounds.Height)
                        context.DrawLine(thin, new Point(x0, y), new Point(x1, y));
                continue;
            }

            if (bar.Points.Max(p => p.Z) < low || bar.Points.Min(p => p.Z) > high)
                continue;
            for (var i = 1; i < bar.Points.Count; i++)
                context.DrawLine(bar.Mark is "N4" or "N5" ? starter : main, P(bar.Points[i - 1]), P(bar.Points[i]));
        }

        if (index >= 0 && stack.Lifts[index] is { Detail: not null } shown)
            ConcreteSectionView.Text(context, ((shown.To - shown.From) * 100).ToString("0.#", Localization.Localizer.Instance.Culture) + " cm",
                new Point(X(shown.To) + 3, Bounds.Height - 18), ink, 10);
    }
}
