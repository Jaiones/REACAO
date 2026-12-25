using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Reacao.Connections.Model;
using CoreVector = Reacao.Core.Model.Vector3;

namespace Reacao.App.Modules.Ligacoes;

/// <summary>
/// O que a vista 3D da ligação desenha: chapas como faces, os sólidos de aço (barras com o perfil e parafusos) e as
/// barras sem perfil de catálogo como trechos de eixo a partir do nó.
/// </summary>
public sealed record ConnectionPieces(IReadOnlyList<PartSolid> Plates, IReadOnlyList<(CoreVector From, CoreVector To)> Members)
{
    public static ConnectionPieces Empty { get; } = new([], []);

    /// <summary>Barras com o perfil (<see cref="ConnectionGeometry.Members"/>) e parafusos (<see cref="ConnectionGeometry.Bolts"/>).</summary>
    public IReadOnlyList<PartSolid> Steel { get; init; } = [];

    /// <summary>Cordões de solda (<see cref="ConnectionGeometry.Welds"/>), em cor de palha para se verem sobre o aço (João, 20/12).</summary>
    public IReadOnlyList<PartSolid> Welds { get; init; } = [];

    public static Color WeldColor { get; } = Color.FromRgb(0xE8, 0xD4, 0x7A);

    /// <summary>Aproveitamento por peça da última verificação (Part → U); com ele a vista pinta cada peça pela cor do aproveitamento.</summary>
    public IReadOnlyDictionary<int, double>? Utilization { get; init; }

    /// <summary>Faixas de 20% do aproveitamento, a última acima de 100%: a escala usual dos programas de ligação.</summary>
    public static IReadOnlyList<Color> Bands { get; } =
    [
        Color.FromRgb(0x2E, 0x9D, 0x4A), Color.FromRgb(0x2F, 0x7F, 0xD8), Color.FromRgb(0xF2, 0xD0, 0x24),
        Color.FromRgb(0xF0, 0x8A, 0x24), Color.FromRgb(0xD6, 0x3C, 0xC8), Color.FromRgb(0xE0, 0x34, 0x2C),
    ];

    public static Color UtilizationColor(double u) => Bands[u > 1 ? 5 : Math.Clamp((int)Math.Ceiling(u / 0.2) - 1, 0, 4)];

    /// <summary>
    /// Malha de elementos finitos da última conta (cascas, já deslocadas se a deformada estiver ligada), cada uma com a
    /// fração do limite (σ/f_y, ε̄p/5% ou o deslocamento do modo relativo ao maior); com ela a vista mostra só a malha.
    /// </summary>
    public IReadOnlyList<FemFace>? FemFaces { get; init; }

    /// <summary>Cor da escala contínua do mapa (a mesma dos mapas da janela principal), de 0 a 1.</summary>
    public static Color FemColor(double fraction) => Color.FromUInt32(Reacao.Editor.Scene.ColorScale.Of(Math.Clamp(fraction, 0, 1)));

    /// <summary>Peça escolhida na aba Resultados, destacada na cor da seleção.</summary>
    public int? Selected { get; init; }

    // Ciano, fora das cores das faixas.
    public static Color SelectedColor { get; } = Color.FromRgb(0x22, 0xE0, 0xF0);

    /// <summary>
    /// Peça atingida pelo raio do clique (origem e direção em m): a face mais próxima entre chapas, aço e soldas, ou nulo.
    /// Barras sem perfil (só eixo) não se pegam.
    /// </summary>
    public int? PartAt(CoreVector origin, CoreVector direction)
    {
        int? best = null;
        var nearest = double.PositiveInfinity;
        foreach (var s in Plates.Concat(Steel).Concat(Welds))
        {
            foreach (var f in s.Faces.Where(f => f.Length >= 3))
            {
                for (var i = 1; i + 1 < f.Length; i++)
                {
                    if (Hit(origin, direction, f[0], f[i], f[i + 1]) is { } t && t < nearest)
                        (nearest, best) = (t, s.Part);
                }
            }
        }

        return best;
    }

    // Möller–Trumbore: distância ao longo do raio até o triângulo, ou nulo.
    private static double? Hit(CoreVector o, CoreVector d, CoreVector a, CoreVector b, CoreVector c)
    {
        var (e1, e2) = (b - a, c - a);
        var p = CoreVector.Cross(d, e2);
        var det = CoreVector.Dot(e1, p);
        if (Math.Abs(det) < 1e-12)
            return null;
        var tv = o - a;
        var u = CoreVector.Dot(tv, p) / det;
        if (u < 0 || u > 1)
            return null;
        var q = CoreVector.Cross(tv, e1);
        var v = CoreVector.Dot(d, q) / det;
        if (v < 0 || u + v > 1)
            return null;
        var t = CoreVector.Dot(e2, q) / det;
        return t > 0 ? t : null;
    }

    /// <summary>A cor da peça: a da seleção, pelo aproveitamento quando houver, senão a do tipo (chapa ou aço).</summary>
    public Color ColorOf(int part, Color fallback) => part == Selected ? SelectedColor
        : Utilization?.TryGetValue(part, out var u) == true ? UtilizationColor(u) : fallback;
}

/// <summary>Uma casca da malha de elementos finitos da ligação: cantos (m) e a fração do limite que pinta a face.</summary>
public sealed record FemFace(CoreVector[] Corners, double Fraction);

