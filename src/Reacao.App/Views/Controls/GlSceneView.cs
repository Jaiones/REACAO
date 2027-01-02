using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.Styling;
using Reacao.App.ViewModels.Panes;
using Reacao.Editor.Scene;

namespace Reacao.App.Views.Controls;

/// <summary>
/// Vista OpenGL (pedido do João, 19/12: peças sumindo atrás das malhas). Fica por baixo do <see cref="ModelViewport"/>
/// e desenha os corpos com profundidade por pixel: barras em perfil (com quinas vivas e curvas lisas), cascas, sólidos,
/// mapas de resultado, grade, máscara DWG e lajes. Os símbolos, textos, cargas e resultados em linha continuam no
/// Skia, por cima. Se o OpenGL não sobe, ou com a preferência desligada (<see cref="GpuView"/>), some e o Skia desenha
/// tudo, como antes.
/// </summary>
public sealed class GlSceneView : OpenGlControlBase
{
    private ViewDocumentViewModel? _vm;
    private GlRenderer? _gl;

    public GlSceneView()
    {
        IsHitTestVisible = false;
        IsVisible = GpuView.Allowed;
        ActualThemeVariantChanged += (_, _) => RequestNextFrameRendering();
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

    private bool _failed;

    /// <summary>Preferência mudou: mostra ou esconde a vista; escondida, o Skia volta a desenhar tudo.</summary>
    private void OnAllowedChanged()
    {
        // A preferência é global e pode mudar em outra thread (testes em paralelo, outra janela): a vista se ajusta na sua.
        if (!CheckAccess())
        {
            Dispatcher.Post(OnAllowedChanged);
            return;
        }

        IsVisible = GpuView.Allowed && !_failed;
        if (_vm is not null)
            _vm.GpuBodies = IsVisible && _gl is not null;
        RequestNextFrameRendering();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null)
        {
            _vm.Invalidated -= OnInvalidated;
            _vm.GpuBodies = false;
        }

        _vm = DataContext as ViewDocumentViewModel;
        if (_vm is not null)
        {
            _vm.Invalidated += OnInvalidated;
            _vm.GpuBodies = IsVisible && _gl is not null;
        }

        RequestNextFrameRendering();
    }

    private void OnInvalidated(object? sender, EventArgs e) => RequestNextFrameRendering();

    protected override void OnOpenGlInit(GlInterface gl)
    {
        base.OnOpenGlInit(gl);
        try
        {
            _gl = new GlRenderer(gl, GlVersion.Type == GlProfileType.OpenGLES);
        }
        catch (Exception ex) when (ex is InvalidOperationException or EntryPointNotFoundException or ArgumentException)
        {
            // Driver sem o que a vista precisa: o Skia segue desenhando tudo.
            System.Diagnostics.Trace.WriteLine("Vista OpenGL desligada: " + ex.Message);
            _gl = null;
            _failed = true;
            Avalonia.Threading.Dispatcher.UIThread.Post(() => IsVisible = false);
        }

        if (_vm is not null)
            _vm.GpuBodies = IsVisible && _gl is not null;
    }

    protected override void OnOpenGlDeinit(GlInterface gl)
    {
        _gl?.Dispose();
        _gl = null;
        if (_vm is not null)
            _vm.GpuBodies = false;
        base.OnOpenGlDeinit(gl);
    }

    protected override void OnOpenGlLost()
    {
        _gl = null;
        if (_vm is not null)
            _vm.GpuBodies = false;
        base.OnOpenGlLost();
    }

    protected override void OnOpenGlRender(GlInterface gl, int fb)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        var scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var (pw, ph) = ((int)Math.Max(1, Math.Round(w * scaling)), (int)Math.Max(1, Math.Round(h * scaling)));
        var canvas = Res("R.Canvas", Color.FromRgb(0x14, 0x17, 0x1C));
        if (_gl is not { } g || _vm is not { } vm || w <= 0 || h <= 0)
        {
            gl.BindFramebuffer(GlRenderer.FRAMEBUFFER, fb);
            gl.ClearColor(canvas.R / 255f, canvas.G / 255f, canvas.B / 255f, 1);
            gl.Clear(GlRenderer.COLOR_BUFFER_BIT);
            return;
        }

