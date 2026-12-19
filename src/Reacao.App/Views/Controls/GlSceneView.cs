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
/// Skia, por cima. Se o OpenGL não sobe (ou com REACAO_SKIA=1), some e o Skia desenha tudo, como antes.
/// </summary>
public sealed class GlSceneView : OpenGlControlBase
{
    private ViewDocumentViewModel? _vm;
    private Gl? _gl;

    public GlSceneView()
    {
        IsHitTestVisible = false;
        IsVisible = Environment.GetEnvironmentVariable("REACAO_SKIA") != "1";
        ActualThemeVariantChanged += (_, _) => RequestNextFrameRendering();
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
            _vm.GpuBodies = _gl is not null;
        }

        RequestNextFrameRendering();
    }

    private void OnInvalidated(object? sender, EventArgs e) => RequestNextFrameRendering();

    protected override void OnOpenGlInit(GlInterface gl)
    {
        base.OnOpenGlInit(gl);
        try
        {
            _gl = new Gl(gl, GlVersion.Type == GlProfileType.OpenGLES);
        }
        catch (Exception ex) when (ex is InvalidOperationException or EntryPointNotFoundException or ArgumentException)
        {
            // Driver sem o que a vista precisa: o Skia segue desenhando tudo.
            System.Diagnostics.Trace.WriteLine("Vista OpenGL desligada: " + ex.Message);
            _gl = null;
            Avalonia.Threading.Dispatcher.UIThread.Post(() => IsVisible = false);
        }

        if (_vm is not null)
            _vm.GpuBodies = _gl is not null;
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
            gl.BindFramebuffer(Gl.FRAMEBUFFER, fb);
            gl.ClearColor(canvas.R / 255f, canvas.G / 255f, canvas.B / 255f, 1);
            gl.Clear(Gl.COLOR_BUFFER_BIT);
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
        var key = ((object?)mesh, vm.Hover, (object)selection, (ThemeVariant?)ActualThemeVariant, (object)f.MemberColors);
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
                    c = selection.Members.Contains(gr.Id) ? Mix(body, sel, IsHover(PickKind.Member, gr.Id) ? 0.95 : 0.8)
                        : IsHover(PickKind.Member, gr.Id) ? Mix(body, sel, 0.55) : body;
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

    private static uint Pack(Color c) => c.R | ((uint)c.G << 8) | ((uint)c.B << 16) | ((uint)c.A << 24);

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
            var fill = selected ? Color.FromArgb(110, sel.R, sel.G, sel.B) : hovered ? Color.FromArgb(70, sel.R, sel.G, sel.B) : shell;
            var edge = selected ? Pack(sel) : Pack(Color.FromArgb(220, shell.R, shell.G, shell.B));
            var c = p.Corners;
            for (var i = 0; i < c.Count; i++)
                lines.Add(c[i], c[(i + 1) % c.Count], edge, selected ? 2.2f : 1.4f);
            // Com mapa, a laje já aparece em cores pela malha dela; o véu no mesmo plano só listraria por cima.
            if (f.Map is not null)
                continue;
            var n = Vec3.Cross(c[1] - c[0], c[2] - c[0]).Normalized();
            static uint F(double v) => BitConverter.SingleToUInt32Bits((float)v);
            for (var i = 1; i + 1 < c.Count; i++)
            {
                foreach (var v in new[] { c[0], c[i], c[i + 1] })
                {
                    var q = v - origin;
                    fills.AddRange([F(q.X), F(q.Y), F(q.Z), F(n.X), F(n.Y), F(n.Z), Pack(fill)]);
                }
            }

        }
    }

    /// <summary>Linhas da vista para o OpenGL: pontas no mundo, cor RGBA e largura em pixels (DIP).</summary>
    internal sealed class LineBatch
    {
        public readonly List<(Vec3 A, Vec3 B, uint Color, float Width)> Items = [];

        public void Add(Vec3 a, Vec3 b, uint color, float width) => Items.Add((a, b, color, width));
    }

    /// <summary>
    /// Recursos e chamadas do OpenGL (ES 3.0 no ANGLE do Windows, 3.3 core no resto). As funções que o
    /// <see cref="GlInterface"/> do Avalonia não expõe vêm do driver pelo endereço.
    /// </summary>
    private sealed class Gl : IDisposable
    {
        public const int FRAMEBUFFER = 0x8D40;
        public const int COLOR_BUFFER_BIT = 0x4000;
        private const int DEPTH_BUFFER_BIT = 0x0100;
        private const int ARRAY_BUFFER = 0x8892;
        private const int STATIC_DRAW = 0x88E4;
        private const int STREAM_DRAW = 0x88E0;
        private const int FLOAT = 0x1406;
        private const int UNSIGNED_BYTE = 0x1401;
        private const int TRIANGLES = 0x0004;
        private const int DEPTH_TEST = 0x0B71;
        private const int BLEND = 0x0BE2;
        private const int SRC_ALPHA = 0x0302;
        private const int ONE_MINUS_SRC_ALPHA = 0x0303;
        private const int LEQUAL = 0x0203;
        private const int READ_FRAMEBUFFER = 0x8CA8;
        private const int DRAW_FRAMEBUFFER = 0x8CA9;
        private const int RENDERBUFFER = 0x8D41;
        private const int COLOR_ATTACHMENT0 = 0x8CE0;
        private const int DEPTH_ATTACHMENT = 0x8D00;
        private const int STENCIL_ATTACHMENT = 0x8D20;
        private const int RGBA8 = 0x8058;
        private const int DEPTH24_STENCIL8 = 0x88F0;
        private const int FRAMEBUFFER_COMPLETE = 0x8CD5;
        private const int NEAREST = 0x2600;
        private const int MAX_SAMPLES = 0x8D57;
        private const int VERTEX_SHADER = 0x8B31;
        private const int FRAGMENT_SHADER = 0x8B30;

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void UniformMatrix4fvProc(int location, int count, byte transpose, float[] value);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void Uniform2fProc(int location, float x, float y);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void Uniform3fProc(int location, float x, float y, float z);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void Uniform4fProc(int location, float x, float y, float z, float w);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void BlendFuncProc(int sfactor, int dfactor);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void VertexAttribDivisorProc(int index, int divisor);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void DrawArraysInstancedProc(int mode, int first, int count, int instances);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void RenderbufferStorageMultisampleProc(int target, int samples, int format, int width, int height);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void GetIntegervProc(int name, int[] data);

        private readonly GlInterface _gl;
        private readonly UniformMatrix4fvProc _uniformMatrix4fv;
        private readonly Uniform2fProc _uniform2f;
        private readonly Uniform3fProc _uniform3f;
        private readonly Uniform4fProc _uniform4f;
        private readonly BlendFuncProc _blendFunc;
        private readonly VertexAttribDivisorProc _divisor;
        private readonly DrawArraysInstancedProc _drawInstanced;
        private readonly RenderbufferStorageMultisampleProc? _storageMultisample;
        private readonly int _maxSamples;

        private readonly int _litProgram;
        private readonly int _lineProgram;
        private readonly int _meshVao;
        private readonly int _meshVbo;
        private readonly int _colorVbo;
        private readonly int _edgeVao;
        private readonly int _edgeVbo;
        private readonly int _lineVao;
        private readonly int _lineVbo;
        private readonly int _fillVao;
        private readonly int _fillVbo;
        private readonly int _cornerVbo;

        private int _msFbo;
        private int _msColor;
        private int _msDepth;
        private (int W, int H) _msSize;

        private SceneMesh? _mesh;
        private uint[]? _colors;
        private int _edgeCount;

        public Gl(GlInterface gl, bool es)
        {
            _gl = gl;
            _uniformMatrix4fv = Proc<UniformMatrix4fvProc>("glUniformMatrix4fv");
            _uniform2f = Proc<Uniform2fProc>("glUniform2f");
            _uniform3f = Proc<Uniform3fProc>("glUniform3f");
            _uniform4f = Proc<Uniform4fProc>("glUniform4f");
            _blendFunc = Proc<BlendFuncProc>("glBlendFunc");
            _divisor = Proc<VertexAttribDivisorProc>("glVertexAttribDivisor");
            _drawInstanced = Proc<DrawArraysInstancedProc>("glDrawArraysInstanced");
            _storageMultisample = gl.GetProcAddress("glRenderbufferStorageMultisample") is var p && p != IntPtr.Zero
                ? Marshal.GetDelegateForFunctionPointer<RenderbufferStorageMultisampleProc>(p)
                : null;
            var getIntegerv = Proc<GetIntegervProc>("glGetIntegerv");
            var max = new int[1];
            getIntegerv(MAX_SAMPLES, max);
            _maxSamples = Math.Clamp(max[0], 0, 4);

            var header = es ? "#version 300 es\nprecision highp float;\n" : "#version 330 core\n";
            _litProgram = Program(header + LitVertex, header + LitFragment, ["aPos", "aNormal", "aColor"]);
            _lineProgram = Program(header + LineVertex, header + FlatFragment, ["aCorner", "aA", "aB", "aColor", "aWidth"]);

            _meshVbo = gl.GenBuffer();
            _colorVbo = gl.GenBuffer();
            _meshVao = gl.GenVertexArray();
            gl.BindVertexArray(_meshVao);
            gl.BindBuffer(ARRAY_BUFFER, _meshVbo);
            Attrib(0, 3, FLOAT, false, 24, 0);
            Attrib(1, 3, FLOAT, false, 24, 12);
            gl.BindBuffer(ARRAY_BUFFER, _colorVbo);
            Attrib(2, 4, UNSIGNED_BYTE, true, 4, 0);

            _fillVbo = gl.GenBuffer();
            _fillVao = gl.GenVertexArray();
            gl.BindVertexArray(_fillVao);
            gl.BindBuffer(ARRAY_BUFFER, _fillVbo);
            Attrib(0, 3, FLOAT, false, 28, 0);
            Attrib(1, 3, FLOAT, false, 28, 12);
            Attrib(2, 4, UNSIGNED_BYTE, true, 28, 24);

            // Linha larga: seis cantos de um retângulo (dois triângulos) repetidos para cada segmento (instância).
            _cornerVbo = gl.GenBuffer();
            Upload(_cornerVbo, new float[] { 0, -1, 1, -1, 1, 1, 0, -1, 1, 1, 0, 1 }, STATIC_DRAW);
            (_edgeVao, _edgeVbo) = LineVao();
            (_lineVao, _lineVbo) = LineVao();
            gl.BindVertexArray(0);
        }

        private T Proc<T>(string name) where T : Delegate
        {
            var p = _gl.GetProcAddress(name);
            if (p == IntPtr.Zero)
                throw new EntryPointNotFoundException(name);
            return Marshal.GetDelegateForFunctionPointer<T>(p);
        }

        private void Attrib(int index, int size, int type, bool normalized, int stride, int offset)
        {
            _gl.VertexAttribPointer(index, size, type, normalized ? 1 : 0, stride, offset);
            _gl.EnableVertexAttribArray(index);
        }

        /// <summary>Segmento por instância: pontas (6 floats), cor (4 bytes) e largura (1 float) = 32 bytes.</summary>
        private (int Vao, int Vbo) LineVao()
        {
            var vao = _gl.GenVertexArray();
            var vbo = _gl.GenBuffer();
            _gl.BindVertexArray(vao);
            _gl.BindBuffer(ARRAY_BUFFER, _cornerVbo);
            Attrib(0, 2, FLOAT, false, 8, 0);
            _gl.BindBuffer(ARRAY_BUFFER, vbo);
            Attrib(1, 3, FLOAT, false, 32, 0);
            Attrib(2, 3, FLOAT, false, 32, 12);
            Attrib(3, 4, UNSIGNED_BYTE, true, 32, 24);
            Attrib(4, 1, FLOAT, false, 32, 28);
            for (var i = 1; i <= 4; i++)
                _divisor(i, 1);
            return (vao, vbo);
        }

        private int Program(string vertex, string fragment, string[] attributes)
        {
            var vs = _gl.CreateShader(VERTEX_SHADER);
            if (_gl.CompileShaderAndGetError(vs, vertex) is { Length: > 0 } ve)
                throw new InvalidOperationException("Sombreador de vértices: " + ve);
            var fs = _gl.CreateShader(FRAGMENT_SHADER);
            if (_gl.CompileShaderAndGetError(fs, fragment) is { Length: > 0 } fe)
                throw new InvalidOperationException("Sombreador de fragmentos: " + fe);
            var program = _gl.CreateProgram();
            _gl.AttachShader(program, vs);
            _gl.AttachShader(program, fs);
            for (var i = 0; i < attributes.Length; i++)
                _gl.BindAttribLocationString(program, i, attributes[i]);
            if (_gl.LinkProgramAndGetError(program) is { Length: > 0 } le)
                throw new InvalidOperationException("Programa: " + le);
            _gl.DeleteShader(vs);
            _gl.DeleteShader(fs);
            return program;
        }

        private void Upload(int vbo, Array data, int usage)
        {
            _gl.BindBuffer(ARRAY_BUFFER, vbo);
            var handle = GCHandle.Alloc(data, GCHandleType.Pinned);
            try
            {
                _gl.BufferData(ARRAY_BUFFER, Buffer.ByteLength(data), handle.AddrOfPinnedObject(), usage);
            }
            finally
            {
                handle.Free();
            }
        }

        public void SetMesh(SceneMesh mesh)
        {
            if (ReferenceEquals(mesh, _mesh))
                return;
            _mesh = mesh;
            _colors = null;
            Upload(_meshVbo, mesh.Triangles, STATIC_DRAW);
            _edgeCount = mesh.Edges.Length / 6;
            var edges = new float[_edgeCount * 8];
            var bits = MemoryMarshal.Cast<float, uint>(edges.AsSpan());
            for (var i = 0; i < _edgeCount; i++)
            {
                Array.Copy(mesh.Edges, i * 6, edges, i * 8, 6);
                bits[i * 8 + 6] = 0xFFFFFFFF; // branco: a cor vem do uniforme uTint
                edges[i * 8 + 7] = 0.8f;
            }

            Upload(_edgeVbo, edges, STATIC_DRAW);
        }

        public void SetColors(uint[] colors)
        {
            if (ReferenceEquals(colors, _colors))
                return;
            _colors = colors;
            Upload(_colorVbo, colors, STATIC_DRAW);
        }

        /// <summary>Multiamostragem (4×) para bordas lisas; sem ela, desenha direto no quadro do Avalonia.</summary>
        private bool BindTarget(int fb, int w, int h)
        {
            if (_storageMultisample is null || _maxSamples < 2)
            {
                _gl.BindFramebuffer(FRAMEBUFFER, fb);
                return false;
            }

            if (_msFbo == 0 || _msSize != (w, h))
            {
                DeleteTarget();
                _msFbo = _gl.GenFramebuffer();
                _msColor = _gl.GenRenderbuffer();
                _msDepth = _gl.GenRenderbuffer();
                _gl.BindRenderbuffer(RENDERBUFFER, _msColor);
                _storageMultisample(RENDERBUFFER, _maxSamples, RGBA8, w, h);
                _gl.BindRenderbuffer(RENDERBUFFER, _msDepth);
                _storageMultisample(RENDERBUFFER, _maxSamples, DEPTH24_STENCIL8, w, h);
                _gl.BindFramebuffer(FRAMEBUFFER, _msFbo);
                _gl.FramebufferRenderbuffer(FRAMEBUFFER, COLOR_ATTACHMENT0, RENDERBUFFER, _msColor);
                _gl.FramebufferRenderbuffer(FRAMEBUFFER, DEPTH_ATTACHMENT, RENDERBUFFER, _msDepth);
                _gl.FramebufferRenderbuffer(FRAMEBUFFER, STENCIL_ATTACHMENT, RENDERBUFFER, _msDepth);
                _msSize = (w, h);
                if (_gl.CheckFramebufferStatus(FRAMEBUFFER) != FRAMEBUFFER_COMPLETE)
                {
                    DeleteTarget();
                    _gl.BindFramebuffer(FRAMEBUFFER, fb);
                    return false;
                }
            }

            _gl.BindFramebuffer(FRAMEBUFFER, _msFbo);
            return true;
        }

        private void DeleteTarget()
        {
            if (_msFbo != 0)
                _gl.DeleteFramebuffer(_msFbo);
            if (_msColor != 0)
                _gl.DeleteRenderbuffer(_msColor);
            if (_msDepth != 0)
                _gl.DeleteRenderbuffer(_msDepth);
            (_msFbo, _msColor, _msDepth, _msSize) = (0, 0, 0, default);
        }

        public void Render(int fb, int w, int h, float scaling, float[] mvp, Vec3 light, Color canvas, Color edge, LineBatch lines,
            List<uint> fills, Vec3 origin)
        {
            var gl = _gl;
            var multisample = BindTarget(fb, w, h);
            gl.Viewport(0, 0, w, h);
            gl.ClearColor(canvas.R / 255f, canvas.G / 255f, canvas.B / 255f, 1);
            gl.ClearDepth(1);
            gl.Clear(COLOR_BUFFER_BIT | DEPTH_BUFFER_BIT);
            gl.Enable(DEPTH_TEST);
            gl.DepthFunc(LEQUAL);
            gl.Disable(BLEND);
            gl.DepthMask(1);

            // 1. Corpos opacos (barras, mapas) e arestas vivas.
            gl.UseProgram(_litProgram);
            _uniformMatrix4fv(gl.GetUniformLocationString(_litProgram, "uMvp"), 1, 0, mvp);
            _uniform3f(gl.GetUniformLocationString(_litProgram, "uLight"), (float)light.X, (float)light.Y, (float)light.Z);
            var pass = gl.GetUniformLocationString(_litProgram, "uPass");
            var vertices = _mesh?.VertexCount ?? 0;
            if (vertices > 0)
            {
                gl.Uniform1i(pass, 0);
                gl.BindVertexArray(_meshVao);
                gl.DrawArrays(TRIANGLES, 0, vertices);
            }

            gl.UseProgram(_lineProgram);
            _uniformMatrix4fv(gl.GetUniformLocationString(_lineProgram, "uMvp"), 1, 0, mvp);
            _uniform2f(gl.GetUniformLocationString(_lineProgram, "uViewport"), w, h);
            gl.Uniform1f(gl.GetUniformLocationString(_lineProgram, "uScale"), scaling);
            gl.Uniform1f(gl.GetUniformLocationString(_lineProgram, "uBias"), 3e-4f);
            var tint = gl.GetUniformLocationString(_lineProgram, "uTint");
            if (_edgeCount > 0)
            {
                _uniform4f(tint, edge.R / 255f, edge.G / 255f, edge.B / 255f, edge.A / 255f);
                gl.BindVertexArray(_edgeVao);
                _drawInstanced(TRIANGLES, 0, 6, _edgeCount);
            }

            // 2. Linhas (grade, máscara, barras em linha, lajes), com mistura para as transparentes.
            gl.Enable(BLEND);
            _blendFunc(SRC_ALPHA, ONE_MINUS_SRC_ALPHA);
            if (lines.Items.Count > 0)
            {
                var data = new float[lines.Items.Count * 8];
                var bits = MemoryMarshal.Cast<float, uint>(data.AsSpan());
                var i = 0;
                foreach (var (a, b, color, width) in lines.Items)
                {
                    var (qa, qb) = (a - origin, b - origin);
                    data[i++] = (float)qa.X;
                    data[i++] = (float)qa.Y;
                    data[i++] = (float)qa.Z;
                    data[i++] = (float)qb.X;
                    data[i++] = (float)qb.Y;
                    data[i++] = (float)qb.Z;
                    bits[i++] = color; // os bits da cor, sem passar por float
                    data[i++] = width;
                }

                Upload(_lineVbo, data, STREAM_DRAW);
                _uniform4f(tint, 1, 1, 1, 1);
                gl.BindVertexArray(_lineVao);
                _drawInstanced(TRIANGLES, 0, 6, lines.Items.Count);
            }

            // 3. Transparentes por cima (cascas do tema e lajes), sem gravar profundidade: o que está atrás aparece.
            gl.DepthMask(0);
            gl.UseProgram(_litProgram);
            if (vertices > 0)
            {
                gl.Uniform1i(pass, 1);
                gl.BindVertexArray(_meshVao);
                gl.DrawArrays(TRIANGLES, 0, vertices);
            }

            if (fills.Count > 0)
            {
                Upload(_fillVbo, fills.ToArray(), STREAM_DRAW);
                gl.Uniform1i(pass, 2);
                gl.BindVertexArray(_fillVao);
                gl.DrawArrays(TRIANGLES, 0, fills.Count / 7);
            }

            gl.DepthMask(1);
            gl.Disable(BLEND);
            gl.Disable(DEPTH_TEST);
            gl.BindVertexArray(0);
            gl.UseProgram(0);

            if (multisample)
            {
                gl.BindFramebuffer(READ_FRAMEBUFFER, _msFbo);
                gl.BindFramebuffer(DRAW_FRAMEBUFFER, fb);
                gl.BlitFramebuffer(0, 0, w, h, 0, 0, w, h, COLOR_BUFFER_BIT, NEAREST);
                gl.BindFramebuffer(FRAMEBUFFER, fb);
            }
        }

        public void Dispose()
        {
            DeleteTarget();
            foreach (var b in new[] { _meshVbo, _colorVbo, _edgeVbo, _lineVbo, _fillVbo, _cornerVbo })
                _gl.DeleteBuffer(b);
            foreach (var a in new[] { _meshVao, _edgeVao, _lineVao, _fillVao })
                _gl.DeleteVertexArray(a);
            _gl.DeleteProgram(_litProgram);
            _gl.DeleteProgram(_lineProgram);
        }

        // Sombreadores. Luz como a do pintor: 0,35 + 0,65·|n·l|, nas duas faces, aplicada por pixel.

        private const string LitVertex = """
            in vec3 aPos;
            in vec3 aNormal;
            in vec4 aColor;
            uniform mat4 uMvp;
            out vec3 vNormal;
            out vec4 vColor;
            void main() {
                gl_Position = uMvp * vec4(aPos, 1.0);
                vNormal = aNormal;
                vColor = aColor;
            }
            """;

        private const string LitFragment = """
            in vec3 vNormal;
            in vec4 vColor;
            uniform vec3 uLight;
            uniform int uPass;
            out vec4 fragColor;
            void main() {
                bool opaque = vColor.a > 0.99;
                if ((uPass == 0 && !opaque) || (uPass == 1 && opaque))
                    discard;
                float shade = 0.35 + 0.65 * abs(dot(normalize(vNormal), uLight));
                fragColor = vec4(vColor.rgb * (0.45 + 0.55 * shade), vColor.a);
            }
            """;

        // shortcut: segmento que passa por trás do olho (perspectiva com a câmera dentro do modelo) sai torto; recortar no plano próximo se aparecer.
        private const string LineVertex = """
            in vec2 aCorner;
            in vec3 aA;
            in vec3 aB;
            in vec4 aColor;
            in float aWidth;
            uniform mat4 uMvp;
            uniform vec2 uViewport;
            uniform float uScale;
            uniform float uBias;
            uniform vec4 uTint;
            out vec4 vColor;
            void main() {
                vec4 ca = uMvp * vec4(aA, 1.0);
                vec4 cb = uMvp * vec4(aB, 1.0);
                vec2 sa = ca.xy / ca.w * uViewport * 0.5;
                vec2 sb = cb.xy / cb.w * uViewport * 0.5;
                vec2 d = sb - sa;
                float len = length(d);
                vec2 dir = len > 1e-6 ? d / len : vec2(1.0, 0.0);
                vec2 n = vec2(-dir.y, dir.x);
                vec4 c = aCorner.x < 0.5 ? ca : cb;
                float half_w = max(aWidth * uScale, 1.0) * 0.5;
                vec2 off = (n * aCorner.y + dir * (aCorner.x < 0.5 ? -0.5 : 0.5)) * half_w;
                c.xy += off / (uViewport * 0.5) * c.w;
                c.z -= uBias * c.w;
                gl_Position = c;
                vColor = aColor * uTint;
            }
            """;

        private const string FlatFragment = """
            in vec4 vColor;
            out vec4 fragColor;
            void main() {
                fragColor = vColor;
            }
            """;
    }
}