/// <summary>
/// Vista 3D das peças da ligação (8.4 parte 2): projeção ortográfica que gira arrastando o mouse, faces ordenadas da
/// mais distante para a mais próxima e sombreadas pela normal.
/// </summary>
public sealed class ConnectionPiecesView : Control
{
    public static readonly StyledProperty<ConnectionPieces?> PiecesProperty =
        AvaloniaProperty.Register<ConnectionPiecesView, ConnectionPieces?>(nameof(Pieces));

    static ConnectionPiecesView() => AffectsRender<ConnectionPiecesView>(PiecesProperty);

    private double _yaw = -0.6, _pitch = 0.5;
    private Point? _drag;

    public ConnectionPieces? Pieces
    {
        get => GetValue(PiecesProperty);
        set => SetValue(PiecesProperty, value);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e) => _drag = e.GetPosition(this);

    protected override void OnPointerReleased(PointerReleasedEventArgs e) => _drag = null;

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (_drag is not { } last)
            return;
        var p = e.GetPosition(this);
        _yaw += (p.X - last.X) * 0.01;
        _pitch = Math.Clamp(_pitch + (p.Y - last.Y) * 0.01, -1.5, 1.5);
        _drag = p;
        InvalidateVisual();
    }

    /// <summary>Coordenadas de vista (x à direita, y para cima, z para o observador) com Z global para cima.</summary>
    private (double X, double Y, double Z) View(CoreVector v)
    {
        var (cy, sy, cp, sp) = (Math.Cos(_yaw), Math.Sin(_yaw), Math.Cos(_pitch), Math.Sin(_pitch));
        var x = v.X * cy + v.Y * sy;
        var d = -v.X * sy + v.Y * cy;
        return (x, v.Z * cp + d * sp, v.Z * sp - d * cp);
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, Bounds);
        if (Pieces is not { } pieces || (pieces.Plates.Count == 0 && pieces.Members.Count == 0 && pieces.Steel.Count == 0 && pieces.FemFaces is not { Count: > 0 }))
            return;
        var points = pieces.Plates.Concat(pieces.Steel).SelectMany(s => s.Faces).SelectMany(f => f).Concat((pieces.FemFaces ?? []).SelectMany(f => f.Corners))
            .Concat(pieces.Members.SelectMany(m => new[] { m.From, m.To })).Select(View).ToList();
        var (minX, maxX, minY, maxY) = (points.Min(p => p.X), points.Max(p => p.X), points.Min(p => p.Y), points.Max(p => p.Y));
        var scale = 0.85 * Math.Min(Bounds.Width / Math.Max(maxX - minX, 1e-6), Bounds.Height / Math.Max(maxY - minY, 1e-6));
        var (cx, cy) = ((minX + maxX) / 2, (minY + maxY) / 2);
        Point Screen((double X, double Y, double Z) p) => new(Bounds.Width / 2 + (p.X - cx) * scale, Bounds.Height / 2 - (p.Y - cy) * scale);

        var steel = this.FindResource("R.Steel") as IBrush ?? Brushes.SlateGray;
        var plate = (this.FindResource("R.Accent") as ISolidColorBrush)?.Color ?? Colors.IndianRed;
        var edge = new Pen(this.FindResource("R.SteelEdge") as IBrush ?? Brushes.Black, 1);

        // As barras primeiro: as chapas ficam junto ao nó e cobrem o eixo que entra nelas.
        var member = new Pen(steel, 6, lineCap: PenLineCap.Round);
        foreach (var (from, to) in pieces.Members)
            context.DrawLine(member, Screen(View(from)), Screen(View(to)));

        var steelColor = (steel as ISolidColorBrush)?.Color ?? Colors.SlateGray;
        var faces = (pieces.FemFaces is { } fem
                ? fem.Where(f => f.Corners.Length >= 3).Select(f => (Face: f.Corners.Select(View).ToArray(), Normal: Normal(f.Corners), Color: ConnectionPieces.FemColor(f.Fraction)))
                : pieces.Plates.Select(s => (s, pieces.ColorOf(s.Part, plate))).Concat(pieces.Steel.Select(s => (s, pieces.ColorOf(s.Part, steelColor))))
                    .SelectMany(x => x.s.Faces.Where(f => f.Length >= 3).Select(f => (Face: f.Select(View).ToArray(), Normal: Normal(f), Color: x.Item2))))
            .OrderBy(f => f.Face.Average(p => p.Z));
        foreach (var (face, normal, color) in faces)
        {
            var shade = 0.55 + 0.45 * Math.Abs(CoreVector.Dot(normal, new CoreVector(0.3, -0.4, 0.87)));
            var brush = new SolidColorBrush(Color.FromRgb((byte)(color.R * shade), (byte)(color.G * shade), (byte)(color.B * shade)));
            var geometry = new PolylineGeometry(face.Select(Screen).ToList(), true);
            context.DrawGeometry(brush, edge, geometry);
        }

        // Soldas por cima de tudo, com contorno da mesma cor: o cordão tem milímetros e sumiria na ordem por profundidade.
        if (pieces.FemFaces is not null)
            return;
        foreach (var w in pieces.Welds)
        {
            var color = pieces.ColorOf(w.Part, ConnectionPieces.WeldColor);
            var brush = new SolidColorBrush(color);
            var pen = new Pen(brush, 2.5, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            foreach (var f in w.Faces.Where(f => f.Length >= 3))
                context.DrawGeometry(brush, pen, new PolylineGeometry(f.Select(View).Select(Screen).ToList(), true));
        }
    }

    private static CoreVector Normal(CoreVector[] f) => CoreVector.Cross(f[1] - f[0], f[2] - f[0]).Normalized();
}
