using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Reacao.App.Views.Controls;
using Reacao.Editor.Scene;
using static Reacao.App.Views.Controls.GlRenderer;

namespace Reacao.App.Modules.Ligacoes;

/// <summary>
/// Vista 3D da ligação pela placa de vídeo (ADR 0020, decisão 2): as chapas com profundidade por pixel, arestas e
/// antisserrilhado, e as barras como eixos grossos. Arrastar com o botão esquerdo ou direito gira, com o do meio
/// arrasta, a roda aproxima e o duplo clique enquadra. Fica por cima da <see cref="ConnectionPiecesView"/> (Skia), que
/// volta a aparecer se o OpenGL não sobe ou está desligado nas preferências.
/// </summary>
public sealed class ConnectionGlView : OpenGlControlBase, Avalonia.Rendering.ICustomHitTest
{
    public static readonly StyledProperty<ConnectionPieces?> PiecesProperty =
        AvaloniaProperty.Register<ConnectionGlView, ConnectionPieces?>(nameof(Pieces));

    private readonly Camera _camera = new();
    private GlRenderer? _gl;
    private bool _failed;
    private bool _needsFit = true;
    private SceneMesh? _mesh;
    private ConnectionPieces? _meshOf;
    private Point? _last;
    private bool _pan;

    public ConnectionGlView()
    {
        _camera.SetOrientation(ViewOrientation.Isometric);
        Cursor = new Cursor(StandardCursorType.SizeAll);
        ActualThemeVariantChanged += (_, _) => RequestNextFrameRendering();
    }

    public ConnectionPieces? Pieces
    {
        get => GetValue(PiecesProperty);
        set => SetValue(PiecesProperty, value);
    }