        var frame = vm.BuildFrame(w, h);
        var mesh = vm.SceneMesh(frame.Options);
        g.SetMesh(mesh);
        g.SetColors(MeshColors(vm, frame, mesh));

        var lines = new LineBatch();
        var fills = new List<uint>();
        var bounds = mesh.Bounds;
        AddGrid(lines, frame, ref bounds);
        AddUnderlay(lines, frame, ref bounds);
        AddUnderlayFaces(g, frame, mesh.Origin, ref bounds);
        AddMemberLines(lines, vm, frame, mesh);
        AddPlates(lines, fills, vm, frame, mesh.Origin);

        var cam = vm.Camera;
        var mvp = cam.ViewProjection(w, h, mesh.Origin, bounds);
        var light = (cam.EyeDirection + cam.Up * 0.6 - cam.Right * 0.4).Normalized();
        g.Render(fb, pw, ph, (float)scaling, mvp, light, canvas, Res("R.SteelEdge", Colors.Black), lines, fills, mesh.Origin);
    }

    // Cores

    private (object?, PickHit?, object, ThemeVariant?, object) _colorKey = default;
    private uint[] _colors = [];

    /// <summary>Cor de cada vértice da malha: tipo, camada, seleção e pré-seleção, refeita só quando um deles muda.</summary>
    private uint[] MeshColors(ViewDocumentViewModel vm, Frame f, SceneMesh mesh)
    {
        var selection = vm.Interaction.Selection;
        var key = ((object?)mesh, vm.Hover, (object)selection, (ThemeVariant?)ActualThemeVariant, (object)(f.MemberColors, vm.PieceMembers, vm.Display.PlateColorOverride));
        if (key.Equals(_colorKey) && _colors.Length == mesh.VertexCount)
            return _colors;
        _colorKey = key;
        var steel = Res("R.Steel", Colors.LightSlateGray);
        var concrete = Res("R.Concrete", Color.FromRgb(0xBD, 0xB8, 0xAE));
        var sel = Res("R.Selection", Colors.DodgerBlue);
        var shell = Res("R.Shell", Color.FromArgb(90, 61, 139, 253));
        var hover = vm.Hover;
        bool IsHover(PickKind k, int id) => hover is { } hv && hv.Kind == k && hv.Id == id;
        var colors = new uint[mesh.VertexCount];
        foreach (var gr in mesh.Groups)
        {
            Color c;
            switch (gr.Kind)
            {
                case FaceKind.Member:
                    var body = f.MemberColors.TryGetValue(gr.Id, out var lc) ? Color.FromUInt32(lc) : gr.Concrete ? concrete : steel;
                    if (vm.PieceMembers.Contains(gr.Id))
                        body = Mix(body, Colors.Black, 0.35); // peça: mais escura, o "negrito" com perfil
                    c = selection.Members.Contains(gr.Id) ? Mix(body, sel, IsHover(PickKind.Member, gr.Id) ? 0.95 : 0.8)
                        : IsHover(PickKind.Member, gr.Id) ? Mix(body, sel, 0.55) : body;
                    break;
                case FaceKind.Foundation:
                    c = concrete;
                    break;
                case FaceKind.Stair:
                    c = selection.Stairs.Contains(gr.Id) ? Mix(concrete, sel, 0.8) : IsHover(PickKind.Stair, gr.Id) ? Mix(concrete, sel, 0.55) : concrete;
                    break;
                case FaceKind.Slab:
                    var slab = vm.Display.PlateColorOverride?.TryGetValue(gr.Id, out var pc) == true ? Color.FromUInt32(pc) : concrete;
                    c = selection.Plates.Contains(gr.Id) ? Mix(slab, sel, 0.8) : IsHover(PickKind.Plate, gr.Id) ? Mix(slab, sel, 0.55) : slab;
                    break;
                default:
                    var kind = gr.Kind == FaceKind.Shell ? PickKind.Shell : PickKind.Solid;
                    var selected = gr.Kind == FaceKind.Shell ? selection.Shells.Contains(gr.Id) : selection.Solids.Contains(gr.Id);
                    var baseColor = gr.Color is { } fixedColor ? Color.FromUInt32(fixedColor) : shell;
                    c = selected ? Mix(baseColor, sel, 0.8) : IsHover(kind, gr.Id) ? Mix(baseColor, sel, 0.55) : baseColor;
                    break;
            }

            var packed = Pack(c);
            Array.Fill(colors, packed, gr.First, gr.Count);
        }

        return _colors = colors;
    }

    private static uint Pack(Color c) => GlRenderer.Pack(c);

    private static Color Mix(Color a, Color b, double t) => Color.FromArgb(
        B(a.A + (b.A - a.A) * t), B(a.R + (b.R - a.R) * t), B(a.G + (b.G - a.G) * t), B(a.B + (b.B - a.B) * t));

    private static byte B(double v) => (byte)Math.Clamp(Math.Round(v), 0, 255);

    private Color Res(string key, Color fallback)
    {
        if (this.TryFindResource(key, ActualThemeVariant, out var value))
        {
            if (value is Color c)
                return c;
            if (value is ISolidColorBrush b)
                return Color.FromArgb((byte)(b.Color.A * b.Opacity), b.Color.R, b.Color.G, b.Color.B);
        }

        return fallback;
    }

    // Linhas e lajes

    private void AddGrid(LineBatch lines, Frame f, ref Bounds3 bounds)
    {
        if (f.Grid.Count == 0)
            return;
        var minor = Pack(Res("R.Grid", Color.FromArgb(40, 128, 128, 128)));
        var major = Pack(Res("R.GridMajor", Color.FromArgb(70, 128, 128, 128)));
        foreach (var l in f.Grid)
        {
            if (l.World is not { } wl)
                continue;
            lines.Add(wl.A, wl.B, l.Kind == LineKind.GridMajor ? major : minor, 1);
            bounds = bounds.Include(wl.A).Include(wl.B);
        }
    }

    /// <summary>Máscara DWG: linhas finas e apagadas; branco e preto (cor 7 do AutoCAD) viram a cor neutra do tema.</summary>
    private void AddUnderlay(LineBatch lines, Frame f, ref Bounds3 bounds)
    {
        if (f.Underlay.Count == 0)
            return;
        var neutral = Res("R.Mute", Color.FromRgb(0x8A, 0x94, 0xA6));
        foreach (var u in f.Underlay)
        {
            var c = Color.FromRgb((byte)(u.Color >> 16), (byte)(u.Color >> 8), (byte)u.Color);
            if ((c.R > 225 && c.G > 225 && c.B > 225) || (c.R < 30 && c.G < 30 && c.B < 30))
                c = neutral;
            lines.Add(u.WA, u.WB, Pack(Color.FromArgb(178, c.R, c.G, c.B)), 1);
            bounds = bounds.Include(u.WA).Include(u.WB);
        }
    }

    private (object? Faces, double Opacity, Vec3 Origin) _facesKey;
    private uint[] _faceFills = [];
    private Bounds3? _faceBounds;

    /// <summary>
    /// IFC de fundo no 3D: os triângulos só se refazem quando as faces, a opacidade ou a origem mudam, e vão à placa de vídeo
    /// uma vez (girar a vista não refaz nada; antes eram refeitos e reenviados a cada quadro).
    /// </summary>
    private void AddUnderlayFaces(GlRenderer g, Frame f, Vec3 origin, ref Bounds3 bounds)
    {
        var u = f.Options.Underlay;
        var key = ((object?)u.Faces, u.FaceOpacity, origin);
        if (!key.Equals(_facesKey))
        {
            _facesKey = key;
            (_faceFills, _faceBounds) = FaceFills(u.Faces, u.FaceOpacity, origin);
        }

        g.SetBackground(_faceFills);
        if (_faceBounds is { } b)
            bounds = bounds.Include(b.Min).Include(b.Max);
    }

    /// <summary>Faces transparentes na cor da classe, em triângulos pelo plano de cada uma (posição, normal, cor), e a caixa delas.</summary>
    public static (uint[] Fills, Bounds3? Bounds) FaceFills(IReadOnlyList<UnderlayFace> faces, double opacity, Vec3 origin)
    {
        if (faces.Count == 0 || !(opacity > 0))
            return ([], null);
        var alpha = (byte)Math.Round(Math.Clamp(opacity, 0, 1) * 255);
        static uint F(double v) => BitConverter.SingleToUInt32Bits((float)v);
        var fills = new List<uint>();
        Bounds3? bounds = null;
        foreach (var face in faces)
        {
            var c = face.Points;
            // Normal de Newell (vale para contorno côncavo); face degenerada fica de fora.
            var n = new Vec3(0, 0, 0);
            for (var i = 0; i < c.Count; i++)
                n += Vec3.Cross(c[i], c[(i + 1) % c.Count]);
            if (n.Length < 1e-12)
                continue;
            n = n.Normalized();
            var color = Pack(Color.FromArgb(alpha, (byte)(face.Color >> 16), (byte)(face.Color >> 8), (byte)face.Color));
            IEnumerable<Vec3> corners;
            if (c.Count == 3)
                corners = c; // malha de triângulos (a maior parte de móveis e vidros): direto, sem recorte
            else
            {
                var e = (c[1] - c[0]).Length > 1e-12 ? (c[1] - c[0]).Normalized() : Vec3.Cross(n, new Vec3(0, 0, 1)).Normalized();
                var w = Vec3.Cross(n, e);
                var (flat, triangles) = Triangulator.Triangulate(c.Select(v => (Vec3.Dot(v - c[0], e), Vec3.Dot(v - c[0], w))).ToList(), []);
                corners = triangles.Select(k => c[0] + e * flat[k].U + w * flat[k].V);
            }

            foreach (var p in corners)
            {
                var q = p - origin;
                fills.AddRange([F(q.X), F(q.Y), F(q.Z), F(n.X), F(n.Y), F(n.Z), color]);
            }

            foreach (var p in c)
                bounds = bounds is { } b ? b.Include(p) : new Bounds3(p, p);
        }

        return ([.. fills], bounds);
    }

    /// <summary>Barras em linha (sem perfil), tirantes tracejados e fantasmas, com a profundidade certa.</summary>
    private void AddMemberLines(LineBatch lines, ViewDocumentViewModel vm, Frame f, SceneMesh mesh)
    {
        if (mesh.Lines.Count == 0)
            return;
        var sel = Res("R.Selection", Colors.DodgerBlue);
        var normal = Pack(Res("R.MemberLine", Colors.Gray));
        var ghost = Pack(Res("R.Ghost", Color.FromArgb(70, 128, 128, 128)));
        var selection = vm.Interaction.Selection;
        var hover = vm.Hover;
        var pixel = 1 / vm.Camera.Scale(f.Height); // metros por pixel no plano do alvo
        foreach (var l in mesh.Lines)
        {
            if (l.Kind == LineKind.Ghost)
            {
                lines.Add(l.A, l.B, ghost, 1);
                continue;
            }

            var isHover = hover is { Kind: PickKind.Member } hv && hv.Id == l.Id;
            var (color, width) = isHover ? (Pack(sel), 2.6f)
                : selection.Members.Contains(l.Id) ? (Pack(sel), 2.2f)
                : f.MemberColors.TryGetValue(l.Id, out var lc) ? (Pack(Color.FromUInt32(lc)), 1.8f)
                : (normal, 1.6f);
            if (vm.PieceMembers.Contains(l.Id))
                width *= 2;
            if (l.Kind != LineKind.Tie)
            {
                lines.Add(l.A, l.B, color, width);
                continue;
            }

            // Tirante: traços de 5 px e vãos de 3,5 px (no plano do alvo), como no Skia.
            var d = l.B - l.A;
            var len = d.Length;
            var step = 8.5 * pixel;
            if (len < 1e-9 || len / step > 4000)
            {
                lines.Add(l.A, l.B, color, width);
                continue;
            }

            var u = d / len;
            for (var s = 0.0; s < len; s += step)
                lines.Add(l.A + u * s, l.A + u * Math.Min(len, s + 5 * pixel), color, width);
        }
    }

    /// <summary>Lajes como objeto (preenchimento leve e contorno) e a malha delas com o botão Malha.</summary>
    private void AddPlates(LineBatch lines, List<uint> fills, ViewDocumentViewModel vm, Frame f, Vec3 origin)
    {
        var range = f.Options.Range;
        var shell = Res("R.Shell", Color.FromArgb(90, 61, 139, 253));
        var sel = Res("R.Selection", Colors.DodgerBlue);
        var tendon = Pack(Res("R.Warn", Colors.Orange));
        var meshColor = Pack(Color.FromArgb(120, 255, 255, 255));
        foreach (var e in f.Options.PlateMesh)
            for (var i = 0; i < e.Count; i++)
                lines.Add(e[i], e[(i + 1) % e.Count], meshColor, 0.8f);

        foreach (var p in vm.Scene.Plates)
        {
            if (p.Corners.Count < 3 || (range is not null && !p.Corners.All(range.Contains)))
                continue;
            var selected = vm.Interaction.Selection.Plates.Contains(p.Id);
            var hovered = vm.Hover is { Kind: PickKind.Plate } hv && hv.Id == p.Id;
            var plain = vm.Display.PlateColorOverride?.TryGetValue(p.Id, out var pc) == true ? Color.FromArgb(150, (byte)(pc >> 16), (byte)(pc >> 8), (byte)pc) : shell;
            var fill = selected ? Color.FromArgb(110, sel.R, sel.G, sel.B) : hovered ? Color.FromArgb(70, sel.R, sel.G, sel.B) : plain;
            var edge = selected ? Pack(sel) : Pack(Color.FromArgb(220, shell.R, shell.G, shell.B));
            // A camada contínua da laje (a capa, ou a espessura toda) no lugar dela; com mapa, em linha ou na parede, só o plano.
            var slab = f.Map is null && f.Options.ShowProfiles ? p.Drawing : null;
            IReadOnlyList<Vec3> Lift(IReadOnlyList<Vec3> loop) => slab is null ? loop : [.. loop.Select(v => v + slab.ToTop)];
            var c = Lift(p.Corners);
            var openings = p.Openings.Where(h => h.Count >= 3).Select(Lift).ToList();
            for (var i = 0; i < c.Count; i++)
                lines.Add(c[i], c[(i + 1) % c.Count], edge, selected ? 2.2f : 1.4f);
            foreach (var t in p.Drawing?.Tendons ?? [])
                for (var i = 0; i + 1 < t.Count; i++)
                    lines.Add(t[i], t[i + 1], tendon, 1.6f);
            foreach (var h in openings)
            {
                for (var i = 0; i < h.Count; i++)
                    lines.Add(h[i], h[(i + 1) % h.Count], edge, 1.4f);
                if (h.Count == 4)
                {
                    lines.Add(h[0], h[2], edge, 1f);
                    lines.Add(h[1], h[3], edge, 1f);
                }
            }
            // Com mapa, a laje já aparece em cores pela malha dela; o véu no mesmo plano só listraria por cima.
            if (f.Map is not null)
                continue;
            var n = Vec3.Cross(c[1] - c[0], c[2] - c[0]).Normalized();
            static uint F(double v) => BitConverter.SingleToUInt32Bits((float)v);
            // Pelo recorte de orelhas no plano da laje, para as aberturas ficarem vazadas.
            var u = (c[1] - c[0]).Normalized();
            var w = Vec3.Cross(n, u);
            (double U, double V) Flat(Vec3 v) => (Vec3.Dot(v - c[0], u), Vec3.Dot(v - c[0], w));
            var (flat, triangles) = Triangulator.Triangulate(c.Select(Flat).ToList(),
                openings.Select(h => (IReadOnlyList<(double U, double V)>)h.Select(Flat).ToList()).ToList());
            void Vertex(Vec3 v, Vec3 normal)
            {
                var q = v - origin;
                fills.AddRange([F(q.X), F(q.Y), F(q.Z), F(normal.X), F(normal.Y), F(normal.Z), Pack(fill)]);
            }

            foreach (var k in triangles)
                Vertex(c[0] + u * flat[k].U + w * flat[k].V, n);
            if (slab is null)
                continue;
            // Lados da camada, para a espessura aparecer.
            foreach (var loop in openings.Prepend(c))
            {
                for (var i = 0; i < loop.Count; i++)
                {
                    var (a, b) = (loop[i], loop[(i + 1) % loop.Count]);
                    var (a1, b1) = (a - slab.Up * slab.Layer, b - slab.Up * slab.Layer);
                    var side = Vec3.Cross(b - a, slab.Up).Normalized();
                    lines.Add(a1, b1, edge, 1f);
                    foreach (var v in new[] { a, b, b1, a, b1, a1 })
                        Vertex(v, side);
                }
            }
        }
    }
}
