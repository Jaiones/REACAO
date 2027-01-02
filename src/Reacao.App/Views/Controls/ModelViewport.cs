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
/// que vão para o Skia (ADR 0020, decisão 2). Com a vista OpenGL de pé (<see cref="GlSceneView"/>, ADR 0020, decisão 2), os corpos,
/// a grade, a máscara e as lajes saem de lá, e este controle fica por cima só com símbolos, textos e resultados.
/// Mouse: roda aproxima no cursor; botão do meio arrasta; botão direito, ou Shift com o do meio, gira (só na 3D);
/// duplo clique no meio enquadra; clique no cubo muda a orientação.
/// </summary>
public sealed class ModelViewport : Control, Avalonia.Rendering.ICustomHitTest
{
    private const double CubeSize = 54;
    private const double CubeMargin = 16;

    private ViewDocumentViewModel? _vm;
    private Frame? _frame;
    private Point? _last;
    private Point? _pointer; // último ponto do cursor sobre a vista (rótulo da barra apontada)
    private DragMode _drag;
    private ViewOrientation? _cubeHover;
    private Point? _pressAt;
    private Point? _bandEnd;
    private KeyModifiers _pressModifiers;
    private int _pressClicks;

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

    /// <summary>A área inteira recebe o mouse, não só onde há desenho.</summary>
    public bool HitTest(Point point) => new Rect(Bounds.Size).Contains(point);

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
        var selection = _vm.Interaction.Selection;

        // Vista OpenGL por baixo (GlSceneView): grade, máscara, lajes e corpos já vêm de lá, com a profundidade certa.
        var gpu = _vm.GpuBodies;
        var gridPen = new Pen(Brush("R.Grid", Color.FromArgb(40, 128, 128, 128)), 1);
        var gridMajorPen = new Pen(Brush("R.GridMajor", Color.FromArgb(70, 128, 128, 128)), 1);
        foreach (var l in gpu ? [] : f.Grid)
            ctx.DrawLine(l.Kind == LineKind.GridMajor ? gridMajorPen : gridPen, P(l.A), P(l.B));
        DrawGridAxes(ctx, f);
        DrawUnderlay(ctx, f, lines: !gpu);
        DrawLevels(ctx, f, text: false);
        DrawPlates(ctx, f, shapes: !gpu);

        var steel = Res("R.Steel", Colors.LightSlateGray);
        var concrete = Res("R.Concrete", Color.FromRgb(0xBD, 0xB8, 0xAE));
        var hoverColor = Res("R.Selection", Colors.DodgerBlue);
        var edge = new Pen(new SolidColorBrush(Res("R.SteelEdge", Colors.Black)), 0.7) { LineJoin = PenLineJoin.Round };
        var ghostPen = new Pen(Brush("R.Ghost", Color.FromArgb(70, 128, 128, 128)), 1);
        var linePen = new Pen(Brush("R.MemberLine", Colors.Gray), 1.6) { LineCap = PenLineCap.Round };
        var hoverLinePen = new Pen(new SolidColorBrush(hoverColor), 2.6) { LineCap = PenLineCap.Round };
        var selectedLinePen = new Pen(new SolidColorBrush(hoverColor), 2.2) { LineCap = PenLineCap.Round };
        var shell = Res("R.Shell", Color.FromArgb(90, 61, 139, 253));

        foreach (var b in gpu ? [] : f.Body)
        {
            switch (b)
            {
                case LinePrim l when l.Kind == LineKind.Ghost:
                    ctx.DrawLine(ghostPen, P(l.A), P(l.B));
                    break;
                case LinePrim l:
                    var lp = IsHover(hover, PickKind.Member, l.Id) ? hoverLinePen
                        : selection.Members.Contains(l.Id) ? selectedLinePen
                        : f.MemberColors.TryGetValue(l.Id, out var lc) ? LayerPen(lc) : linePen;
                    if (_vm.PieceMembers.Contains(l.Id))
                        lp = new Pen(lp.Brush, lp.Thickness * 2, lineCap: PenLineCap.Round);
                    // Tirante (só tração) tracejado, para se ler de longe.
                    ctx.DrawLine(l.Kind == LineKind.Tie ? new Pen(lp.Brush, lp.Thickness, new DashStyle([5, 3.5], 0)) : lp, P(l.A), P(l.B));
                    break;
                case FacePrim face:
                    // Cor da camada da barra (ADR 0026), senão a do tema.
                    var body = face.Kind == FaceKind.Member && f.MemberColors.TryGetValue(face.Id, out var fc) ? Color.FromUInt32(fc)
                        : face.Concrete ? concrete : steel;
                    if (face.Kind == FaceKind.Member && _vm.PieceMembers.Contains(face.Id))
                        body = Mix(body, Colors.Black, 0.35); // peça: mais escura, o "negrito" com perfil
                    var baseColor = face.Kind == FaceKind.Foundation ? concrete
                        : face.Kind == FaceKind.Stair
                        ? selection.Stairs.Contains(face.Id) ? Mix(concrete, hoverColor, 0.8)
                        : IsHover(hover, PickKind.Stair, face.Id) ? Mix(concrete, hoverColor, 0.55) : concrete
                        : face.Kind == FaceKind.Slab
                        ? selection.Plates.Contains(face.Id) ? Mix(SlabColor(face.Id, concrete), hoverColor, 0.8)
                        : IsHover(hover, PickKind.Plate, face.Id) ? Mix(SlabColor(face.Id, concrete), hoverColor, 0.55) : SlabColor(face.Id, concrete)
                        : face.Kind == FaceKind.Shell
                        ? selection.Shells.Contains(face.Id) ? Mix(shell, hoverColor, 0.8)
                        : IsHover(hover, PickKind.Shell, face.Id) ? Mix(shell, hoverColor, 0.55) : shell
                        : face.Kind == FaceKind.Solid
                        ? selection.Solids.Contains(face.Id) ? Mix(shell, hoverColor, 0.8)
                        : IsHover(hover, PickKind.Solid, face.Id) ? Mix(shell, hoverColor, 0.55) : shell
                        : selection.Members.Contains(face.Id) ? Mix(body, hoverColor, IsHover(hover, PickKind.Member, face.Id) ? 0.95 : 0.8)
                        : IsHover(hover, PickKind.Member, face.Id) ? Mix(body, hoverColor, 0.55) : body;
                    var faceBrush = FaceBrush(Shade(baseColor, 0.45 + 0.55 * Math.Round(face.Shade * 48) / 48));
                    if (face.Edges is not { } sides)
                    {
                        ctx.DrawGeometry(faceBrush, edge, _faceGeometry.GetValue(face, Polygon));
                        break;
                    }

                    // Trecho de face longa: contorno na cor da face para não abrir fresta entre trechos; aresta só nos lados de fora.
                    ctx.DrawGeometry(faceBrush, SeamPen(faceBrush), _faceGeometry.GetValue(face, Polygon));
                    for (var i = 0; i < sides.Length; i++)
                        if (sides[i])
                            ctx.DrawLine(edge, P(face.Points[i]), P(face.Points[(i + 1) % face.Points.Length]));
                    break;
                case MapFacePrim mp:
                    ctx.DrawGeometry(FaceBrush(Color.FromUInt32(mp.Color)), edge, Poly(mp.Points.Select(P).ToArray()));
                    break;
            }
        }