    /// <summary>Peça clicada (clique sem arrastar): vai para a aba Resultados da janela.</summary>
    public static readonly StyledProperty<int?> PickedPartProperty =
        AvaloniaProperty.Register<ConnectionGlView, int?>(nameof(PickedPart), defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

    public int? PickedPart
    {
        get => GetValue(PickedPartProperty);
        set => SetValue(PickedPartProperty, value);
    }

    private Point? _down;

    public bool HitTest(Point point) => new Rect(Bounds.Size).Contains(point);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PiecesProperty)
        {
            // Reenquadra só quando a geometria muda (outra ligação), não ao pintar ou destacar uma peça.
            _needsFit |= !ReferenceEquals((change.OldValue as ConnectionPieces)?.Plates, (change.NewValue as ConnectionPieces)?.Plates);
            RequestNextFrameRendering();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        GpuView.AllowedChanged += OnAllowedChanged;
        OnAllowedChanged();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        GpuView.AllowedChanged -= OnAllowedChanged;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnAllowedChanged()
    {
        // A preferência é global e pode mudar em outra thread (testes em paralelo, outra janela): a vista se ajusta na sua.
        if (!CheckAccess())
        {
            Dispatcher.Post(OnAllowedChanged);
            return;
        }

        IsVisible = GpuView.Allowed && !_failed;
        RequestNextFrameRendering();
    }

    protected override void OnOpenGlInit(GlInterface gl)
    {
        base.OnOpenGlInit(gl);
        try
        {
            _gl = new GlRenderer(gl, GlVersion.Type == GlProfileType.OpenGLES);
        }
        catch (Exception ex) when (ex is InvalidOperationException or EntryPointNotFoundException or ArgumentException)
        {
            System.Diagnostics.Trace.WriteLine("Vista OpenGL da ligação desligada: " + ex.Message);
            _failed = true;
            Avalonia.Threading.Dispatcher.UIThread.Post(() => IsVisible = false);
        }
    }

    protected override void OnOpenGlDeinit(GlInterface gl)
    {
        _gl?.Dispose();
        _gl = null;
        base.OnOpenGlDeinit(gl);
    }

    protected override void OnOpenGlLost()
    {
        _gl = null;
        base.OnOpenGlLost();
    }

    private static Vec3 V(Reacao.Core.Model.Vector3 v) => new(v.X, v.Y, v.Z);

    protected override void OnOpenGlRender(GlInterface gl, int fb)
    {
        var (w, h) = (Bounds.Width, Bounds.Height);
        var scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var (pw, ph) = ((int)Math.Max(1, Math.Round(w * scaling)), (int)Math.Max(1, Math.Round(h * scaling)));
        var canvas = Res("R.Canvas", Color.FromRgb(0x14, 0x17, 0x1C));
        if (_gl is not { } g || w <= 0 || h <= 0)
            return;

        var pieces = Pieces ?? ConnectionPieces.Empty;
        if (_mesh is null || !ReferenceEquals(_meshOf, pieces))
        {
            // Com a malha de elementos finitos, cada casca é um grupo (id = posição na lista) pintado pela fração dela.
            _mesh = SceneMesh.FromPolygons(pieces.FemFaces is { } fem
                ? fem.Select((f, i) => (i, (IReadOnlyList<Vec3>)f.Corners.Select(V).ToArray()))
                : pieces.Plates.Concat(pieces.Steel).Concat(pieces.Welds).SelectMany(s => s.Faces.Where(f => f.Length >= 3).Select(f => (s.Part, (IReadOnlyList<Vec3>)f.Select(V).ToArray()))),
                pieces.Members.Select((m, i) => new MeshLine(i, LineKind.Member, V(m.From), V(m.To))));
            _meshOf = pieces;
        }

        if (_needsFit && !_mesh.Bounds.IsEmpty)
        {
            _camera.Fit(_mesh.Bounds, w, h, 0.12);
            _needsFit = false;
        }

        var plate = Pack(Res("R.Accent", Colors.IndianRed));
        var steel = Pack(Res("R.Steel", Colors.LightSlateGray));
        var colors = new uint[_mesh.VertexCount];
        Array.Fill(colors, plate);
        // Barras com o perfil e parafusos em cor de aço; ids das chapas e dos sólidos de aço não se repetem.
        var steelIds = pieces.Steel.Select(s => s.Part).ToHashSet();
        foreach (var gr in _mesh.Groups.Where(gr => steelIds.Contains(gr.Id)))
            Array.Fill(colors, steel, gr.First, gr.Count);
        var weldIds = pieces.Welds.Select(s => s.Part).ToHashSet();
        foreach (var gr in _mesh.Groups.Where(gr => weldIds.Contains(gr.Id)))
            Array.Fill(colors, Pack(ConnectionPieces.WeldColor), gr.First, gr.Count);
        if (pieces.Utilization is { } used)
        {
            foreach (var gr in _mesh.Groups.Where(gr => used.ContainsKey(gr.Id)))
                Array.Fill(colors, Pack(ConnectionPieces.UtilizationColor(used[gr.Id])), gr.First, gr.Count);
        }

        foreach (var gr in _mesh.Groups.Where(gr => gr.Id == pieces.Selected))
            Array.Fill(colors, Pack(ConnectionPieces.SelectedColor), gr.First, gr.Count);
        if (pieces.FemFaces is { } femFaces)
        {
            foreach (var gr in _mesh.Groups)
                Array.Fill(colors, Pack(ConnectionPieces.FemColor(femFaces[gr.Id].Fraction)), gr.First, gr.Count);
        }
        g.SetMesh(_mesh);
        g.SetColors(colors);

        var lines = new LineBatch();
        foreach (var l in _mesh.Lines)
            lines.Add(l.A, l.B, steel, 6);

        var mvp = _camera.ViewProjection(w, h, _mesh.Origin, _mesh.Bounds);
        var light = (_camera.EyeDirection + _camera.Up * 0.6 - _camera.Right * 0.4).Normalized();
        g.Render(fb, pw, ph, (float)scaling, mvp, light, canvas, Res("R.SteelEdge", Colors.Black), lines, [], _mesh.Origin);
    }

    // Mouse

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var p = e.GetCurrentPoint(this);
        if (p.Properties.IsMiddleButtonPressed && e.ClickCount == 2 || p.Properties.IsLeftButtonPressed && e.ClickCount == 2)
        {
            _needsFit = true;
            RequestNextFrameRendering();
            return;
        }

        _last = p.Position;
        _down = p.Properties.IsLeftButtonPressed ? p.Position : null;
        _pan = p.Properties.IsMiddleButtonPressed;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_last is not { } last)
            return;
        var p = e.GetPosition(this);
        var d = p - last;
        _last = p;
        if (_pan)
            _camera.Pan(d.X, d.Y, Bounds.Height);
        else
            _camera.Orbit(d.X, d.Y);
        RequestNextFrameRendering();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _last = null;
        e.Pointer.Capture(null);
        // Clique sem arrastar (até 3 pixels) escolhe a peça sob o cursor; girar a vista não muda a escolha.
        var at = e.GetPosition(this);
        if (_down is { } down && Math.Abs(at.X - down.X) + Math.Abs(at.Y - down.Y) <= 3 && Pieces is { FemFaces: null } pieces)
        {
            var (o, d) = _camera.Ray(new Vec2(at.X, at.Y), Bounds.Width, Bounds.Height);
            PickedPart = pieces.PartAt(new Reacao.Core.Model.Vector3(o.X, o.Y, o.Z), new Reacao.Core.Model.Vector3(d.X, d.Y, d.Z));
        }

        _down = null;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var at = e.GetPosition(this);
        _camera.Zoom(Math.Pow(0.85, e.Delta.Y), new Vec2(at.X, at.Y), Bounds.Width, Bounds.Height);
        RequestNextFrameRendering();
        e.Handled = true;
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
}
