using System.Globalization;
using System.Text;
using Reacao.Core.Model;

namespace Reacao.Connections.Model;

/// <summary>
/// Figura da ligação para o memorial: vista axonométrica (projeção ortogonal) das barras, chapas, soldas e parafusos em
/// SVG, olhando do lado da viga apoiada, um pouco de cima e de frente. Ilustração do memorial, não prancha de
/// detalhamento: sem cotas.
/// </summary>
public static class ConnectionFigure
{
    /// <summary>Cores por tipo de peça (barra, chapa, solda, parafuso).</summary>
    private static readonly (string Fill, string Stroke) Member = ("#d9dde3", "#5b6470"), Plate = ("#7fa7d6", "#2f4f78"),
        Weld = ("#e8a33d", "#8a5a12"), Bolt = ("#3a3f47", "#111418");

    /// <summary>SVG da ligação com <paramref name="width"/> px de largura (a altura segue a figura).</summary>
    /// <param name="length">Comprimento (m) das barras desenhadas a partir do nó.</param>
    public static string Svg(StructuralModel model, SteelConnection connection, double width = 480, double length = 0.6)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(connection);
        var c = connection as GenericConnection ?? ConnectionTemplates.ToGeneric(model, connection);
        var parts = ConnectionGeometry.Members(model, c, length).Select(s => (s, Member))
            .Concat(ConnectionGeometry.Plates(model, c).Select(s => (s, Plate)))
            .Concat(ConnectionGeometry.Welds(model, c).Select(s => (s, Weld)))
            .Concat(ConnectionGeometry.Bolts(model, c).Select(s => (s, Bolt)))
            .ToList();

        // Olho do lado da viga apoiada (horizontal, normal a ela), acima e um pouco à frente; z global para cima.
        var node = model.Nodes.First(n => n.Id == c.Node);
        var origin = new Vector3(node.X, node.Y, node.Z);
        var axis = ConnectionGeometry.Frame(model, c.Node, new PartPlacement(c.SupportedMember, 0, 0, 0, PartPlane.XY)).U;
        var up = new Vector3(0, 0, 1);
        var side = Vector3.Cross(up, axis);
        side = side.Length < 1e-6 ? new Vector3(0, -1, 0) : side.Normalized();
        var eye = (side * 0.8 + up * 0.45 + axis * 0.4).Normalized();
        var right = Vector3.Cross(up, eye).Normalized();
        var top = Vector3.Cross(eye, right);

        // Pintor: faces da mais longe para a mais perto do olho.
        var faces = parts.SelectMany(p => p.s.Faces.Where(f => f.Length >= 3).Select(f => (Points: f, p.Item2)))
            .Select(f => (f.Points, f.Item2, Depth: f.Points.Average(q => Vector3.Dot(q - origin, eye))))
            .OrderBy(f => f.Depth)
            .Select(f => (Points: f.Points.Select(q => (X: Vector3.Dot(q - origin, right), Y: -Vector3.Dot(q - origin, top))).ToArray(), Color: f.Item2))
            .ToList();
        if (faces.Count == 0)
        {
            return $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{F(width)}\" height=\"0\"/>";
        }

        var all = faces.SelectMany(f => f.Points).ToList();
        var (x0, x1, y0, y1) = (all.Min(p => p.X), all.Max(p => p.X), all.Min(p => p.Y), all.Max(p => p.Y));
        const double pad = 8;
        var scale = (width - 2 * pad) / Math.Max(x1 - x0, 1e-6);
        var height = (y1 - y0) * scale + 2 * pad;
        var svg = new StringBuilder();
        svg.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{F(width)}\" height=\"{F(height)}\" viewBox=\"0 0 {F(width)} {F(height)}\">");
        foreach (var (points, color) in faces)
        {
            var list = string.Join(" ", points.Select(p => $"{F(pad + (p.X - x0) * scale)},{F(pad + (p.Y - y0) * scale)}"));
            svg.Append($"<polygon points=\"{list}\" fill=\"{color.Fill}\" stroke=\"{color.Stroke}\" stroke-width=\"0.6\" stroke-linejoin=\"round\"/>");
        }

        return svg.Append("</svg>").ToString();
    }

    private static string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
}