        DrawStairs(ctx, f);
        DrawResults(ctx, f);
        DrawNodes(ctx, f, hover, selection);
        DrawNodeColors(ctx, f);
        DrawJoints(ctx, f);
        DrawSupports(ctx, f);
        DrawPanels(ctx, f);
        DrawLoads(ctx, f);
        DrawLabels(ctx, f);
        var layout = new LabelLayout();
        var letter = LabelLayout.Size(_vm.Camera.Scale(h));
        BlockDrawing(f, layout);
        DrawStairLabels(ctx, f, layout, letter); // antes das vigas e lajes: o texto da escada só cabe nela
        DrawPieceLabels(ctx, f, layout, letter); // antes das lajes: o nome da viga só cabe junto dela
        DrawPlateLabels(ctx, f, layout, letter);
        DrawLevels(ctx, f, text: true);
        DrawSectionMarks(ctx, f); // por cima das barras, como anotação
        DrawOutline(ctx);
        DrawMeasure(ctx);
        DrawFlagged(ctx);
        DrawSnap(ctx);
        DrawBand(ctx);
        DrawCheckOverlay(ctx, hover);
        if (!_vm.ForPaper)
            DrawTriad(ctx, h);
        if (_vm.CanOrbit)
            DrawCube(ctx);
    }

    private readonly Dictionary<uint, Pen> _layerPens = [];

    private readonly Dictionary<IBrush, Pen> _seamPens = [];

    private Pen SeamPen(IBrush brush)
    {
        if (!_seamPens.TryGetValue(brush, out var pen))
            _seamPens[brush] = pen = new Pen(brush, 0.8) { LineJoin = PenLineJoin.Round };
        return pen;
    }

    // Geometria de cada face guardada enquanto o quadro vive (o quadro só se refaz quando o desenho muda) e pincéis
    // reaproveitados por cor: menos alocação por quadro nas treliças com muitas barras.
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<FacePrim, StreamGeometry> _faceGeometry = new();
    private readonly Dictionary<uint, IBrush> _faceBrushes = [];

    private IBrush FaceBrush(Color c)
    {
        var key = c.ToUInt32();
        if (!_faceBrushes.TryGetValue(key, out var b))
        {
            if (_faceBrushes.Count > 4096)
                _faceBrushes.Clear();
            _faceBrushes[key] = b = new Avalonia.Media.Immutable.ImmutableSolidColorBrush(c);
        }

        return b;
    }

    private Pen LayerPen(uint argb)
    {
        if (!_layerPens.TryGetValue(argb, out var pen))
            _layerPens[argb] = pen = new Pen(new SolidColorBrush(Color.FromUInt32(argb)), 1.8) { LineCap = PenLineCap.Round };
        return pen;
    }

    private static bool IsHover(PickHit? hover, PickKind kind, int id) => hover is { } h && h.Kind == kind && h.Id == id;

    private void DrawNodes(DrawingContext ctx, Frame f, PickHit? hover, Reacao.Editor.Editing.SelectionSet selection)
    {
        var showAll = !f.Options.ShowProfiles || f.Options.ShowNodeNumbers || _vm!.Interaction.Tool != ViewModels.ToolMode.Select;
        var hoverBrush = Brush("R.Selection", Colors.DodgerBlue);
        var (markPen, markFill) = NodeMark();
        foreach (var n in f.Nodes)
        {
            if (!n.InRange)
                continue;
            var isHover = IsHover(hover, PickKind.Node, n.Id);
            var isSelected = selection.Nodes.Contains(n.Id);
            if (!showAll && !isHover && !isSelected)
                continue;
            // Mesmo tamanho dos símbolos de ligação (tela de 08/12, item 3): quadrado vazado de 9 px, cheio quando marcado.
            var r = isHover ? 5.5 : JointHalf;
            var rect = new Rect(n.P.X - r, n.P.Y - r, 2 * r, 2 * r);
            if (isHover || isSelected)
                ctx.DrawRectangle(hoverBrush, null, rect);
            else
                ctx.DrawRectangle(markFill, markPen, rect);
        }
    }

    /// <summary>Ligações verificadas: nó pintado pelo aproveitamento (verde atende, vermelho não, cinza sem verificar).</summary>
    private void DrawNodeColors(DrawingContext ctx, Frame f)
    {
        if (_vm!.Display.NodeColorOverride is not { Count: > 0 } colors)
            return;
        foreach (var n in f.Nodes)
        {
            if (!n.InRange || !colors.TryGetValue(n.Id, out var c))
                continue;
            ctx.DrawEllipse(FaceBrush(Color.FromUInt32(c)), _nodeColorPen, new Point(n.P.X, n.P.Y), 7, 7);
        }
    }

    private static readonly Pen _nodeColorPen = new(Brushes.White, 1.5);

    /// <summary>Legenda da escala de cores: barra vertical com o deslocamento de zero ao máximo, na unidade da tela.</summary>
    private void DrawColorLegend(DrawingContext ctx, double max)
    {
        var units = _vm!.Display.Units;
        var q = Reacao.Editor.Scene.Quantity.Displacement;
        var l = Localizer.Instance;
        DrawLegend(ctx, l["results.legend.title"] + " (" + units.Unit(q) + ")", 0, max, v => units.Convert(v, q).ToString("0.##", l.Culture));
    }

    /// <summary>Legenda do mapa das cascas (7.1c): a grandeza e a faixa de valores do estado.</summary>
    private void DrawMapLegend(DrawingContext ctx, Reacao.Editor.Results.ShellMap map)
    {
        var l = Localizer.Instance;
        var units = _vm!.Display.Units;
        if (map.Quantity == Reacao.Editor.Results.ShellMapQuantity.Displacement)
        {
            var q = Reacao.Editor.Scene.Quantity.Displacement;
            DrawLegend(ctx, l["results.map.Displacement"] + " (" + units.Unit(q) + ")", map.Min, map.Max, v => units.Convert(v, q).ToString("0.##", l.Culture));
        }
        else
        {
            var unit = Reacao.Editor.Results.ShellMaps.Unit(map.Quantity);
            var signed = Reacao.Editor.Results.ShellMaps.Signed(map.Quantity);
            DrawLegend(ctx, unit == "" ? map.Quantity.ToString() : (signed || map.Quantity == Reacao.Editor.Results.ShellMapQuantity.StressJump ? l["stress.map." + map.Quantity] : map.Quantity.ToString()) + " (" + unit + ")",
                map.Min, map.Max, v => v.ToString("0.##", l.Culture), signed);
            if (signed) // tensão elástica, não a verificação da norma
            {
                var note = new FormattedText(l["stress.mapNote"], l.Culture, FlowDirection.LeftToRight, Typeface.Default, 10, Brush("R.Text2", Colors.Gray));
                note.MaxTextWidth = 150;
                ctx.DrawText(note, new Point(Bounds.Width - 160, 150 + 150 + 20));
            }
        }
    }

    private void DrawLegend(DrawingContext ctx, string titleText, double min, double max, Func<double, string> format, bool diverging = false)
    {
        var l = Localizer.Instance;
        var text = Brush("R.Text", Colors.White);
        var mute = Brush("R.Text2", Colors.Gray);
        const double w = 14, h = 150;
        var x = Bounds.Width - 96;
        var y = 150.0; // abaixo do cubo de vistas, longe da barra de resultados (embaixo)
        var bg = new SolidColorBrush(Res("R.Bg2", Color.FromRgb(0x20, 0x24, 0x2C)), 0.88);
        ctx.DrawRectangle(bg, null, new RoundedRect(new Rect(x - 10, y - 30, 92, h + 44), 6));
        var title = new FormattedText(titleText, l.Culture, FlowDirection.LeftToRight, Typeface.Default, 10.5, text);
        ctx.DrawText(title, new Point(x - 4, y - 24));
        const int steps = 40;
        for (var i = 0; i < steps; i++)
        {
            var t = 1 - (i + 0.5) / steps;
            ctx.FillRectangle(new SolidColorBrush(Color.FromUInt32(diverging ? Reacao.Editor.Scene.ColorScale.Diverging(2 * t - 1) : Reacao.Editor.Scene.ColorScale.Of(t))),
                new Rect(x, y + h * i / steps, w, h / steps + 0.6));
        }

        for (var k = 0; k <= 4; k++)
        {
            var v = min + (max - min) * k / 4;
            var ty = y + h * (1 - k / 4.0);
            ctx.DrawLine(new Pen(mute, 1), new Point(x + w, ty), new Point(x + w + 4, ty));
            var ft = new FormattedText(format(v), l.Culture, FlowDirection.LeftToRight, Typeface.Default, 10, text);
            ctx.DrawText(ft, new Point(x + w + 7, ty - ft.Height / 2));
        }
    }

    /// <summary>
    /// Verificações por barra abertas: legenda das cores do aproveitamento em cima (as mesmas de
    /// <see cref="MemberChecksViewModel.Bands"/>) e, sobre a barra apontada, o aproveitamento e a verificação que governa.
    /// </summary>
    private void DrawCheckOverlay(DrawingContext ctx, PickHit? hover)
    {
        if (_vm!.Display.MemberHoverNotes is not { } notes || _vm.Display.MemberColorOverride is null)
            return;
        var l = Localizer.Instance;
        var white = Brushes.White;
        if (_vm.Display.LoadLabels is not null)
        {
            DrawHoverNote(ctx, hover, notes); // a legenda das cores é a lista da conferência
            return;
        }

        if (_vm.Display.StressLegend is { } smax)
        {
            DrawStressLegend(ctx, smax);
            DrawHoverNote(ctx, hover, notes);
            return;
        }

        var bands = MemberChecksViewModel.Bands;
        const double cell = 110, bh = 18;
        var x0 = Math.Max(8, (Bounds.Width - cell * (bands.Length + 2)) / 2);
        var y0 = 14.0; // em cima: embaixo fica a barra de resultados da vista
        var title = new FormattedText(l["checks.legend"], l.Culture, FlowDirection.LeftToRight, Typeface.Default, 11, Brush("R.Text", Colors.White));
        ctx.DrawText(title, new Point(x0 - title.Width - 8, y0 + (bh - title.Height) / 2));
        (string Text, uint Color)[] legend = [(l["checks.legend.ok"], bands[0]), (l["checks.legend.pending"], MemberChecksViewModel.Pending),
            (l["checks.legend.fails"], bands[1]), (l["checks.legend.unchecked"], MemberChecksViewModel.Unchecked)];
        string[] labels = [.. legend.Select(x => x.Text)];
        var x = x0;
        for (var i = 0; i < labels.Length; i++)
        {
            var color = legend[i].Color;
            var ft = new FormattedText(labels[i], l.Culture, FlowDirection.LeftToRight, Typeface.Default, 9.5, white);
            var rect = new Rect(x, y0, Math.Max(cell, ft.Width + 10), bh);
            ctx.FillRectangle(new SolidColorBrush(Color.FromUInt32(color)), rect);
            ctx.DrawText(ft, new Point(rect.X + (rect.Width - ft.Width) / 2, rect.Y + (bh - ft.Height) / 2));
            x = rect.Right;
        }

        DrawHoverNote(ctx, hover, notes);
    }

    private void DrawHoverNote(DrawingContext ctx, PickHit? hover, IReadOnlyDictionary<int, string> notes)
    {
        if (hover is not { Kind: PickKind.Member } h || !notes.TryGetValue(h.Id, out var note) || _pointer is not { } at)
            return;
        var l = Localizer.Instance;
        var text = new FormattedText(note, l.Culture, FlowDirection.LeftToRight,
            new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold), 12, Brushes.White);
        var box = new Rect(Math.Min(at.X + 14, Bounds.Width - text.Width - 16), at.Y + 18, text.Width + 12, text.Height + 8);
        ctx.DrawRectangle(new SolidColorBrush(Color.FromArgb(230, 20, 22, 28)), null, new RoundedRect(box, 4));
        ctx.DrawText(text, new Point(box.X + 6, box.Y + 4));
    }

    /// <summary>
    /// Legenda da tensão normal nas barras: escala simétrica em torno de zero (azul compressão, vermelho tração), com o
    /// aviso de que é tensão elástica e não a verificação da norma.
    /// </summary>
    private void DrawStressLegend(DrawingContext ctx, double max)
    {
        var l = Localizer.Instance;
        const double w = 280, bh = 14, y0 = 14;
        var x0 = Math.Max(8, (Bounds.Width - w) / 2);
        const int steps = 40;
        for (var i = 0; i < steps; i++)
        {
            var t = -1 + 2.0 * (i + 0.5) / steps;
            ctx.FillRectangle(new SolidColorBrush(Color.FromUInt32(Reacao.Editor.Scene.ColorScale.Diverging(t))), new Rect(x0 + w * i / steps, y0, w / steps + 0.5, bh));
        }

        var fg = Brush("R.Text", Colors.White);
        var mpa = max / 1000;
        string N(double v) => v.ToString("0.#", l.Culture);
        foreach (var (frac, label) in new[] { (0.0, "−" + N(mpa)), (0.5, "0"), (1.0, "+" + N(mpa)) })
        {
            var ft = new FormattedText(label, l.Culture, FlowDirection.LeftToRight, Typeface.Default, 10, fg);
            ctx.DrawText(ft, new Point(x0 + w * frac - ft.Width / 2, y0 + bh + 2));
        }

        var title = new FormattedText(l["stress.legend"], l.Culture, FlowDirection.LeftToRight, Typeface.Default, 11, fg);
        ctx.DrawText(title, new Point(x0 + (w - title.Width) / 2, y0 + bh + 16));
    }

    /// <summary>Marcador da sonda na deformada: bolinha no ponto e o |u| ao lado.</summary>
    private void DrawDeformedProbe(DrawingContext ctx, Frame f)
    {
        if (_vm!.DeformedProbe is not { } probe || _vm.Results is not { } r || r.DisplacementMagnitude(probe.MemberId, probe.X) is not { } u)
            return;
        var p = P(probe.Screen);
        var units = _vm.Display.Units;
        var q = Reacao.Editor.Scene.Quantity.Displacement;
        var color = f.DeformedMax > 0 ? Color.FromUInt32(Reacao.Editor.Scene.ColorScale.Of(u / f.DeformedMax)) : Colors.Orange;
        ctx.DrawEllipse(new SolidColorBrush(color), new Pen(Brushes.White, 1.5), p, 5, 5);
        var l = Localizer.Instance;
        var ft = new FormattedText(units.Format(u, q, l.Culture, "0.###"), l.Culture, FlowDirection.LeftToRight,
            new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold), 11.5, Brushes.White);
        var box = new Rect(p.X + 10, p.Y - ft.Height - 10, ft.Width + 12, ft.Height + 6);
        ctx.DrawRectangle(new SolidColorBrush(Color.FromArgb(220, 20, 22, 28)), null, new RoundedRect(box, 4));
        ctx.DrawText(ft, new Point(box.X + 6, box.Y + 3));
    }

    private const double AxisBubble = 10;

    /// <summary>Eixos estruturais: traço e ponto, com o nome numa bolinha nas duas pontas.</summary>
    private void DrawGridAxes(DrawingContext ctx, Frame f)
    {
        if (f.GridAxes.Count == 0)
            return;
        var color = Res("R.Axis", Color.FromRgb(0x5C, 0x9D, 0xE8));
        var brush = new SolidColorBrush(color);
        var pen = new Pen(brush, 1, new DashStyle([10, 3, 2, 3], 0));
        var bubble = new Pen(brush, 1.3);
        var bg = new SolidColorBrush(Res("R.Bg0", Colors.Black));
        var face = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);
        var l = Localizer.Instance;
        const double r = AxisBubble;
        foreach (var a in f.GridAxes)
        {
            var pa = P(a.A);
            var pb = P(a.B);
            var d = pb - pa;
            var len = Math.Sqrt(d.X * d.X + d.Y * d.Y);
            var u = new Vector(d.X / len, d.Y / len);
            ctx.DrawLine(pen, pa, pb);
            foreach (var (end, dir) in new[] { (pa, -u), (pb, u) })
            {
                var c = end + dir * r;
                ctx.DrawEllipse(bg, bubble, c, r, r);
                var ft = new FormattedText(a.Name, l.Culture, FlowDirection.LeftToRight, face, a.Name.Length > 2 ? 8.5 : 10.5, brush);
                ctx.DrawText(ft, c - new Vector(ft.Width / 2, ft.Height / 2));
            }
        }
    }

    /// <summary>Níveis nas elevações e cortes: traço longo, triângulo na ponta direita e "Nome +0,00".</summary>
    private void DrawLevels(DrawingContext ctx, Frame f, bool text)
    {
        if (f.Levels.Count == 0)
            return;
        var brush = new SolidColorBrush(Res("R.Axis", Color.FromRgb(0x5C, 0x9D, 0xE8)));
        var pen = new Pen(brush, 1, new DashStyle([14, 4], 0));
        var face = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);
        var l = Localizer.Instance;
        foreach (var lv in f.Levels)
        {
            var (a, b) = (P(lv.A), P(lv.B));
            var right = a.X > b.X ? a : b;
            if (text)
            {
                // Nome e cota por cima do desenho, depois do triângulo; perto da borda da vista, encosta nela.
                var label = $"{lv.Name} {(lv.Elevation >= 0 ? "+" : "")}{lv.Elevation.ToString("0.00", l.Culture)}";
                var ft = new FormattedText(label, l.Culture, FlowDirection.LeftToRight, face, 11, brush);
                ctx.DrawText(ft, new Point(Math.Min(right.X + 10, Bounds.Width - ft.Width - 6), right.Y - ft.Height - 10));
                continue;
            }

            ctx.DrawLine(pen, a, b);
            var tri = new StreamGeometry();
            using (var g = tri.Open())
            {
                g.BeginFigure(right, true);
                g.LineTo(right + new Vector(-6, -9));
                g.LineTo(right + new Vector(6, -9));
                g.EndFigure(true);
            }

            ctx.DrawGeometry(brush, null, tri);
        }
    }

    /// <summary>Máscara DWG: linhas finas e apagadas por baixo do modelo, como o desenho de referência do CYPE.</summary>
    private void DrawUnderlay(DrawingContext ctx, Frame f, bool lines)
    {
        if (f.Underlay.Count == 0 && f.UnderlayTexts.Count == 0 && f.UnderlayFaces.Count == 0)
            return;
        // IFC de fundo no 3D sem placa de vídeo: faces transparentes, de trás para a frente.
        foreach (var shape in lines ? f.UnderlayFaces : [])
        {
            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                g.BeginFigure(P(shape.Points[0]), true);
                foreach (var q in shape.Points.Skip(1))
                    g.LineTo(P(q));
                g.EndFigure(true);
            }

            ctx.DrawGeometry(new SolidColorBrush(Color.FromUInt32(shape.Argb)), null, geometry);
        }

        // Cores do desenho, um pouco apagadas; branco e preto (cor 7 do AutoCAD) viram a cor neutra do tema.
        var neutral = Res("R.Mute", Color.FromRgb(0x8A, 0x94, 0xA6));
        var pens = new Dictionary<uint, Pen>();
        var brushes = new Dictionary<uint, IBrush>();
        Color Of(uint rgb)
        {
            var c = Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
            return (c.R > 225 && c.G > 225 && c.B > 225) || (c.R < 30 && c.G < 30 && c.B < 30) ? neutral : c;
        }

        foreach (var u in lines ? f.Underlay : [])
        {
            if (!pens.TryGetValue(u.Color, out var pen))
                pens[u.Color] = pen = new Pen(new SolidColorBrush(Of(u.Color), 0.7), 1);
            ctx.DrawLine(pen, P(u.A), P(u.B));
        }

        var face = new Typeface(FontFamily.Default);
        var culture = Localizer.Instance.Culture;
        foreach (var t in f.UnderlayTexts)
        {
            if (!brushes.TryGetValue(t.Color, out var brush))
                brushes[t.Color] = brush = new SolidColorBrush(Of(t.Color), 0.8);
            var ft = new FormattedText(t.Value, culture, FlowDirection.LeftToRight, face, Math.Min(t.Size * 1.35, 200), brush);
            // O ponto de inserção é a base do texto; a fonte desenha do topo.
            using (ctx.PushTransform(Matrix.CreateTranslation(0, -ft.Baseline) * Matrix.CreateRotation(t.Angle) * Matrix.CreateTranslation(t.At.X, t.At.Y)))
                ctx.DrawText(ft, new Point(0, 0));
        }
    }

    /// <summary>
    /// Cortes guardados como no Revit (ADR 0038): na planta, a linha traço-ponto com as cabeças apontando para onde se
    /// olha, o nome e a faixa tracejada da profundidade; no 3D, o plano do corte transparente com a borda e o nome.
    /// </summary>
    private void DrawSectionMarks(DrawingContext ctx, Frame f)
    {
        if (f.SectionMarks.Count == 0)
            return;
        var color = Res("R.Accent", Colors.Red);
        var brush = new SolidColorBrush(color);
        var line = new Pen(brush, 2, new DashStyle([12, 3, 2, 3], 0));
        var thin = new Pen(brush, 1, new DashStyle([5, 4], 0));
        var face = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);
        var l = Localizer.Instance;
        foreach (var m in f.SectionMarks)
        {
            if (m.Plane is { } pl)
            {
                var g = new StreamGeometry();
                using (var c = g.Open())
                {
                    c.BeginFigure(P(pl[0]), true);
                    foreach (var q in pl.Skip(1))
                        c.LineTo(P(q));
                    c.EndFigure(true);
                }

                ctx.DrawGeometry(new SolidColorBrush(color, 0.12), new Pen(brush, 1.2), g);
            }
            else if (m.Box.Length == 4)
            {
                for (var i = 1; i < 4; i++)
                    ctx.DrawLine(thin, P(m.Box[i]), P(m.Box[(i + 1) % 4]));
            }

            var (a, b) = (P(m.A), P(m.B));
            var along = new Vector(b.X - a.X, b.Y - a.Y);
            along = along.Length < 1e-6 ? new Vector(1, 0) : along / along.Length;
            ctx.DrawLine(line, a - along * 12, b + along * 12);
            var look = new Vector(m.Look.X, m.Look.Y);
            var side = new Vector(-look.Y, look.X);
            foreach (var end in new[] { a - along * 12, b + along * 12 })
            {
                var head = new StreamGeometry();
                using (var c = head.Open())
                {
                    c.BeginFigure(end + look * 13, true);
                    c.LineTo(end + side * 7);
                    c.LineTo(end - side * 7);
                    c.EndFigure(true);
                }

                ctx.DrawGeometry(brush, null, head);
            }

            var ft = new FormattedText(m.Name, l.Culture, FlowDirection.LeftToRight, face, 11, brush);
            var at = m.Plane is { } p2 ? P(p2[3]) + new Vector(4, -ft.Height - 2) : a - along * 12 - look * 10 - new Vector(ft.Width / 2, ft.Height / 2);
            ctx.DrawText(ft, at);
        }
    }

    /// <summary>Meio lado dos símbolos de nó: quadrado, bolinha e triângulo com o mesmo tamanho visual.</summary>
    private const double JointHalf = 4.5;

    /// <summary>Borda e fundo dos símbolos dos nós, iguais nos três: escuro com borda amarela (azul-escura no tema claro).</summary>
    private (Pen Pen, IBrush Fill) NodeMark() =>
        (new Pen(Brush("R.NodeMark", Color.FromRgb(0xF2, 0xB8, 0x4B)), 1.6) { LineJoin = PenLineJoin.Round },
            Brush("R.NodeMarkFill", Color.FromRgb(0x12, 0x14, 0x18)));

    /// <summary>Ligação de cada nó, em cima dele: quadrado engastado, bolinha rotulado, triângulo semirrígido.</summary>
    private void DrawJoints(DrawingContext ctx, Frame f)
    {
        if (f.Joints.Count == 0)
            return;
        var (pen, bg) = NodeMark();
        foreach (var j in f.Joints)
        {
            var p = P(j.P);
            switch (j.Kind)
            {
                case Reacao.Editor.Editing.JointKind.Rigid:
                    ctx.DrawRectangle(bg, pen, new Rect(p.X - JointHalf, p.Y - JointHalf, 2 * JointHalf, 2 * JointHalf));
                    break;
                case Reacao.Editor.Editing.JointKind.Pinned:
                    ctx.DrawEllipse(bg, pen, p, JointHalf + 0.5, JointHalf + 0.5);
                    break;
                default:
                    // Triângulo um pouco maior que o quadrado para ter a mesma presença (a área dele é menor).
                    const double t = JointHalf * 1.45;
                    ctx.DrawGeometry(bg, pen, Poly([new(p.X, p.Y - t), new(p.X + t * 0.95, p.Y + t * 0.65), new(p.X - t * 0.95, p.Y + t * 0.65)]));
                    break;
            }
        }
    }

    private void DrawSupports(DrawingContext ctx, Frame f)
    {
        var normal = Res("R.Support", Colors.SeaGreen);
        var highlight = Res("R.Selection", Colors.DodgerBlue);
        const double s = 9;
        foreach (var sp in f.Supports)
        {
            // Apoio selecionado ou sob o cursor (5.4a) sai na cor da seleção.
            var color = _vm is { } vm && (vm.Interaction.Selection.Supports.Contains(sp.NodeId) || IsHover(vm.Hover, PickKind.Support, sp.NodeId))
                ? highlight : normal;
            var stroke = new Pen(new SolidColorBrush(color), 1.4) { LineJoin = PenLineJoin.Round };
            var fill = new SolidColorBrush(color);
            var soft = new SolidColorBrush(Color.FromArgb(60, color.R, color.G, color.B));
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

    /// <summary>Diagramas (azul positivo, vermelho negativo), deformada e reações, com os valores.</summary>
    private void DrawResults(DrawingContext ctx, Frame f)
    {
        if (f.Map is { } map)
            DrawMapLegend(ctx, map);
        if (f.DiagramFills.Count == 0 && f.DeformedLines.Count == 0 && f.ReactionArrows.Count == 0)
            return;
        var pos = Res("R.DiagramPos", Color.FromArgb(90, 61, 139, 253));
        var neg = Res("R.DiagramNeg", Color.FromArgb(90, 229, 56, 59));
        var posBrush = new SolidColorBrush(pos);
        var negBrush = new SolidColorBrush(neg);
        // Um desenho por cor, e não um por trecho: com milhares de barras, um DrawLine por trecho travava a janela.
        ctx.DrawGeometry(posBrush, null, Figures(f.DiagramFills.Where(d => d.Positive).Select(d => d.Points), closed: true));
        ctx.DrawGeometry(negBrush, null, Figures(f.DiagramFills.Where(d => !d.Positive).Select(d => d.Points), closed: true));
        Strokes(ctx, f.DiagramLines, Res("R.DiagramLine", Colors.SteelBlue), 1.2);

        var colored = _vm!.Results is { ColorScale: true } && f.DeformedMax > 0;
        if (colored)
        {
            // Escala de cores: cada trecho com a cor do |u| médio das pontas (azul zero, vermelho o máximo), em 64 faixas
            // desenhadas uma vez cada.
            const int steps = 64;
            var stride = _vm.Simplified ? 4 : 1;
            var bands = new List<Vec2[]>[steps + 1];
            foreach (var t in f.DeformedTraces)
            {
                for (var i = 0; i + 1 < t.Points.Length; i += stride)
                {
                    var j = Math.Min(i + stride, t.Points.Length - 1);
                    var frac = Math.Clamp((t.Magnitudes[i] + t.Magnitudes[j]) / 2 / f.DeformedMax, 0, 1);
                    (bands[(int)Math.Round(frac * steps)] ??= []).Add([t.Points[i], t.Points[j]]);
                }
            }

            for (var k = 0; k <= steps; k++)
            {
                if (bands[k] is not { } segments)
                    continue;
                Strokes(ctx, segments, Color.FromUInt32(Reacao.Editor.Scene.ColorScale.Of((double)k / steps)), 3);
            }

            if (f.Map is null)
                DrawColorLegend(ctx, f.DeformedMax);
        }
        else
        {
            Strokes(ctx, f.DeformedLines, Res("R.Deformed", Colors.Orange), 2);
        }

        DrawDeformedProbe(ctx, f);

        var reaction = Res("R.Reaction", Colors.SeaGreen);
        var rBrush = new SolidColorBrush(reaction);
        var rPen = new Pen(rBrush, 2) { LineCap = PenLineCap.Round };
        foreach (var a in f.ReactionArrows)
        {
            var head = P(a.Head);
            var tail = P(a.Tail);
            ctx.DrawLine(rPen, tail, head);
            var d = head - tail;
            var len = Math.Sqrt(d.X * d.X + d.Y * d.Y);
            if (len < 1)
                continue;
            var u = d / len;
            var n = new Vector(-u.Y, u.X);
            ctx.DrawGeometry(rBrush, null, Poly([head, head - u * 9 + n * 4, head - u * 9 - n * 4]));
            if (a.IsMoment) // momento do engaste: seta dupla, vetor pela regra da mão direita
            {
                var second = head - u * 8;
                ctx.DrawGeometry(rBrush, null, Poly([second, second - u * 9 + n * 4, second - u * 9 - n * 4]));
            }
        }

        var face = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);
        var l = Localizer.Instance;
        var text = Brush("R.Text", Colors.White);
        var halo = Brush("R.Bg1", Colors.Black);
        foreach (var label in f.ResultLabels)
        {
            var units = _vm!.Display.Units;
            var q = label.Unit == "kN·m" ? Reacao.Editor.Scene.Quantity.Moment : Reacao.Editor.Scene.Quantity.Force;
            var ft = new FormattedText(units.Format(label.Value, q, l.Culture), l.Culture, FlowDirection.LeftToRight,
                face, 10.5, text);
            var at = P(label.P) - new Vector(ft.Width / 2, ft.Height / 2);
            ctx.DrawRectangle(halo, null, new Rect(at.X - 3, at.Y - 1, ft.Width + 6, ft.Height + 2), 3, 3);
            ctx.DrawText(ft, at);
        }
    }

    /// <summary>Setas das cargas do caso ativo, com o valor (kN ou kN/m).</summary>
    /// <summary>Panos de carga: contorno tracejado, preenchimento leve e o valor do caso ativo no centro.</summary>
    /// <summary>Lajes como um objeto só (como no CYPE 3D): a face, o contorno e "L1 · 12 cm"; a malha só com o botão Malha.</summary>
    // Laje pintada pela verificação das lajes (faixa do concreto), como as barras.
    private Color SlabColor(int plate, Color concrete) =>
        _vm!.Display.PlateColorOverride?.TryGetValue(plate, out var c) == true ? Color.FromUInt32(c) : concrete;

    private void DrawPlates(DrawingContext ctx, Frame f, bool shapes)
    {
        if (f.Plates.Count == 0)
            return;
        var shell = Res("R.Shell", Color.FromArgb(90, 61, 139, 253));
        var fill = new SolidColorBrush(shell);
        var edge = new Pen(new SolidColorBrush(Color.FromArgb(220, shell.R, shell.G, shell.B)), 1.4);
        var sel = Res("R.Selection", Colors.DodgerBlue);
        var selFill = new SolidColorBrush(Color.FromArgb(110, sel.R, sel.G, sel.B));
        var selPen = new Pen(new SolidColorBrush(sel), 2.2);
        var hoverFill = new SolidColorBrush(Color.FromArgb(70, sel.R, sel.G, sel.B));
        var meshPen = new Pen(new SolidColorBrush(Color.FromArgb(120, 255, 255, 255)), 0.6);
        foreach (var e in shapes ? f.PlateMesh : [])
            ctx.DrawGeometry(null, meshPen, Poly(e.Select(P).ToList()));
        foreach (var (points, id, _, _, openings) in shapes ? f.Plates : [])
        {
            var pts = points.Select(P).ToList();
            var selected = _vm!.Interaction.Selection.Plates.Contains(id);
            var hovered = IsHover(_vm.Hover, PickKind.Plate, id);
            // Abertura vazada (par-ímpar) e marcada com o X do desenho de formas.
            var holes = openings.Where(o => o.Length >= 3).Select(o => o.Select(P).ToList()).ToList();
            var shape = new GeometryGroup { FillRule = FillRule.EvenOdd, Children = [Poly(pts), .. holes.Select(Poly)] };
            var plain = _vm.Display.PlateColorOverride?.TryGetValue(id, out var pc) == true
                ? new SolidColorBrush(Color.FromArgb(150, (byte)(pc >> 16), (byte)(pc >> 8), (byte)pc)) : fill;
            ctx.DrawGeometry(selected ? selFill : hovered ? hoverFill : plain, selected ? selPen : edge, shape);
            foreach (var h in holes.Where(h => h.Count == 4))
            {
                ctx.DrawLine(edge, h[0], h[2]);
                ctx.DrawLine(edge, h[1], h[3]);
            }
        }

        if (shapes)
            Strokes(ctx, f.PlateTendons, Res("R.Warn", Colors.Orange), 1.6);
    }

    /// <summary>Lajes como no Eberick: o nome em cima, as setas do sentido no centro e o tipo com a altura embaixo.</summary>
    private void DrawPlateLabels(DrawingContext ctx, Frame f, LabelLayout layout, double letter)
    {
        if (f.Plates.Count == 0)
            return;
        var l = Localizer.Instance;
        var brush = Brush("R.Text", Colors.White);
        var name = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);
        var pen = new Pen(Brush("R.Ok", Colors.LimeGreen), 1.4) { LineCap = PenLineCap.Round };
        var spans = f.PlateSpans.ToLookup(s => s.Id);
        var plates = _vm!.Scene.Plates.ToDictionary(p => p.Id);
        foreach (var (points, id, load, t, _) in f.Plates)
        {
            var plate = plates[id];
            var c = new Point(points.Average(p => p.X), points.Average(p => p.Y));
            var room = points.Max(p => p.X) - points.Min(p => p.X);
            var (up, side) = (2.0, 2.0);
            foreach (var (a, b, _) in spans[id])
            {
                var (pa, pb) = (P(a), P(b));
                if (((Vector)(pb - pa)).Length < 14)
                    continue;
                ctx.DrawLine(pen, pa, pb);
                ArrowHead(ctx, pen, pb, pb - pa);
                ArrowHead(ctx, pen, pa, pa - pb);
                up = Math.Max(up, Math.Abs(pb.Y - pa.Y) / 2 + 5);
                side = Math.Max(side, Math.Abs(pb.X - pa.X) / 2 + 7);
            }

            // Letra menor até caber na laje; o que nem assim cabe espera a vista chegar mais perto.
            FormattedText? Fit(string s, double size, Typeface face)
            {
                FormattedText Text(double z) => new(s, l.Culture, FlowDirection.LeftToRight, face, z, brush);
                size = Math.Min(size, size * room / Text(size).Width);
                return size < LabelLayout.MinSize ? null : Text(size);
            }

            // Nome em cima das setas ou, com o lugar ocupado, ao lado delas.
            if (Fit(plate.Name, letter * 1.1, name) is not { } title
                || !new Point[] { new(-title.Width / 2, -up - title.Height), new(side, -title.Height / 2), new(-side - title.Width, -title.Height / 2) }
                    .Any(q => Annotate(ctx, layout, title, c, 0, q)))
                continue;
            var text = $"h = {((plate.Drawing?.Height ?? t) * 100).ToString("0.#", l.Culture)} cm";
            if (plate.Drawing is not null)
                text = l["slab.type." + plate.Type] + " · " + text;
            if (load != 0)
                text += $" · {Math.Abs(load).ToString("0.##", l.Culture)} kN/m²";
            if (_vm.Display.LoadLabels is { } loads)
                text = loads.GetValueOrDefault((false, id), "");
            if (text.Length > 0 && Fit(text, letter, Typeface.Default) is { } detail)
                Annotate(ctx, layout, detail, c, 0, new Point(-detail.Width / 2, up));
        }
    }

    /// <summary>Escadas na planta: contorno, espelhos e a seta de subida, por cima do concreto e por baixo de nós, cargas e textos.</summary>
    private void DrawStairs(DrawingContext ctx, Frame f)
    {
        var sel = Res("R.Selection", Colors.DodgerBlue);
        var concrete = Res("R.Concrete", Color.FromRgb(0xBD, 0xB8, 0xAE));
        var pen = new Pen(new SolidColorBrush(Res("R.SteelEdge", Colors.Black)), 1);
        foreach (var s in f.Stairs)
        {
            var tone = _vm!.Interaction.Selection.Stairs.Contains(s.Id) ? Mix(concrete, sel, 0.8) : IsHover(_vm.Hover, PickKind.Stair, s.Id) ? Mix(concrete, sel, 0.55) : concrete;
            StairSymbolLines(ctx, pen, new SolidColorBrush(tone), s.Outline.Select(P).ToList(), s.Lines.Select(l => (P(l.A), P(l.B))), P(s.From), P(s.To));
        }
    }

    /// <summary>"E1  10 × 17,5 / 28" (espelhos × altura / piso) ao longo da seta de subida.</summary>
    private void DrawStairLabels(DrawingContext ctx, Frame f, LabelLayout layout, double letter)
    {
        foreach (var s in f.Stairs)
        {
            var (a, b) = (P(s.From), P(s.To));
            var dir = (Vector)(b - a);
            var angle = Math.Atan2(dir.Y, dir.X);
            if (Math.Cos(angle) < -1e-6 || Math.Abs(Math.Cos(angle)) <= 1e-6 && angle > 0)
                angle += Math.PI; // o texto não fica de cabeça para baixo
            var text = new FormattedText(s.Label, Localizer.Instance.Culture, FlowDirection.LeftToRight, Typeface.Default, letter, Brush("R.Text", Colors.White));
            if (text.Width < dir.Length)
                Annotate(ctx, layout, text, a + dir / 2, angle, new Point(-text.Width / 2, 3));
        }
    }

    private static void StairSymbolLines(DrawingContext ctx, Pen pen, IBrush fill, IReadOnlyList<Point> outline, IEnumerable<(Point A, Point B)> lines, Point from, Point to)
    {
        ctx.DrawGeometry(fill, pen, Poly(outline));
        foreach (var (a, b) in lines)
            ctx.DrawLine(pen, a, b);
        // Linha de subida: bolinha na saída e seta na chegada.
        ctx.DrawEllipse(pen.Brush, null, from, 2.5, 2.5);
        ctx.DrawLine(pen, from, to);
        ArrowHead(ctx, pen, to, to - from);
    }

    /// <summary>O que os textos da planta não cobrem: vigas, pilares, bolinhas dos eixos e setas do sentido das lajes.</summary>
    private static void BlockDrawing(Frame f, LabelLayout layout)
    {
        foreach (var b in f.BeamLabels)
            layout.Block(b.P, b.Angle, b.Length, 2 * b.Half);
        foreach (var c in f.ColumnLabels)
        {
            var (min, max) = (new Vec2(c.Outline.Min(p => p.X), c.Outline.Min(p => p.Y)), new Vec2(c.Outline.Max(p => p.X), c.Outline.Max(p => p.Y)));
            layout.Block((min + max) * 0.5, 0, max.X - min.X, max.Y - min.Y);
        }

        if (f.BeamLabels.Count + f.ColumnLabels.Count > 0)
            foreach (var a in f.GridAxes)
            {
                var u = (a.B - a.A) * (AxisBubble / Math.Max((a.B - a.A).Length, 1e-9));
                layout.Block(a.A - u, 0, 2 * AxisBubble, 2 * AxisBubble);
                layout.Block(a.B + u, 0, 2 * AxisBubble, 2 * AxisBubble);
            }

        foreach (var (a, b, _) in f.PlateSpans)
            if ((b - a).Length >= 14)
                layout.Block((a + b) * 0.5, Math.Atan2(b.Y - a.Y, b.X - a.X), (b - a).Length, 8);
    }

    /// <summary>Texto de anotação sobre fundo da vista, girado em torno de <paramref name="at"/>; não entra se cair sobre outro ou sobre o desenho.</summary>
    private bool Annotate(DrawingContext ctx, LabelLayout layout, FormattedText text, Point at, double angle, Point offset, bool always = false)
    {
        var turn = Matrix.CreateRotation(angle) * Matrix.CreateTranslation(at.X, at.Y);
        var box = new Rect(offset, new Size(text.Width, text.Height));
        var center = turn.Transform(box.Center);
        if (!layout.TryPlace(new Vec2(center.X, center.Y), angle, box.Width, box.Height) && !always)
            return false;
        using var _ = ctx.PushTransform(turn);
        ctx.DrawRectangle(new SolidColorBrush(Res("R.Canvas", Colors.Black), 0.6), null, box, 2, 2);
        ctx.DrawText(text, offset);
        return true;
    }

    /// <summary>
    /// Planta de um nível: nome e seção ao longo da viga, em cima dela, e a carga lançada embaixo (permanente + variável);
    /// pilares pelo nome no canto, com a seção cheia quando o pilar morre no pavimento. A letra diminui para caber na viga; sem lugar livre, o texto não entra.
    /// </summary>
    private void DrawPieceLabels(DrawingContext ctx, Frame f, LabelLayout layout, double letter)
    {
        if (f.BeamLabels.Count == 0 && f.ColumnLabels.Count == 0)
            return;
        var l = Localizer.Instance;
        var units = _vm!.Display.Units;
        var brush = Brush("R.Text", Colors.White);
        var load = _vm.Display.ActiveCaseColor is { } argb ? new SolidColorBrush(Color.FromUInt32(argb)) : Brush("R.Load", Colors.OrangeRed);
        FormattedText Text(string s, double size, IBrush color, FontWeight weight = FontWeight.Normal) =>
            new(s, l.Culture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default, FontStyle.Normal, weight), size, color);
        var fill = Brush("R.Selection", Colors.DodgerBlue);
        foreach (var c in f.ColumnLabels)
        {
            if (c.State == ColumnState.Ends)
                ctx.DrawGeometry(fill, null, Poly(c.Outline.Select(P).ToList()));
            var state = c.State switch { ColumnState.Ends => $" ({l["plan.column.ends"]})", ColumnState.Starts => $" ({l["plan.column.starts"]})", _ => "" };
            // O canto livre entre os quatro; com os quatro ocupados, o de cima à direita, porque pilar não fica sem nome.
            var text = Text(c.Name + state, letter * 1.15, brush, FontWeight.SemiBold);
            var (x0, x1) = (c.Outline.Min(p => p.X) - 2 - text.Width, c.Outline.Max(p => p.X) + 2);
            var (y0, y1) = (c.Outline.Min(p => p.Y) - 1 - text.Height, c.Outline.Max(p => p.Y) + 1);
            if (!new[] { (x1, y0), (x0, y0), (x1, y1), (x0, y1) }.Any(q => Annotate(ctx, layout, text, new Point(q.Item1, q.Item2), 0, default)))
                Annotate(ctx, layout, text, new Point(x1, y0), 0, default, always: true);
        }

        // Meio do trecho e, se ocupado, mais para os lados; depois o mesmo com a menor letra.
        bool Along(BeamLabelPrim b, string s, IBrush color, double size, bool above)
        {
            size = Math.Min(size, size * b.Length / Text(s, size, color).Width);
            foreach (var z in size > LabelLayout.MinSize ? new[] { size, LabelLayout.MinSize } : [size])
            {
                if (z < LabelLayout.MinSize - 1e-6)
                    return false;
                var text = Text(s, z, color);
                var y = above ? -b.Half - text.Height - 1 : b.Half + 1;
                var free = Math.Max(0, (b.Length - text.Width) / 2);
                if (new[] { 0, -0.5, 0.5, -1, 1 }.Any(k => Annotate(ctx, layout, text, P(b.P), b.Angle, new Point(k * free - text.Width / 2, y))))
                    return true;
            }

            return false;
        }

        foreach (var b in f.BeamLabels)
        {
            if (!Along(b, $"{b.Name}  {b.Section}", brush, letter, above: true) && !Along(b, b.Name, brush, letter, above: true))
                continue;
            const Reacao.Editor.Scene.Quantity q = Reacao.Editor.Scene.Quantity.ForcePerLength;
            var (g, v) = (Math.Abs(b.Permanent) > 1e-6, Math.Abs(b.Variable) > 1e-6);
            if (!g && !v)
                continue;
            var value = g && v ? units.Convert(b.Permanent, q).ToString("0.##", l.Culture) + " + " + units.Format(b.Variable, q, l.Culture)
                : units.Format(g ? b.Permanent : b.Variable, q, l.Culture);
            Along(b, value, load, letter, above: false);
        }
    }

    private void DrawPanels(DrawingContext ctx, Frame f)
    {
        if (f.Panels.Count == 0)
            return;
        var color = _vm!.Display.ActiveCaseColor is { } argb ? Color.FromUInt32(argb) : Res("R.Load", Colors.OrangeRed);
        // Com as cores do aproveitamento, o pano laranja se confundia com "atende com pendência": fica cinza (percurso de novato, 26/12).
        if (_vm.Display.MemberColorOverride is not null)
            color = Color.FromArgb(150, 140, 140, 140);
        var pen = new Pen(new SolidColorBrush(color), 1.2) { DashStyle = DashStyle.Dash };
        var fill = new SolidColorBrush(Color.FromArgb(28, color.R, color.G, color.B));
        var sel = Res("R.Selection", Colors.DodgerBlue);
        var selPen = new Pen(new SolidColorBrush(sel), 2);
        var selFill = new SolidColorBrush(Color.FromArgb(70, sel.R, sel.G, sel.B));
        var hoverFill = new SolidColorBrush(Color.FromArgb(40, sel.R, sel.G, sel.B));
        foreach (var (points, id, load) in f.Panels)
        {
            var pts = points.Select(P).ToList();
            var selected = _vm.Interaction.Selection.Panels.Contains(id);
            var hovered = IsHover(_vm.Hover, PickKind.Panel, id);
            var plain = _vm.Display.PanelColorOverride?.TryGetValue(id, out var pc) == true
                ? new SolidColorBrush(Color.FromArgb(150, (byte)(pc >> 16), (byte)(pc >> 8), (byte)pc)) : fill;
            ctx.DrawGeometry(selected ? selFill : hovered ? hoverFill : plain, selected ? selPen : pen, Poly(pts));
            var c = new Point(pts.Average(p => p.X), pts.Average(p => p.Y));
            var text = load == 0
                ? $"P{id}"
                : $"P{id} · {Math.Abs(load).ToString("0.##", Localizer.Instance.Culture)} kN/m²"; // shortcut: kN/m² fixo, sem unidade de exibição para carga por área
            if (_vm.Display.LoadLabels is { } loads)
                text = loads.GetValueOrDefault((true, id), ""); // o pano gêmeo, sem carga aqui, escreveria o nome por cima
            var ft = new FormattedText(text, Localizer.Instance.Culture, FlowDirection.LeftToRight, Typeface.Default, 11,
                _vm.Display.LoadLabels is null ? new SolidColorBrush(color) : Brush("R.Text", Colors.White));
            ctx.DrawText(ft, c - new Vector(ft.Width / 2, ft.Height / 2) + new Vector(0, 14));
        }

        // Para onde a carga caminha (seta de duas pontas) e as cargas do caso (direção e sentido).
        var spanPen = new Pen(new SolidColorBrush(color), 1.6) { LineCap = PenLineCap.Round };
        foreach (var (a, b, _) in f.PanelSpans)
        {
            var (pa, pb) = (P(a), P(b));
            ctx.DrawLine(spanPen, pa, pb);
            ArrowHead(ctx, spanPen, pb, pb - pa);
            ArrowHead(ctx, spanPen, pa, pa - pb);
        }

        var forcePen = new Pen(new SolidColorBrush(color), 1.3) { LineCap = PenLineCap.Round };
        foreach (var arrow in f.PanelForces)
        {
            var (tail, head) = (P(arrow.Tail), P(arrow.Head));
            ctx.DrawLine(forcePen, tail, head);
            ArrowHead(ctx, forcePen, head, head - tail);
        }
    }

    private static void ArrowHead(DrawingContext ctx, Pen pen, Point tip, Vector direction)
    {
        var len = Math.Sqrt(direction.X * direction.X + direction.Y * direction.Y);
        if (len < 1)
            return;
        var u = direction / len;
        var n = new Vector(-u.Y, u.X);
        ctx.DrawLine(pen, tip, tip - u * 8 + n * 4);
        ctx.DrawLine(pen, tip, tip - u * 8 - n * 4);
    }

    private void DrawLoads(DrawingContext ctx, Frame f)
    {
        if (f.Arrows.Count == 0 && f.LoadLabels.Count == 0)
            return;
        var color = _vm!.Display.ActiveCaseColor is { } argb ? Color.FromUInt32(argb) : Res("R.Load", Colors.OrangeRed);
        var brush = new SolidColorBrush(color);
        var pen = new Pen(brush, 1.5) { LineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        var thin = new Pen(brush, 1);
        foreach (var (a, b) in f.LoadLines)
            ctx.DrawLine(thin, P(a), P(b));
        var selection = _vm.Interaction.Selection.Loads;
        var hover = _vm.Hover is { Kind: PickKind.Load, Load: { } hl } ? hl : null;
        var selectedBrush = new SolidColorBrush(Res("R.Selection", Colors.DodgerBlue));
        var selectedPen = new Pen(selectedBrush, 2.2) { LineCap = PenLineCap.Round };
        foreach (var arrow in f.Arrows)
        {
            var head = P(arrow.Head);
            var tail = P(arrow.Tail);
            var picked = arrow.Load is { } al && (selection.Contains(al) || ReferenceEquals(al, hover));
            ctx.DrawLine(picked ? selectedPen : pen, tail, head);
            var d = head - tail;
            var len = Math.Sqrt(d.X * d.X + d.Y * d.Y);
            if (len < 1)
                continue;
            var u = d / len;
            var n = new Vector(-u.Y, u.X);
            var size = arrow.IsNodal ? 8 : 5.5;
            ctx.DrawGeometry(picked ? selectedBrush : brush, null, Poly([head, head - u * size + n * (size * 0.45), head - u * size - n * (size * 0.45)]));
            if (arrow.IsMoment) // seta dupla: vetor do momento pela regra da mão direita
            {
                var second = head - u * size * 0.9;
                ctx.DrawGeometry(picked ? selectedBrush : brush, null, Poly([second, second - u * size + n * (size * 0.45), second - u * size - n * (size * 0.45)]));
            }
        }

        var face = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);
        var l = Localizer.Instance;
        foreach (var label in f.LoadLabels)
        {
            if (label.Imposed is var (symbol, unit))
            {
                var t = new FormattedText($"{symbol} = {label.Value.ToString("+0.###;−0.###", l.Culture)} {unit}", l.Culture,
                    FlowDirection.LeftToRight, face, 10.5, brush);
                ctx.DrawText(t, P(label.P) - new Vector(t.Width / 2, t.Height + 2 - label.Row * (t.Height + 1)));
                continue;
            }

            var text = new FormattedText(_vm!.Display.Units.Format(label.Value,
                    label.IsMoment ? Reacao.Editor.Scene.Quantity.Moment : label.IsNodal ? Reacao.Editor.Scene.Quantity.Force : Reacao.Editor.Scene.Quantity.ForcePerLength, l.Culture), l.Culture,
                FlowDirection.LeftToRight, face, 10.5, brush);
            ctx.DrawText(text, P(label.P) - new Vector(text.Width / 2, text.Height + 2));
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

    /// <summary>Marcador do ponto de atração da ferramenta: quadrado (nó), triângulo (meio), xis (grade), cruz (livre).</summary>
    /// <summary>Contorno da placa em andamento: cantos e lados já clicados.</summary>
    private void DrawOutline(DrawingContext ctx)
    {
        var pts = _vm!.Interaction.Outline;
        if (pts.Count == 0)
            return;
        var color = Res("R.Warn", Colors.Orange);
        var pen = new Pen(new SolidColorBrush(color), 1.8) { LineJoin = PenLineJoin.Round };
        var screen = pts.Select(p => _vm.Camera.Project(p, Bounds.Width, Bounds.Height)).Where(s => s.Visible).Select(s => P(s.Screen)).ToList();
        if (screen.Count >= 3)
            ctx.DrawGeometry(new SolidColorBrush(Color.FromArgb(40, color.R, color.G, color.B)), null, Poly(screen));
        for (var i = 0; i + 1 < screen.Count; i++)
            ctx.DrawLine(pen, screen[i], screen[i + 1]);
        foreach (var p in screen)
            ctx.DrawEllipse(new SolidColorBrush(color), null, p, 3.5, 3.5);
        if (screen.Count >= 3)
            ctx.DrawEllipse(null, pen, screen[0], 7, 7); // clique aqui para fechar
    }

    /// <summary>Cota da última medida: linha com traços nas pontas e o comprimento no meio.</summary>
    /// <summary>Elementos da mensagem escolhida: barras com traço grosso e nós com anel, laranja no aviso e vermelho no erro.</summary>
    private void DrawFlagged(DrawingContext ctx)
    {
        if (_vm!.Interaction.Flagged is not { } f)
            return;
        var color = f.IsError ? Res("R.Danger", Colors.Red) : Res("R.Warn", Colors.Orange);
        var pen = new Pen(new SolidColorBrush(color, 0.6), 10) { LineCap = PenLineCap.Round }; // largo: a seleção azul fica no meio
        var (w, h) = (Bounds.Width, Bounds.Height);
        foreach (var (a, b) in f.Segments)
        {
            var (pa, pb) = (_vm.Camera.Project(a, w, h), _vm.Camera.Project(b, w, h));
            if (pa.Visible && pb.Visible)
                ctx.DrawLine(pen, P(pa.Screen), P(pb.Screen));
        }

        var ring = new Pen(new SolidColorBrush(color), 2.2);
        foreach (var p in f.Points)
        {
            var pp = _vm.Camera.Project(p, w, h);
            if (pp.Visible)
                ctx.DrawEllipse(null, ring, P(pp.Screen), 9, 9);
        }
    }

    private void DrawMeasure(DrawingContext ctx)
    {
        if (_vm!.Interaction.Measured is not var (a, b))
            return;
        var (pa, pb) = (_vm.Camera.Project(a, Bounds.Width, Bounds.Height), _vm.Camera.Project(b, Bounds.Width, Bounds.Height));
        if (!pa.Visible || !pb.Visible)
            return;
        var brush = new SolidColorBrush(Res("R.Warn", Colors.Orange));
        var pen = new Pen(brush, 1.4) { LineCap = PenLineCap.Round };
        var (s, e) = (P(pa.Screen), P(pb.Screen));
        ctx.DrawLine(pen, s, e);
        var d = e - s;
        var len = Math.Sqrt(d.X * d.X + d.Y * d.Y);
        var n = len < 1 ? new Vector(0, -1) : new Vector(-d.Y, d.X) / len;
        foreach (var p in new[] { s, e })
            ctx.DrawLine(pen, p - n * 6, p + n * 6);
        var l = Localizer.Instance;
        var text = new FormattedText((b - a).Length.ToString("0.000", l.Culture) + " m", l.Culture, FlowDirection.LeftToRight,
            new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold), 11, brush);
        ctx.DrawText(text, (s + e) / 2 + n * 4 - new Vector(text.Width / 2, text.Height));
    }

    private void DrawSnap(DrawingContext ctx)
    {
        if (_vm!.SnapPreview is not { } s)
            return;
        var color = Res("R.Warn", Colors.Orange);
        var pen = new Pen(new SolidColorBrush(color), 1.8) { LineJoin = PenLineJoin.Round, LineCap = PenLineCap.Round };
        var p = P(s.Screen);
        const double r = 6;
        switch (s.Kind)
        {
            case SnapKind.Node or SnapKind.Endpoint:
                ctx.DrawRectangle(null, pen, new Rect(p.X - r, p.Y - r, 2 * r, 2 * r));
                break;
            case SnapKind.Midpoint:
                ctx.DrawGeometry(null, pen, Poly([new(p.X, p.Y - r), new(p.X + r, p.Y + r * 0.8), new(p.X - r, p.Y + r * 0.8)]));
                break;
            case SnapKind.Grid or SnapKind.Intersection:
                ctx.DrawLine(pen, p + new Vector(-r, -r), p + new Vector(r, r));
                ctx.DrawLine(pen, p + new Vector(-r, r), p + new Vector(r, -r));
                break;
            case SnapKind.Perpendicular:
                // Símbolo do AutoCAD: um canto em L com o quadradinho do ângulo reto.
                ctx.DrawLine(pen, p + new Vector(-r, r), p + new Vector(r, r));
                ctx.DrawLine(pen, p + new Vector(-r, r), p + new Vector(-r, -r));
                ctx.DrawLine(pen, p + new Vector(-r, 0), p + new Vector(0, 0));
                ctx.DrawLine(pen, p + new Vector(0, 0), p + new Vector(0, r));
                break;
            case SnapKind.Center:
                ctx.DrawEllipse(null, pen, p, r, r);
                ctx.DrawEllipse(new SolidColorBrush(color), null, p, 1.6, 1.6);
                break;
            case SnapKind.Tangent:
                // Círculo com a reta tangente por cima, como no AutoCAD.
                ctx.DrawEllipse(null, pen, p + new Vector(0, 2), r * 0.75, r * 0.75);
                ctx.DrawLine(pen, p + new Vector(-r, -r * 0.6), p + new Vector(r, -r * 0.6));
                break;
            case SnapKind.Extension:
                // Reta pontilhada do prolongamento e um "+" no ponto.
                ctx.DrawLine(new Pen(new SolidColorBrush(color), 1.2) { DashStyle = DashStyle.Dot }, p + new Vector(-2 * r, 0), p + new Vector(2 * r, 0));
                ctx.DrawLine(pen, p + new Vector(-r / 2, -r / 2), p + new Vector(r / 2, r / 2));
                ctx.DrawLine(pen, p + new Vector(-r / 2, r / 2), p + new Vector(r / 2, -r / 2));
                break;
            case SnapKind.Nearest:
                // Ampulheta, como o "próximo" do AutoCAD.
                ctx.DrawGeometry(null, pen, Poly([new(p.X - r, p.Y - r), new(p.X + r, p.Y - r), new(p.X - r, p.Y + r), new(p.X + r, p.Y + r)]));
                break;
            default:
                ctx.DrawLine(pen, p + new Vector(-r, 0), p + new Vector(r, 0));
                ctx.DrawLine(pen, p + new Vector(0, -r), p + new Vector(0, r));
                break;
        }

        // Corte: caixa da profundidade da linha até o cursor e a seta do lado para onde se olha.
        if (_vm.Interaction.Tool == ViewModels.ToolMode.ViewSection && _vm.Interaction.Outline is [var a0, var b0])
        {
            var along = new Vec3(b0.X - a0.X, b0.Y - a0.Y, 0);
            if (along.Length > 1e-9)
            {
                var n = new Vec3(-along.Y, along.X, 0) * (1 / along.Length);
                var depth = Vec3.Dot(s.Point - a0, n);
                Point Sc(Vec3 w) => P(_vm.Camera.Project(w, Bounds.Width, Bounds.Height).Screen);
                var quad = new[] { Sc(a0), Sc(b0), Sc(b0 + n * depth), Sc(a0 + n * depth) };
                ctx.DrawGeometry(new SolidColorBrush(Color.FromArgb(34, color.R, color.G, color.B)),
                    new Pen(new SolidColorBrush(color), 1) { DashStyle = DashStyle.Dash }, Poly(quad));
                var mid = (a0 + b0) * 0.5;
                var tip = Sc(mid + n * (Math.Sign(depth == 0 ? 1 : depth) * Math.Min(Math.Abs(depth) * 0.5 + 0.3, 1.5)));
                var from = Sc(mid);
                ctx.DrawLine(new Pen(new SolidColorBrush(color), 2.2) { LineCap = PenLineCap.Round }, from, tip);
                Vector dir = tip - from;
                if (dir.Length > 1)
                {
                    var u = dir / dir.Length;
                    var w = new Vector(-u.Y, u.X);
                    ctx.DrawGeometry(new SolidColorBrush(color), null, Poly([tip, tip - u * 9 + w * 5, tip - u * 9 - w * 5]));
                }
            }
        }

        foreach (var run in _vm.Interaction.StairPreview?.Invoke(s.Point) ?? [])
        {
            var symbol = StairSymbol.Of(run);
            Point Sc(Vec3 w) => P(_vm.Camera.Project(w, Bounds.Width, Bounds.Height).Screen);
            StairSymbolLines(ctx, new Pen(new SolidColorBrush(color), 1.2), new SolidColorBrush(Color.FromArgb(40, color.R, color.G, color.B)),
                symbol.Outline.Select(Sc).ToList(), symbol.Lines.Select(l => (Sc(l.A), Sc(l.B))), Sc(symbol.From), Sc(symbol.To));
        }

        if (_vm.Interaction.LastPoint is { } last)
        {
            var (a, _, visible) = _vm.Camera.Project(last, Bounds.Width, Bounds.Height);
            if (visible)
            {
                ctx.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(150, color.R, color.G, color.B)), 1) { DashStyle = DashStyle.Dash }, P(a), p);
                DrawDynamicDimension(ctx, last, s.Point, P(a), p, color);
            }
        }
    }

    /// <summary>
    /// Cota dinâmica do trecho em andamento, como no CYPE 3D: comprimento e ângulo junto da linha; o que se digita aparece
    /// no lugar e, com Enter, vira o comprimento na direção do cursor.
    /// </summary>
    private void DrawDynamicDimension(DrawingContext ctx, Vec3 from, Vec3 to, Point a, Point b, Color color)
    {
        var (length, angle) = CoordinateInput.Measure(from, to, _vm!.WorkPlane);
        if (length < 1e-6)
            return;
        var culture = Localizer.Instance.Culture;
        var typed = _vm.Interaction.Typed;
        var units = _vm.Display.Units;
        var text = typed.Length > 0
            ? typed + " " + units.LengthSymbol
            : string.Format(culture, "{0:0.###} {1}  < {2:0.0}°", units.Convert(length, Quantity.Length), units.LengthSymbol, angle);
        var face = new Typeface(FontFamily.Default, FontStyle.Normal, typed.Length > 0 ? FontWeight.Bold : FontWeight.Normal);
        var ft = new FormattedText(text, culture, FlowDirection.LeftToRight, face, 12, Brush("R.Text", Colors.White));
        Vector along = b - a;
        var normal = along.Length > 1 ? new Vector(-along.Y, along.X) / along.Length : new Vector(0, -1);
        if (normal.Y > 0)
            normal = -normal;
        var mid = a + along * 0.5 + normal * 18;
        var box = new Rect(mid.X - ft.Width / 2 - 6, mid.Y - ft.Height / 2 - 3, ft.Width + 12, ft.Height + 6);
        ctx.DrawRectangle(Brush("R.Bg2", Colors.Black), new Pen(new SolidColorBrush(color), typed.Length > 0 ? 1.6 : 1), box, 4, 4);
        ctx.DrawText(ft, new Point(box.X + 6, box.Y + 3));
    }

    /// <summary>Retângulo de seleção: janela (contínuo, azul) ou cruzada (tracejado, verde), como no AutoCAD.</summary>
    private void DrawBand(DrawingContext ctx)
    {
        if (_pressAt is not { } a || _bandEnd is not { } b)
            return;
        var crossing = b.X < a.X;
        var color = crossing ? Res("R.Ok", Colors.SeaGreen) : Res("R.Selection", Colors.DodgerBlue);
        var fill = new SolidColorBrush(Color.FromArgb(36, color.R, color.G, color.B));
        var pen = new Pen(new SolidColorBrush(color), 1) { DashStyle = crossing ? DashStyle.Dash : null };
        ctx.DrawRectangle(fill, pen, new Rect(a, b).Normalize());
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

        if (props.IsRightButtonPressed)
            _rightAt = pos;

        if (props.IsLeftButtonPressed)
        {
            _pressAt = pos;
            _bandEnd = null;
            _pressModifiers = e.KeyModifiers;
            _pressClicks = e.ClickCount;
            e.Pointer.Capture(this);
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
        _pointer = pos;
        if (_drag != DragMode.None && _last is { } last)
        {
            var d = pos - last;
            _last = pos;
            if (_drag == DragMode.Pan)
                _vm.Pan(d.X, d.Y);
            else
                _vm.Orbit(d.X, d.Y);
        }

        if (_pressAt is { } start && !_vm.Interaction.IsPointTool
            && (_bandEnd is not null || Math.Abs(pos.X - start.X) + Math.Abs(pos.Y - start.Y) > 5))
        {
            _bandEnd = pos;
            InvalidateVisual();
            return;
        }

        var cube = _vm.CanOrbit ? ViewCube.HitTest(_vm.Camera, CubeCenter, CubeSize, V(pos)) : null;
        if (cube?.NameKey != _cubeHover?.NameKey)
        {
            _cubeHover = cube;
            InvalidateVisual();
        }

        _vm.PointerMoved(V(pos), _drag == DragMode.None && cube is null ? _frame : null);
    }

    /// <summary>Onde o botão direito foi apertado: soltar sem arrastar numa ferramenta de pontos vale como Enter.</summary>
    private Point? _rightAt;

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.InitialPressMouseButton == MouseButton.Right && _rightAt is { } r && _vm is not null)
        {
            _rightAt = null;
            var p = e.GetPosition(this);
            if (_vm.Interaction.IsPointTool && Math.Abs(p.X - r.X) + Math.Abs(p.Y - r.Y) < 5)
            {
                _vm.Interaction.Confirm?.Invoke();
                InvalidateVisual();
            }
        }

        if (_pressAt is { } start && _vm is not null && e.InitialPressMouseButton == MouseButton.Left)
        {
            var modifier = _pressModifiers.HasFlag(KeyModifiers.Control) ? ViewModels.SelectionModifier.Toggle
                : _pressModifiers.HasFlag(KeyModifiers.Shift) ? ViewModels.SelectionModifier.Add
                : ViewModels.SelectionModifier.Replace;
            if (_bandEnd is { } end)
                _vm.BoxSelect(V(start), V(end), _frame, modifier);
            else
            {
                _vm.Click(V(e.GetPosition(this)), _frame, modifier);
                if (_pressClicks == 2 && !_vm.Interaction.IsPointTool && _vm.Interaction.Selection is { Count: 1 } one)
                {
                    if (one.Members.Count == 1)
                        _vm.Interaction.OpenMember?.Invoke(one.Members.First());
                    else if (one.Plates.Count == 1)
                        _vm.Interaction.OpenPlate?.Invoke(one.Plates.First());
                }
            }
            _pressAt = null;
            _bandEnd = null;
            e.Pointer.Capture(null);
            e.Handled = true;
            InvalidateVisual();
            return;
        }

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

    /// <summary>Polilinhas de uma cor num desenho só (<see cref="StrokeBatch"/>).</summary>
    private void Strokes(DrawingContext ctx, IEnumerable<Vec2[]> lines, Color color, double thickness)
    {
        var segments = new List<float>();
        foreach (var line in lines)
        {
            var step = _vm!.Simplified ? 4 : 1;
            for (var i = 0; i + 1 < line.Length; i += step)
            {
                var j = Math.Min(i + step, line.Length - 1);
                segments.Add((float)line[i].X);
                segments.Add((float)line[i].Y);
                segments.Add((float)line[j].X);
                segments.Add((float)line[j].Y);
            }
        }

        if (segments.Count > 0)
            ctx.Custom(new StrokeBatch(new Rect(Bounds.Size), color.ToUInt32(), thickness, segments.ToArray(), fast: _vm!.Simplified));
    }

    /// <summary>Várias polilinhas (ou polígonos, com <paramref name="closed"/>) numa geometria só, para um desenho só.</summary>
    private static StreamGeometry Figures(IEnumerable<Vec2[]> lines, bool closed)
    {
        var g = new StreamGeometry();
        using var c = g.Open();
        foreach (var line in lines)
        {
            if (line.Length < 2)
                continue;
            c.BeginFigure(P(line[0]), closed);
            for (var i = 1; i < line.Length; i++)
                c.LineTo(P(line[i]));
            c.EndFigure(closed);
        }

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
        // Na folha do PDF o controle não está em janela nenhuma: as cores vêm direto do aplicativo, no tema claro.
        if (_vm?.ForPaper == true ? Application.Current!.TryGetResource(key, Avalonia.Styling.ThemeVariant.Light, out var value)
            : this.TryFindResource(key, ActualThemeVariant, out value))
        {
            if (value is Color c)
                return c;
            if (value is ISolidColorBrush b)
                return b.Color;
            if (value is IGradientBrush { GradientStops.Count: > 0 } g) // fundo da vista (R.Canvas): a cor do centro
                return g.GradientStops[0].Color;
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
