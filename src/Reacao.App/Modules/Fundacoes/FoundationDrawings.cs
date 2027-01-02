using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Reacao.App.Localization;
using Reacao.Codes.Concrete;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Scene;

namespace Reacao.App.Modules.Fundacoes;

/// <summary>Imagem de um tipo de fundação: a mesma geometria da vista 3D, com os pilares, em isométrica parada.</summary>
public sealed class FoundationPicture : Control
{
    public static readonly StyledProperty<Foundation?> SampleProperty = AvaloniaProperty.Register<FoundationPicture, Foundation?>(nameof(Sample));

    static FoundationPicture() => AffectsRender<FoundationPicture>(SampleProperty);

    public Foundation? Sample { get => GetValue(SampleProperty); set => SetValue(SampleProperty, value); }

    /// <summary>Distância entre os dois pilares da divisa e da associada na imagem, m.</summary>
    private const double Span = 2.4;

    public override void Render(DrawingContext context)
    {
        if (Sample is not { } f || Bounds.Width <= 0 || Bounds.Height <= 0)
            return;
        var concrete = Color.FromRgb(0xC4, 0xC9, 0xD0);
        var column = Color.FromRgb(0x7F, 0x8A, 0x99);
        var document = ModelDocument.Empty() with { Foundations = [f] };
        document = document with { Nodes = document.Nodes.Add(1, new Node(1, 0, 0, 0)).Add(2, new Node(2, Span, 0, 0)) };
        // Grupos do fundo para a frente: a fundação, a viga alavanca e os pilares, que saem do topo dela.
        var groups = new List<(IReadOnlyList<IReadOnlyList<Vec3>> Faces, Color Color)> { (SceneModel.Build(document).FoundationFaces.Select(x => x.Corners).ToList(), concrete) };
        if (f.LeverNode is not null)
        {
            groups.Add((Box(f.OffsetX + f.A / 2, Span + 0.4, 0.125, -0.4, 0), concrete));
            groups.Add((Box(Span - 0.175, Span + 0.175, 0.175, 0, 0.7), column));
        }

        foreach (var c in f.Columns)
        {
            var x = document.Nodes[c.Node].X;
            groups.Add((Box(x - c.Ap / 2, x + c.Ap / 2, c.Bp / 2, 0, 0.7), column));
        }

        var camera = new Camera { Yaw = -60 * Math.PI / 180, Pitch = 28 * Math.PI / 180 };
        camera.Fit(groups.SelectMany(g => g.Faces).SelectMany(x => x).Aggregate(Bounds3.Empty, (b, p) => b.Include(p)), Bounds.Width, Bounds.Height, 0.04);
        var edge = new Pen(new SolidColorBrush(Color.FromRgb(0x30, 0x36, 0x40)), 1) { LineJoin = PenLineJoin.Round };
        foreach (var (faces, color) in groups)
        {
            var seen = faces.Select(x => (Points: x.Select(p => camera.Project(p, Bounds.Width, Bounds.Height)).ToList(), Normal: Vec3.Cross(x[1] - x[0], x[2] - x[0]).Normalized()))
                .Where(x => Vec3.Dot(x.Normal, camera.EyeDirection) > 1e-6).OrderByDescending(x => x.Points.Average(p => p.Depth));
            foreach (var (points, normal) in seen)
            {
                var light = 0.55 + 0.45 * Math.Max(0, Vec3.Dot(normal, new Vec3(0.25, -0.45, 0.86)));
                var fill = new SolidColorBrush(Color.FromRgb((byte)(color.R * light), (byte)(color.G * light), (byte)(color.B * light)));
                context.DrawGeometry(fill, edge, new PolylineGeometry(points.Select(p => new Point(p.Screen.X, p.Screen.Y)), true));
            }
        }
    }

    private static IReadOnlyList<IReadOnlyList<Vec3>> Box(double x0, double x1, double half, double z0, double z1)
    {
        Vec3 P(double x, double y, double z) => new(x, y, z);
        return
        [
            [P(x0, -half, z1), P(x1, -half, z1), P(x1, half, z1), P(x0, half, z1)],
            [P(x0, -half, z0), P(x1, -half, z0), P(x1, -half, z1), P(x0, -half, z1)],
            [P(x1, -half, z0), P(x1, half, z0), P(x1, half, z1), P(x1, -half, z1)],
            [P(x1, half, z0), P(x0, half, z0), P(x0, half, z1), P(x1, half, z1)],
            [P(x0, half, z0), P(x0, -half, z0), P(x0, -half, z1), P(x0, half, z1)],
        ];
    }
}

