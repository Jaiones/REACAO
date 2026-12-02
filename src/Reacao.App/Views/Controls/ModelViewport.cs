using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Reacao.App.Localization;
using Reacao.App.ViewModels.Panes;
using Reacao.Editor.Scene;

namespace Reacao.App.Views.Controls;

/// <summary>
/// Área de desenho de uma vista. Pinta o quadro da cena (<see cref="FrameBuilder"/>) com as primitivas do Avalonia,
/// que vão para o Skia (ADR 0020, decisão 2: o Skia é a base e serve aos testes; o OpenGL entra depois).
/// Mouse: roda aproxima no cursor; botão do meio arrasta; botão direito, ou Shift com o do meio, gira (só na 3D);
/// duplo clique no meio enquadra; clique no cubo muda a orientação.
/// </summary>
public sealed class ModelViewport : Control
{
    private const double CubeSize = 54;
    private const double CubeMargin = 16;

    private ViewDocumentViewModel? _vm;
    private Frame? _frame;
    private Point? _last;
    private DragMode _drag;
    private ViewOrientation? _cubeHover;

    private enum DragMode
    {
        None,
        Pan,
        Orbit,
    }

    public ModelViewport()
    {
        ClipToBounds = true;
        Focusable = true;
        Cursor = new Cursor(StandardCursorType.Cross);
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    private Vec2 CubeCenter => new(Bounds.Width - CubeMargin - CubeSize / 2 - 6, CubeMargin + CubeSize / 2 + 6);

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null)
            _vm.Invalidated -= OnInvalidated;
        _vm = DataContext as ViewDocumentViewModel;
        if (_vm is not null)
            _vm.Invalidated += OnInvalidated;
        InvalidateVisual();
    }

    private void OnInvalidated(object? sender, EventArgs e) => InvalidateVisual();

    // Desenho

    public override void Render(DrawingContext ctx)
    {
        base.Render(ctx);
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (_vm is null || w <= 0 || h <= 0)
            return;

        _frame = _vm.BuildFrame(w, h);
        var f = _frame;
        var hover = _vm.Hover;

        var gridPen = new Pen(Brush("R.Grid", Color.FromArgb(40, 128, 128, 128)), 1);
        var gridMajorPen = new Pen(Brush("R.GridMajor", Color.FromArgb(70, 128, 128, 128)), 1);
        foreach (var l in f.Grid)
            ctx.DrawLine(l.Kind == LineKind.GridMajor ? gridMajorPen : gridPen, P(l.A), P(l.B));

        var steel = Res("R.Steel", Colors.LightSlateGray);
        var hoverColor = Res("R.Selection", Colors.DodgerBlue);
        var edge = new Pen(new SolidColorBrush(Res("R.SteelEdge", Colors.Black)), 0.7) { LineJoin = PenLineJoin.Round };
        var ghostPen = new Pen(Brush("R.Ghost", Color.FromArgb(70, 128, 128, 128)), 1);
        var linePen = new Pen(Brush("R.MemberLine", Colors.Gray), 1.6) { LineCap = PenLineCap.Round };
        var hoverLinePen = new Pen(new SolidColorBrush(hoverColor), 2.6) { LineCap = PenLineCap.Round };
        var shell = Res("R.Shell", Color.FromArgb(90, 61, 139, 253));

        foreach (var b in f.Body)
        {
            switch (b)
            {
                case LinePrim l when l.Kind == LineKind.Ghost:
                    ctx.DrawLine(ghostPen, P(l.A), P(l.B));
                    break;
                case LinePrim l:
                    ctx.DrawLine(IsHover(hover, PickKind.Member, l.Id) ? hoverLinePen : linePen, P(l.A), P(l.B));
                    break;
                case FacePrim face:
                    var baseColor = face.Kind == FaceKind.Shell ? shell
                        : IsHover(hover, PickKind.Member, face.Id) ? Mix(steel, hoverColor, 0.55) : steel;
                    ctx.DrawGeometry(new SolidColorBrush(Shade(baseColor, 0.45 + 0.55 * face.Shade)), edge, Polygon(face));
                    break;
            }
        }

        DrawNodes(ctx, f, hover);
        DrawSupports(ctx, f);
        DrawLabels(ctx, f);
        DrawTriad(ctx, h);
        if (_vm.CanOrbit)
            DrawCube(ctx);
    }

    private static bool IsHover(PickHit? hover, PickKind kind, int id) => hover is { } h && h.Kind == kind && h.Id == id;

    private void DrawNodes(DrawingContext ctx, Frame f, PickHit? hover)
    {
        var showAll = !f.Options.ShowProfiles || f.Options.ShowNodeNumbers;
        var brush = Brush("R.Text2", Colors.Gray);
        var hoverBrush = Brush("R.Selection", Colors.DodgerBlue);
        foreach (var n in f.Nodes)
        {
            if (!n.InRange)
                continue;
            var isHover = IsHover(hover, PickKind.Node, n.Id);
            if (!showAll && !isHover)
                continue;
            var r = isHover ? 4.5 : 2.2;
            ctx.DrawRectangle(isHover ? hoverBrush : brush, null, new Rect(n.P.X - r, n.P.Y - r, 2 * r, 2 * r));
        }
    }

    private void DrawSupports(DrawingContext ctx, Frame f)
    {
        var color = Res("R.Support", Colors.SeaGreen);
        var stroke = new Pen(new SolidColorBrush(color), 1.4) { LineJoin = PenLineJoin.Round };
        var fill = new SolidColorBrush(color);
        var soft = new SolidColorBrush(Color.FromArgb(60, color.R, color.G, color.B));
        const double s = 9;
        foreach (var sp in f.Supports)
        {
            var p = P(sp.P);
            if (sp.Down.Length < 1e-6)
            {
                // Planta: símbolo sem direção.
                var rect = new Rect(p.X - s / 2 - 2, p.Y - s / 2 - 2, s + 4, s + 4);
                switch (sp.Kind)
                {
                    case SupportKind.Fixed:
                        ctx.DrawRectangle(fill, null, rect);
                        break;
                    case SupportKind.Pinned:
                        ctx.DrawRectangle(soft, stroke, rect);
                        break;
                    case SupportKind.Roller:
                        ctx.DrawEllipse(soft, stroke, p, s / 2 + 2, s / 2 + 2);
                        break;
                    default:
                        ctx.DrawGeometry(soft, stroke, Poly([new(p.X, p.Y - 7), new(p.X + 7, p.Y), new(p.X, p.Y + 7), new(p.X - 7, p.Y)]));
                        break;
                }

                continue;
            }

            // Triângulo com o vértice no nó, apontando para −Z na tela.
            var d = new Vector(sp.Down.X, sp.Down.Y);
            var n = new Vector(-d.Y, d.X);
            var b = p + d * (s * 1.5);
            var tri = Poly([p, b + n * s, b - n * s]);
            switch (sp.Kind)
            {
                case SupportKind.Fixed:
                    ctx.DrawGeometry(fill, stroke, tri);
                    ctx.DrawLine(stroke, b + n * (s * 1.5) + d * 3, b - n * (s * 1.5) + d * 3);
                    break;
                case SupportKind.Pinned:
                    ctx.DrawGeometry(soft, stroke, tri);
                    break;
                case SupportKind.Roller:
                    ctx.DrawGeometry(soft, stroke, tri);
                    ctx.DrawLine(stroke, b + n * (s * 1.3) + d * 4, b - n * (s * 1.3) + d * 4);
                    break;
                default:
                    // Mola: zigue-zague abaixo do nó.
                    var pts = new List<Point> { p };
                    for (var i = 1; i <= 5; i++)
                        pts.Add(p + d * (i * 4) + n * (i % 2 == 0 ? -4 : 4));
                    pts.Add(p + d * 24);
                    for (var i = 0; i + 1 < pts.Count; i++)
                        ctx.DrawLine(stroke, pts[i], pts[i + 1]);
                    break;
            }
        }
    }

    private void DrawLabels(DrawingContext ctx, Frame f)
    {
        if (f.Labels.Count == 0)
            return;
        var brush = Brush("R.Text2", Colors.Gray);
        var face = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);
        foreach (var l in f.Labels)
        {
            var text = new FormattedText(l.Text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, 10.5, brush);
            ctx.DrawText(text, new Point(l.P.X + 5, l.P.Y - 15));
        }
    }

    /// <summary>Triedro dos eixos globais no canto inferior esquerdo, girando com a câmera.</summary>
    private void DrawTriad(DrawingContext ctx, double h)
    {
        var cam = _vm!.Camera;
        var o = new Point(40, h - 40);
        var face = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Bold);
        var axes = new (Vec3 Dir, string Name, Color Color)[]
        {
            (Vec3.UnitX, "X", Color.Parse("#FF5A5F")),
            (Vec3.UnitY, "Y", Color.Parse("#2FD07A")),
            (Vec3.UnitZ, "Z", Color.Parse("#3D8BFD")),
        };
        // Desenha primeiro os que apontam para longe do olho.
        foreach (var (dir, name, color) in axes.OrderBy(a => Vec3.Dot(a.Dir, cam.EyeDirection)))
        {
            var v = new Vector(Vec3.Dot(dir, cam.Right), -Vec3.Dot(dir, cam.Up)) * 26;
            var brush = new SolidColorBrush(color);
            if (v.Length < 3)
            {
                ctx.DrawEllipse(brush, null, o, 3, 3);
            }
            else
            {
                ctx.DrawLine(new Pen(brush, 2.2) { LineCap = PenLineCap.Round }, o, o + v);
            }

            var label = new FormattedText(name, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, 11, brush);
            var at = v.Length < 3 ? o + new Vector(5, -16) : o + v * 1.28 - new Vector(label.Width / 2, label.Height / 2);
            ctx.DrawText(label, at);
        }
    }

    /// <summary>Cubo de vistas no canto superior direito.</summary>
    private void DrawCube(DrawingContext ctx)
    {
        var cam = _vm!.Camera;
        var c = CubeCenter;
        var baseColor = Res("R.Bg3", Colors.DimGray);
        var accent = Res("R.Accent", Colors.Red);
        var stroke = new Pen(Brush("R.Line2", Colors.Gray), 1) { LineJoin = PenLineJoin.Round };
        var textBrush = Brush("R.Text2", Colors.Gray);
        var face = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Bold);
        var l = Localizer.Instance;

        foreach (var f in ViewCube.Faces(cam, c, CubeSize))
        {
            var hover = _cubeHover is { } o && o.NameKey == f.Orientation.NameKey;
            var color = hover ? Mix(baseColor, accent, 0.45) : Shade(Mix(baseColor, Colors.White, 0.12), f.Shade);
            var geo = Poly(f.Points.Select(P).ToArray());
            ctx.DrawGeometry(new SolidColorBrush(color), stroke, geo);
            if (Vec3.Dot(f.Normal, cam.EyeDirection) < 0.35)
                continue;
            var text = new FormattedText(l[f.Orientation.NameKey], l.Culture, FlowDirection.LeftToRight, face, 8.5, textBrush);
            if (text.Width > CubeSize * 0.95)
                continue;
            ctx.DrawText(text, P(f.Center) - new Vector(text.Width / 2, text.Height / 2));
        }

        if (_cubeHover is { } h && h.NameKey.StartsWith("orient.iso", StringComparison.Ordinal))
        {
            var corner = ViewCube.Corners(cam, c, CubeSize).FirstOrDefault(x => x.Orientation.NameKey == h.NameKey);
            ctx.DrawEllipse(new SolidColorBrush(accent), null, P(corner.Point), 4, 4);
        }
    }

    // Mouse

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_vm is null)
            return;
        Focus();
        var point = e.GetCurrentPoint(this);
        var pos = point.Position;
        var props = point.Properties;

        if (props.IsLeftButtonPressed && _vm.CanOrbit && ViewCube.HitTest(_vm.Camera, CubeCenter, CubeSize, V(pos)) is { } o)
        {
            _vm.SetOrientation(o);
            e.Handled = true;
            return;
        }

        if (props.IsMiddleButtonPressed && e.ClickCount == 2)
        {
            _vm.FitAll();
            e.Handled = true;
            return;
        }

        _drag = props.IsMiddleButtonPressed
            ? (e.KeyModifiers.HasFlag(KeyModifiers.Shift) && _vm.CanOrbit ? DragMode.Orbit : DragMode.Pan)
            : props.IsRightButtonPressed && _vm.CanOrbit ? DragMode.Orbit : DragMode.None;
        if (_drag != DragMode.None)
        {
            _last = pos;
            e.Pointer.Capture(this);
            e.Handled = true;
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_vm is null)
            return;
        var pos = e.GetPosition(this);
        if (_drag != DragMode.None && _last is { } last)
        {
            var d = pos - last;
            _last = pos;
            if (_drag == DragMode.Pan)
                _vm.Pan(d.X, d.Y);
            else
                _vm.Orbit(d.X, d.Y);
        }

        var cube = _vm.CanOrbit ? ViewCube.HitTest(_vm.Camera, CubeCenter, CubeSize, V(pos)) : null;
        if (cube?.NameKey != _cubeHover?.NameKey)
        {
            _cubeHover = cube;
            InvalidateVisual();
        }

        _vm.PointerMoved(V(pos), _drag == DragMode.None && cube is null ? _frame : null);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_drag == DragMode.None)
            return;
        _drag = DragMode.None;
        _last = null;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _cubeHover = null;
        _vm?.PointerLeft();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        _vm?.Wheel(e.Delta.Y, V(e.GetPosition(this)));
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_vm is null)
            return;
        if (e.Key == Key.P && e.KeyModifiers == KeyModifiers.None)
        {
            _vm.ToggleProjection();
            e.Handled = true;
        }
    }

    // Auxiliares

    private static Point P(Vec2 v) => new(v.X, v.Y);

    private static Vec2 V(Point p) => new(p.X, p.Y);

    private static StreamGeometry Poly(IReadOnlyList<Point> pts)
    {
        var g = new StreamGeometry();
        using var c = g.Open();
        c.BeginFigure(pts[0], true);
        for (var i = 1; i < pts.Count; i++)
            c.LineTo(pts[i]);
        c.EndFigure(true);
        return g;
    }

    private static StreamGeometry Polygon(FacePrim face)
    {
        var g = new StreamGeometry();
        using var c = g.Open();
        c.SetFillRule(FillRule.EvenOdd);
        AddFigure(c, face.Points);
        if (face.Holes is { } holes)
        {
            foreach (var hole in holes)
                AddFigure(c, hole);
        }

        return g;
    }

    private static void AddFigure(StreamGeometryContext c, Vec2[] pts)
    {
        c.BeginFigure(P(pts[0]), true);
        for (var i = 1; i < pts.Length; i++)
            c.LineTo(P(pts[i]));
        c.EndFigure(true);
    }

    private Color Res(string key, Color fallback)
    {
        if (this.TryFindResource(key, ActualThemeVariant, out var value))
        {
            if (value is Color c)
                return c;
            if (value is ISolidColorBrush b)
                return b.Color;
        }

        return fallback;
    }

    private IBrush Brush(string key, Color fallback) => new SolidColorBrush(Res(key, fallback));

    private static Color Shade(Color c, double shade)
    {
        var k = Math.Clamp(shade, 0, 1.2);
        return Avalonia.Media.Color.FromArgb(c.A, ClampByte(c.R * k), ClampByte(c.G * k), ClampByte(c.B * k));
    }

    private static Color Mix(Color a, Color b, double t) => Avalonia.Media.Color.FromArgb(
        ClampByte(a.A + (b.A - a.A) * t), ClampByte(a.R + (b.R - a.R) * t), ClampByte(a.G + (b.G - a.G) * t), ClampByte(a.B + (b.B - a.B) * t));

    private static byte ClampByte(double v) => (byte)Math.Clamp(Math.Round(v), 0, 255);
}
