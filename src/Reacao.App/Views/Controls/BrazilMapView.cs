using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace Reacao.App.Views.Controls;

/// <summary>Isopleta para desenhar: velocidade (m/s) e a linha em (longitude, latitude).</summary>
public sealed record IsoplethLine(double V0, IReadOnlyList<(double Lon, double Lat)> Points);

/// <summary>
/// Mapa do Brasil da tela de vento (5.1d): estados, isopletas quando houver, e o ponto escolhido. O clique manda a
/// longitude e a latitude ao <see cref="PickCommand"/>. Projeção equirretangular com a escala da latitude média.
/// </summary>
public sealed class BrazilMapView : Control
{
    private const double West = -74.5, East = -34.0, South = -34.5, North = 6.0;
    private static readonly double LatScale = Math.Cos(-15 * Math.PI / 180);

    public static readonly StyledProperty<IReadOnlyList<IsoplethLine>?> IsoplethsProperty =
        AvaloniaProperty.Register<BrazilMapView, IReadOnlyList<IsoplethLine>?>(nameof(Isopleths));

    public static readonly StyledProperty<(double Lon, double Lat)?> MarkerProperty =
        AvaloniaProperty.Register<BrazilMapView, (double Lon, double Lat)?>(nameof(Marker));

    public static readonly StyledProperty<System.Windows.Input.ICommand?> PickCommandProperty =
        AvaloniaProperty.Register<BrazilMapView, System.Windows.Input.ICommand?>(nameof(PickCommand));

    static BrazilMapView() => AffectsRender<BrazilMapView>(IsoplethsProperty, MarkerProperty);

    public IReadOnlyList<IsoplethLine>? Isopleths
    {
        get => GetValue(IsoplethsProperty);
        set => SetValue(IsoplethsProperty, value);
    }

    public (double Lon, double Lat)? Marker
    {
        get => GetValue(MarkerProperty);
        set => SetValue(MarkerProperty, value);
    }

    /// <summary>Recebe a tupla (longitude, latitude) do clique.</summary>
    public System.Windows.Input.ICommand? PickCommand
    {
        get => GetValue(PickCommandProperty);
        set => SetValue(PickCommandProperty, value);
    }

    private (double Scale, double X0, double Y0) Fit()
    {
        var w = (East - West) * LatScale;
        var h = North - South;
        var s = Math.Min(Bounds.Width / w, Bounds.Height / h);
        return (s, (Bounds.Width - w * s) / 2, (Bounds.Height - h * s) / 2);
    }

    private Point ToScreen(double lon, double lat)
    {
        var (s, x0, y0) = Fit();
        return new Point(x0 + (lon - West) * LatScale * s, y0 + (North - lat) * s);
    }

    /// <summary>Longitude e latitude do ponto da tela.</summary>
    public (double Lon, double Lat) ToGeo(Point p)
    {
        var (s, x0, y0) = Fit();
        return (West + (p.X - x0) / (s * LatScale), North - (p.Y - y0) / s);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var geo = ToGeo(e.GetPosition(this));
        if (PickCommand?.CanExecute(geo) == true)
            PickCommand.Execute(geo);
    }

    public override void Render(DrawingContext context)
    {
        if (Bounds.Width < 40 || Bounds.Height < 40)
            return;
        IBrush Res(string key, IBrush fallback) =>
            this.TryFindResource(key, ActualThemeVariant, out var r) && r is IBrush b ? b : fallback;
        var land = Res("R.Bg2", Brushes.WhiteSmoke);
        var edge = new Pen(Res("R.Text2", Brushes.Gray), 0.8);
        var iso = new Pen(Res("R.Accent", Brushes.SteelBlue), 1.4);
        var text = Res("R.Text2", Brushes.Gray);
        var typeface = new Typeface("Inter");

        foreach (var state in BrazilMap.States)
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.SetFillRule(FillRule.EvenOdd);
                foreach (var ring in state.Rings)
                {
                    c.BeginFigure(ToScreen(ring[0].Lon, ring[0].Lat), true);
                    foreach (var p in ring.Skip(1))
                        c.LineTo(ToScreen(p.Lon, p.Lat));
                    c.EndFigure(true);
                }
            }

            context.DrawGeometry(land, edge, g);
            var big = state.Rings.MaxBy(r => r.Length)!;
            var center = ToScreen(big.Average(p => p.Lon), big.Average(p => p.Lat));
            var label = new FormattedText(state.Uf, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 9, text);
            context.DrawText(label, new Point(center.X - label.Width / 2, center.Y - label.Height / 2));
        }

        foreach (var line in Isopleths ?? [])
        {
            if (line.Points.Count < 2)
                continue;
            for (var i = 1; i < line.Points.Count; i++)
                context.DrawLine(iso, ToScreen(line.Points[i - 1].Lon, line.Points[i - 1].Lat), ToScreen(line.Points[i].Lon, line.Points[i].Lat));
            var mid = line.Points[line.Points.Count / 2];
            var v = new FormattedText($"{line.V0:0}", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 10, iso.Brush);
            context.DrawText(v, ToScreen(mid.Lon, mid.Lat));
        }

        if (Marker is { } m)
        {
            var p = ToScreen(m.Lon, m.Lat);
            context.DrawEllipse(Res("R.Danger", Brushes.Red), new Pen(Brushes.White, 1.5), p, 5, 5);
        }
    }
}