/// <summary>
/// Detalhamento da fundação: planta com a malha e a viga alavanca, cortes pelas direções a e b com todas as barras (de <see cref="FoundationDetail"/>),
/// cotas em cm e a chamada de cada posição (quantidade, bitola, espaçamento e comprimento).
/// </summary>
public sealed class FoundationDetailView : Control
{
    public static readonly StyledProperty<FoundationDetail?> DetailProperty = AvaloniaProperty.Register<FoundationDetailView, FoundationDetail?>(nameof(Detail));

    static FoundationDetailView() => AffectsRender<FoundationDetailView>(DetailProperty);

    public FoundationDetail? Detail { get => GetValue(DetailProperty); set => SetValue(DetailProperty, value); }

    public override void Render(DrawingContext context)
    {
        if (Detail is not { } d)
            return;
        var f = d.Foundation;
        const double pad = 34, stub = 0.5, line = 13;
        // Os cortes mostram a fundação, o pilarete, meio metro de pilar e a cabeça das estacas, na mesma escala da planta.
        var pile = f.PileDiameter is > 0 && f.Piles is { Count: > 0 } ? 0.4 : 0;
        var above = d.Pedestal + stub;
        var tall = f.H + above + pile;
        var (cos, sin) = (Math.Cos(f.Rotation), Math.Sin(f.Rotation));
        // Ponto do modelo nos eixos da fundação: a, b e altura a partir da base.
        (double A, double B, double Z) Local(Vector3 p)
        {
            var (dx, dy) = (p.X - d.Base.X, p.Y - d.Base.Y);
            return (dx * cos + dy * sin, -dx * sin + dy * cos, p.Z - d.Base.Z);
        }

        var slabBars = d.Bars.Where(r => !ConcreteMemberDesigner.IsLeverMark(r.Mark)).ToList();
        // Na planta entram as barras deitadas de fundo e de topo. As de cima da associada ficam só na elevação: na planta cairiam sobre a malha.
        var flat = slabBars.Where(r => r.Kind == RebarKind.Longitudinal && Math.Abs(r.Direction.Z) < 0.5 && r.Direction.Length > 0.5
            && !(d.Lever is { Combined: true } && Local(r.Points[1]).Z > f.H / 2)).ToList();
        bool AlongA(RebarPlacement r) => Local(r.Points[0]) is var s && Local(r.Points[^1]) is var e && Math.Abs(e.A - s.A) >= Math.Abs(e.B - s.B);
        var across = flat.Where(r => !AlongA(r)).Select(r => r.Mark).Distinct().Count() * line;
        var under = flat.Where(AlongA).Select(r => r.Mark).Distinct().Count() * line;
        // As chamadas das barras que a planta não mostra ficam à direita do corte a.
        var called = slabBars.Where(r => flat.All(x => x.Mark != r.Mark) && !(d.Lever?.Bars.Any(b => b.Mark == r.Mark) == true) && !(d.Lever?.Stirrups.Any(h => h.Mark == r.Mark) == true)).GroupBy(r => r.Mark).Select(g => g.First()).ToList();
        FormattedText Formatted(string t, IBrush brush, double size) => new(t, Localizer.Instance.Culture, FlowDirection.LeftToRight, Typeface.Default, size, brush);
        var side = called.Count == 0 ? 0 : called.Max(r => Formatted(d.Label(r.Mark), Brushes.Gray, 9.5).Width) + 22;
        // Em fila ou a planta em cima dos cortes: o arranjo em que o desenho fica maior. A elevação da viga alavanca ou da associada leva a faixa de baixo.
        var room = Bounds.Height * (d.Lever is null ? 1 : 0.62);
        var (rowWidth, columnWidth) = (5.5 * pad + across + side, 3.5 * pad + side);
        var row = Math.Min((Bounds.Width - rowWidth) / (2 * f.A + f.B), (room - 2 * pad - 14 - under) / Math.Max(f.B, tall));
        var stacked = Math.Min(Math.Min((Bounds.Width - columnWidth) / (f.A + f.B), (Bounds.Width - 3 * pad - across) / f.A), (room - 4.5 * pad - under) / (f.B + tall));
        var wide = row >= stacked;
        var scale = Math.Max(row, stacked);
        if (!(scale > 0))
            return;

        var text = Brush("R.Text2", Colors.Gray);
        var steel = Brush("R.Danger", Colors.IndianRed);
        var outline = new Pen(Brush("R.Text", Colors.Gray), 1.4);
        var thin = new Pen(text, 0.8);
        var fill = new SolidColorBrush(Color.FromArgb(38, 160, 165, 175));
        var columnFill = new SolidColorBrush(Color.FromArgb(120, 130, 140, 155));
        void Text(string s, double x, double y, IBrush brush, double size = 11, bool vertical = false)
        {
            var t = Formatted(s, brush, size);
            using (vertical ? context.PushTransform(Matrix.CreateRotation(-Math.PI / 2) * Matrix.CreateTranslation(x, y)) : context.PushTransform(Matrix.CreateTranslation(x, y)))
                context.DrawText(t, new Point(-t.Width / 2, -t.Height / 2));
        }

        string Cm(double m) => (m * 100).ToString("0.#", Localizer.Instance.Culture);
        void DimH(double x0, double x1, double y, double m)
        {
            context.DrawLine(thin, new Point(x0, y), new Point(x1, y));
            foreach (var x in new[] { x0, x1 })
                context.DrawLine(thin, new Point(x - 3, y + 3), new Point(x + 3, y - 3));
            Text(Cm(m), (x0 + x1) / 2, y + 9, text);
        }

        void DimV(double x, double y0, double y1, double m)
        {
            context.DrawLine(thin, new Point(x, y0), new Point(x, y1));
            foreach (var y in new[] { y0, y1 })
                context.DrawLine(thin, new Point(x - 3, y + 3), new Point(x + 3, y - 3));
            Text(Cm(m), x - 9, (y0 + y1) / 2, text, vertical: true);
        }

        // Planta.
        var left = Math.Max((Bounds.Width - (wide ? rowWidth + (2 * f.A + f.B) * scale : columnWidth + (f.A + f.B) * scale)) / 2, 0) + 1.5 * pad;
        var pc = wide ? new Point(left + f.A * scale / 2, pad + Math.Max(f.B, tall) * scale / 2) : new Point(Bounds.Width / 2, pad + f.B * scale / 2);
        Point P(double a, double b) => new(pc.X + a * scale, pc.Y - b * scale);
        Rect Plan(double a, double b, double la, double lb) => new(P(a - la / 2, b + lb / 2), P(a + la / 2, b - lb / 2));
        var planRect = Plan(0, 0, f.A, f.B);
        context.DrawRectangle(fill, outline, planRect);
        if (f.IsSloped)
        {
            var margin = 2 * (f.TopMargin ?? 0.025);
            var top = Plan(d.Columns[0].A, d.Columns[0].B, d.Columns[0].Ap + margin, d.Columns[0].Bp + margin);
            context.DrawRectangle(null, thin, top);
            foreach (var (from, to) in new[] { (planRect.TopLeft, top.TopLeft), (planRect.TopRight, top.TopRight), (planRect.BottomLeft, top.BottomLeft), (planRect.BottomRight, top.BottomRight) })
                context.DrawLine(thin, from, to);
        }

        foreach (var p in pile > 0 ? f.Piles! : [])
            context.DrawEllipse(null, new Pen(text, 1, DashStyle.Dash), P(p.X, p.Y), f.PileDiameter!.Value / 2 * scale, f.PileDiameter.Value / 2 * scale);

        // A viga alavanca sai da divisa e segue além da sapata até a linha de corte.
        if (d.Lever is { Combined: false } lever)
        {
            var (ca, cb) = (d.Columns[0].A, d.Columns[0].B);
            var alongA = Math.Abs(ca) >= Math.Abs(cb);
            var way = (alongA ? ca : cb) > 0 ? -1 : 1;
            var (from, to) = (-way * (alongA ? f.A : f.B) / 2, way * ((alongA ? f.A : f.B) / 2 + 12 / scale));
            Point L(double x, double t) => alongA ? P(x, cb + t) : P(ca + t, x);
            var dashed = new Pen(outline.Brush, 1, new DashStyle([5, 3], 0));
            foreach (var t in new[] { -lever.Width / 2, lever.Width / 2 })
                context.DrawLine(dashed, L(from, t), L(to, t));
            context.DrawLine(thin, L(to, -lever.Width / 2 - 4 / scale), L(to, lever.Width / 2 + 4 / scale));
        }

        // A barra do meio de cada posição vai mais grossa, com a chamada fora da planta: as de a embaixo, as de b à direita.
        var bar = new Pen(steel, 0.8);
        var barMain = new Pen(steel, 2);
        var labelled = new HashSet<string>();
        var (callsA, callsB) = (0, 0);
        foreach (var r in flat)
        {
            for (var k = 0; k < r.Count; k++)
            {
                var points = r.Points.Select(p => Local(p + r.Direction * (k * r.Spacing))).ToList();
                var (s, e) = (P(points[0].A, points[0].B), P(points[^1].A, points[^1].B));
                var main = k == r.Count / 2 && labelled.Add(r.Mark);
                context.DrawLine(main ? barMain : bar, s, e);
                if (!main)
                    continue;
                // O número fica fora do pilar, num ponto da barra diferente a cada posição.
                var places = new[] { 0.65, 0.78, 0.4, 0.9 }.Select(u => s + (e - s) * u)
                    .Where(p => d.Columns.All(c => !Plan(c.A, c.B, c.Ap, c.Bp).Inflate(9).Contains(p))).DefaultIfEmpty(s + (e - s) * 0.25).ToList();
                Tag(r.Mark, places[(AlongA(r) ? callsA : callsB) % places.Count]);
                if (AlongA(r))
                    Text(d.Label(r.Mark), pc.X, planRect.Bottom + 34 + line * callsA++, steel, 9.5);
                else
                    Text(d.Label(r.Mark), planRect.Right + 20 + line * callsB++, pc.Y, steel, 9.5, vertical: true);
            }
        }

        void Tag(string mark, Point at)
        {
            context.DrawEllipse(Brush("R.Bg1", Colors.Black), new Pen(steel, 1), at, 9, 9);
            Text($"N{d.Marks[mark]}", at.X, at.Y, steel, 9);
        }

        foreach (var c in d.Columns)
            context.DrawRectangle(columnFill, outline, Plan(c.A, c.B, c.Ap, c.Bp));
        DimH(planRect.Left, planRect.Right, planRect.Bottom + 12, f.A);
        DimV(planRect.Left - 12, planRect.Bottom, planRect.Top, f.B);

        // Cortes pelas direções a e b; o de b vai à direita, depois das chamadas.
        var cut = new Pen(steel, 1.5) { LineJoin = PenLineJoin.Round };
        var floor = wide ? pad + (f.H + above) * scale : planRect.Bottom + under + 2.4 * pad + (f.H + above) * scale;
        var first = (wide ? planRect.Right + across + 1.5 * pad : left) + f.A * scale / 2;
        Cut(first, f.A, p => p.A, p => p.B, c => (c.A, c.Ap), p => p.X, "foundations.detail.cut");
        Cut(first + f.A * scale / 2 + side + 1.5 * pad + f.B * scale / 2, f.B, p => p.B, p => p.A, c => (c.B, c.Bp), p => p.Y, "foundations.detail.cutB");

        // Uma chamada por linha ao lado do pilar do corte a, com o traço até a barra.
        var edge = first + f.A * scale / 2 + 14;
        foreach (var (r, i) in called.Select((r, i) => (r, i)))
        {
            var points = r.Points.Select(Local).ToList();
            var (y, right) = (floor - (f.H + above) * scale + 8 + line * i, points.MaxBy(p => (Math.Round(p.A, 3), p.Z)));
            var bottom = points.Min(p => p.Z);
            var top = points.Max(p => p.Z) + Math.Max(r.Direction.Z, 0) * (r.Count - 1) * r.Spacing;
            var aim = new Point(first + right.A * scale, Math.Clamp(y, floor - Math.Min(top, f.H + above) * scale, floor - bottom * scale));
            if (r.Kind != RebarKind.Stirrup && points.Where(p => p.Z > bottom + 0.1).ToList() is { Count: > 0 } standing)
                aim = new Point(first + standing.Max(p => p.A) * scale, aim.Y);
            context.DrawLine(thin, aim, new Point(edge - 3, y));
            var t = Formatted(d.Label(r.Mark), steel, 9.5);
            context.DrawText(t, new Point(edge, y - t.Height / 2));
        }

        Text(Localizer.Instance["foundations.detail.plan"], pc.X, planRect.Top - 14, text, 12);

        void Cut(double center, double width, Func<(double A, double B, double Z), double> on, Func<(double A, double B, double Z), double> into,
            Func<(double A, double B, double Ap, double Bp), (double At, double Side)> column, Func<FoundationPile, double> pileAt, string title)
        {
            Point S(double x, double z) => new(center + x * scale, floor - z * scale);
            void Shape(IBrush brush, params (double X, double Z)[] points) => context.DrawGeometry(brush, outline, new PolylineGeometry(points.Select(p => S(p.X, p.Z)), true));
            foreach (var x in pile > 0 ? f.Piles!.Select(p => Math.Round(pileAt(p), 3)).Distinct() : [])
                Shape(fill, (x - f.PileDiameter!.Value / 2, 0), (x + f.PileDiameter.Value / 2, 0), (x + f.PileDiameter.Value / 2, -pile), (x - f.PileDiameter.Value / 2, -pile));
            if (f.IsSloped)
            {
                var (h0, (at, size)) = (f.EdgeHeight!.Value, column(d.Columns[0]));
                var half = size / 2 + (f.TopMargin ?? 0.025);
                Shape(fill, (-width / 2, 0), (width / 2, 0), (width / 2, h0), (at + half, f.H), (at - half, f.H), (-width / 2, h0));
            }
            else
                Shape(fill, (-width / 2, 0), (width / 2, 0), (width / 2, f.H), (-width / 2, f.H));
            foreach (var (at, size) in d.Columns.Select(column))
                Shape(columnFill, (at - size / 2, f.H), (at + size / 2, f.H), (at + size / 2, f.H + above), (at - size / 2, f.H + above));
            // Dentro do colarinho, as faces do cálice.
            if (f.Socket is { } socket)
                foreach (var (at, size) in d.Columns.Select(column))
                    foreach (var side in new[] { -1, 1 })
                        context.DrawLine(thin, S(at + side * (size / 2 - socket.Wall), f.H), S(at + side * (size / 2 - socket.Wall), f.H + above));

            using (context.PushClip(new Rect(0, floor - (f.H + above) * scale, Bounds.Width, (f.H + above + pile) * scale)))
            {
                foreach (var r in slabBars)
                {
                    for (var k = 0; k < r.Count; k++)
                    {
                        var points = r.Points.Select(p => Local(p + r.Direction * (k * r.Spacing))).ToList();
                        if (r.Radius > 0)
                        {
                            context.DrawLine(cut, S(on(points[0]) - r.Radius, points[0].Z), S(on(points[0]) + r.Radius, points[0].Z));
                            continue;
                        }

                        // Barra que atravessa o corte: um ponto, no trecho reto dela.
                        if (r.Kind == RebarKind.Longitudinal && points.Max(on) - points.Min(on) < 1e-3 && points.Max(into) - points.Min(into) > points.Max(p => p.Z) - points.Min(p => p.Z))
                        {
                            // O corte passa no pilar: a de cima da piramidal está na altura da mesa ou da rampa transversal, não na da ponta.
                            var z = f.IsSloped && points[1].Z > f.EdgeHeight!.Value / 2 ? points.Max(p => p.Z) : points[1].Z;
                            context.DrawEllipse(steel, null, S(on(points[1]), z), Math.Max(2.2, r.Diameter / 2 * scale), Math.Max(2.2, r.Diameter / 2 * scale));
                            continue;
                        }

                        var closed = r.Kind == RebarKind.Stirrup;
                        context.DrawGeometry(null, cut, new PolylineGeometry(points.Select(p => S(on(p), p.Z)).Concat(closed ? [S(on(points[0]), points[0].Z)] : []), false));
                    }
                }
            }

            DimH(S(-width / 2, 0).X, S(width / 2, 0).X, S(0, -pile).Y + 12, width);
            var h = f.IsSloped ? f.EdgeHeight!.Value : f.H;
            DimV(S(-width / 2, 0).X - 12, S(0, 0).Y, S(0, h).Y, h);
            if (f.IsSloped)
                DimV(S(width / 2, 0).X + 20, S(0, 0).Y, S(0, f.H).Y, f.H);
            Text(Localizer.Instance[title], center, S(0, f.H + above).Y - 14, text, 12);
        }

        if (d.Lever is { } beam)
            DrawLever(beam);

        // Elevação da divisa ao pilar interno e, à direita, a seção com o dobro da escala.
        void DrawLever(LeverDrawing v)
        {
            var tall = Math.Max(v.Top, v.FootingHeight) + stub / 2;
            var strip = Bounds.Height - room - 70 - line;
            var s = Math.Min((Bounds.Width - 5 * pad) / (v.Length + 2 * v.Width), strip / tall);
            if (!(s > 0))
                return;
            var (x0, y0) = (1.5 * pad, room + 24 + tall * s);
            Point E(double x, double z) => new(x0 + x * s, y0 - z * s);
            void Box(IBrush brush, double a, double b, double lo, double hi) => context.DrawRectangle(brush, outline, new Rect(E(a, hi), E(b, lo)));
            Box(fill, 0, v.Footing, 0, v.FootingHeight);
            Box(fill, 0, v.Length, v.Top - v.Height, v.Top);
            Box(columnFill, v.Axis - v.Column / 2, v.Axis + v.Column / 2, v.Top, tall);
            Box(columnFill, v.Near, v.Far, v.Top, tall);
            foreach (var h in v.Stirrups)
                context.DrawLine(bar, E(h.X, h.Bottom), E(h.X, h.Top));
            foreach (var (_, points) in v.Bars)
                context.DrawGeometry(null, barMain, new PolylineGeometry(points.Select(p => E(p.X, p.Z)), false));
            var marks = v.Bars.GroupBy(b => b.Mark).Select((g, i) => (g.Key, E(Math.Min(v.Combined ? v.Length * (0.35 + 0.15 * i) : v.Footing + (v.Near - v.Footing) * (0.25 + 0.2 * i), 0.9 * g.First().Points.Max(p => p.X)), g.First().Points.Count > 2 ? g.First().Points[1].Z : g.First().Points[0].Z)))
                .Concat(v.Stirrups.GroupBy(h => h.Mark).Select(g => (g.Key, E(g.ElementAt(g.Count() / 2).X, (g.First().Bottom + g.First().Top) / 2)))).ToList();
            foreach (var (mark, at) in marks)
                Tag(mark, at);
            // As chamadas em colunas, embaixo da elevação.
            var step = (Bounds.Width - 2 * pad) / 3;
            foreach (var (mark, k) in marks.Select((m, k) => (m.Key, k)))
                context.DrawText(Formatted(d.Label(mark), steel, 9.5), new Point(1.5 * pad + k % 3 * step, y0 + 30 + k / 3 * line));

            DimH(E(0, 0).X, E(v.Footing, 0).X, y0 + 12, v.Footing);
            if (!v.Combined)
                DimH(E(v.Footing, 0).X, E(v.Near, 0).X, y0 + 12, v.Near - v.Footing);
            var q = Math.Min(1.8 * s, strip / v.Height);
            var (cx, cz) = (Bounds.Width - 1.5 * pad - v.Width * q / 2, y0);
            Point C(double t, double z) => new(cx + t * q, cz - (z - (v.Top - v.Height)) * q);
            context.DrawRectangle(fill, outline, new Rect(C(-v.Width / 2, v.Top), C(v.Width / 2, v.Top - v.Height)));
            foreach (var (from, to, bottom, top) in v.Hoops)
                context.DrawRectangle(null, bar, new Rect(C(from, top), C(to, bottom)));
            foreach (var c in v.Cut)
                context.DrawEllipse(steel, null, C(c.T, c.Z), Math.Max(2, c.Diameter / 2 * q), Math.Max(2, c.Diameter / 2 * q));
            DimH(C(-v.Width / 2, 0).X, C(v.Width / 2, 0).X, y0 + 12, v.Width);
            DimV(C(-v.Width / 2, 0).X - 10, C(0, v.Top - v.Height).Y, C(0, v.Top).Y, v.Height);
            Text(Localizer.Instance.Format(v.Combined ? "foundations.combined.drawing" : "foundations.lever.drawing", Cm(v.Width), Cm(v.Height)), Bounds.Width / 2, room + 8, text, 12);
        }
    }

    private IBrush Brush(string key, Color fallback) =>
        Application.Current?.TryGetResource(key, ActualThemeVariant, out var v) == true && v is IBrush b ? b : new SolidColorBrush(fallback);
}
