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
/// Detalhamento da fundação: planta com a malha e corte pela direção a com todas as barras (de <see cref="FoundationDetail"/>),
/// cotas em cm e o número da posição de cada barra da planta.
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
        const double pad = 34, gap = 30, stub = 0.5;
        // O corte mostra a fundação, o pilarete, meio metro de pilar e a cabeça das estacas; planta e corte na mesma escala.
        var pile = f.PileDiameter is > 0 && f.Piles is { Count: > 0 } ? 0.4 : 0;
        var above = d.Pedestal + stub;
        var tall = f.H + above + pile;
        // Lado a lado ou uma sobre a outra: o arranjo em que o desenho fica maior.
        // A elevação da viga alavanca ou da associada leva a faixa de baixo.
        var room = Bounds.Height * (d.Lever is null ? 1 : 0.62);
        var beside = Math.Min((Bounds.Width - 4 * pad - gap) / (2 * f.A), (room - 2 * pad - 20) / Math.Max(f.B, tall));
        var stacked = Math.Min((Bounds.Width - 3 * pad) / f.A, (room - 4 * pad - gap) / (f.B + tall));
        var wide = beside >= stacked;
        var scale = Math.Max(beside, stacked);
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
            var t = new FormattedText(s, Localizer.Instance.Culture, FlowDirection.LeftToRight, Typeface.Default, size, brush);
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

        var (cos, sin) = (Math.Cos(f.Rotation), Math.Sin(f.Rotation));
        // Ponto do modelo nos eixos da fundação: a, b e altura a partir da base.
        (double A, double B, double Z) Local(Vector3 p)
        {
            var (dx, dy) = (p.X - d.Base.X, p.Y - d.Base.Y);
            return (dx * cos + dy * sin, -dx * sin + dy * cos, p.Z - d.Base.Z);
        }

        var slabBars = d.Bars.Where(r => !ConcreteMemberDesigner.IsLeverMark(r.Mark)).ToList();

        // Planta.
        var pc = wide ? new Point(2 * pad + f.A * scale / 2, pad + Math.Max(f.B, tall) * scale / 2) : new Point(Bounds.Width / 2 + pad / 2, pad + f.B * scale / 2);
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

        // Na planta entram as barras deitadas de fundo e de topo; a do meio de cada posição vai mais grossa, com o número.
        // As de cima da associada ficam só na elevação: na planta cairiam sobre a malha.
        var bar = new Pen(steel, 0.8);
        var barMain = new Pen(steel, 2);
        var labelled = new HashSet<string>();
        foreach (var r in slabBars.Where(r => r.Kind == RebarKind.Longitudinal && Math.Abs(r.Direction.Z) < 0.5 && r.Direction.Length > 0.5
            && !(d.Lever is { Combined: true } && Local(r.Points[1]).Z > f.H / 2)))
        {
            for (var k = 0; k < r.Count; k++)
            {
                var line = r.Points.Select(p => Local(p + r.Direction * (k * r.Spacing))).ToList();
                var (s, e) = (P(line[0].A, line[0].B), P(line[^1].A, line[^1].B));
                var main = k == r.Count / 2 && labelled.Add(r.Mark);
                context.DrawLine(main ? barMain : bar, s, e);
                if (!main)
                    continue;
                // O número fica a um quarto da barra, para não cair no pilar.
                var at = s + (e - s) * 0.25;
                context.DrawEllipse(Brush("R.Bg1", Colors.Black), new Pen(steel, 1), at, 9, 9);
                Text($"N{d.Marks[r.Mark]}", at.X, at.Y, steel, 9);
            }
        }

        foreach (var c in d.Columns)
            context.DrawRectangle(columnFill, outline, Plan(c.A, c.B, c.Ap, c.Bp));
        DimH(planRect.Left, planRect.Right, planRect.Bottom + 12, f.A);
        DimV(planRect.Left - 12, planRect.Bottom, planRect.Top, f.B);

        // Corte pela direção a.
        var ground = wide ? new Point(pc.X + f.A * scale + gap + pad, pad + (f.H + above) * scale) : new Point(pc.X, planRect.Bottom + gap + pad + (f.H + above) * scale);
        Point S(double a, double z) => new(ground.X + a * scale, ground.Y - z * scale);
        void Shape(IBrush brush, params (double A, double Z)[] points) => context.DrawGeometry(brush, outline, new PolylineGeometry(points.Select(p => S(p.A, p.Z)), true));
        foreach (var x in pile > 0 ? f.Piles!.Select(p => Math.Round(p.X, 3)).Distinct() : [])
            Shape(fill, (x - f.PileDiameter!.Value / 2, 0), (x + f.PileDiameter.Value / 2, 0), (x + f.PileDiameter.Value / 2, -pile), (x - f.PileDiameter.Value / 2, -pile));
        if (f.IsSloped)
        {
            var (h0, half) = (f.EdgeHeight!.Value, d.Columns[0].Ap / 2 + (f.TopMargin ?? 0.025));
            Shape(fill, (-f.A / 2, 0), (f.A / 2, 0), (f.A / 2, h0), (d.Columns[0].A + half, f.H), (d.Columns[0].A - half, f.H), (-f.A / 2, h0));
        }
        else
            Shape(fill, (-f.A / 2, 0), (f.A / 2, 0), (f.A / 2, f.H), (-f.A / 2, f.H));
        foreach (var c in d.Columns)
            Shape(columnFill, (c.A - c.Ap / 2, f.H), (c.A + c.Ap / 2, f.H), (c.A + c.Ap / 2, f.H + above), (c.A - c.Ap / 2, f.H + above));

        var cut = new Pen(steel, 1.5) { LineJoin = PenLineJoin.Round };
        using (context.PushClip(new Rect(0, ground.Y - (f.H + above) * scale, Bounds.Width, (f.H + above + pile) * scale)))
        {
            foreach (var r in slabBars)
            {
                for (var k = 0; k < r.Count; k++)
                {
                    var line = r.Points.Select(p => Local(p + r.Direction * (k * r.Spacing))).ToList();
                    if (r.Radius > 0)
                    {
                        context.DrawLine(cut, S(line[0].A - r.Radius, line[0].Z), S(line[0].A + r.Radius, line[0].Z));
                        continue;
                    }

                    // Barra que atravessa o corte (direção b): um ponto, no trecho reto dela.
                    if (r.Kind == RebarKind.Longitudinal && line.Max(p => p.A) - line.Min(p => p.A) < 1e-3 && line.Max(p => p.B) - line.Min(p => p.B) > line.Max(p => p.Z) - line.Min(p => p.Z))
                    {
                        context.DrawEllipse(steel, null, S(line[1].A, line[1].Z), Math.Max(2.2, r.Diameter / 2 * scale), Math.Max(2.2, r.Diameter / 2 * scale));
                        continue;
                    }

                    var closed = r.Kind == RebarKind.Stirrup;
                    context.DrawGeometry(null, cut, new PolylineGeometry(line.Select(p => S(p.A, p.Z)).Concat(closed ? [S(line[0].A, line[0].Z)] : []), false));
                }
            }
        }

        DimH(S(-f.A / 2, 0).X, S(f.A / 2, 0).X, S(0, -pile).Y + 12, f.A);
        DimV(S(-f.A / 2, 0).X - 12, S(0, 0).Y, S(0, f.IsSloped ? f.EdgeHeight!.Value : f.H).Y, f.IsSloped ? f.EdgeHeight!.Value : f.H);
        if (f.IsSloped)
            DimV(S(f.A / 2, 0).X + 20, S(0, 0).Y, S(0, f.H).Y, f.H);
        Text(Localizer.Instance["foundations.detail.plan"], pc.X, planRect.Top - 14, text, 12);
        Text(Localizer.Instance["foundations.detail.cut"], ground.X, S(0, f.H + above).Y - 14, text, 12);
        if (d.Lever is { } beam)
            DrawLever(beam);

        // Elevação da divisa ao pilar interno e, à direita, a seção com o dobro da escala.
        void DrawLever(LeverDrawing v)
        {
            var tall = Math.Max(v.Top, v.FootingHeight) + stub / 2;
            var strip = Bounds.Height - room - 58;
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
            foreach (var (mark, at) in v.Bars.GroupBy(b => b.Mark).Select((g, i) => (g.Key, E(v.Combined ? v.Length * (0.35 + 0.15 * i) : v.Footing + (v.Near - v.Footing) * (0.25 + 0.2 * i), g.First().Points.Count > 2 ? g.First().Points[1].Z : g.First().Points[0].Z)))
                .Concat(v.Stirrups.GroupBy(h => h.Mark).Select(g => (g.Key, E(g.ElementAt(g.Count() / 2).X, (g.First().Bottom + g.First().Top) / 2)))))
            {
                context.DrawEllipse(Brush("R.Bg1", Colors.Black), new Pen(steel, 1), at, 9, 9);
                Text($"N{d.Marks[mark]}", at.X, at.Y, steel, 9);
            }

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
