using Reacao.Editor.Document;

namespace Reacao.Editor.Scene;

/// <summary>Face do cubo de vistas já projetada.</summary>
public sealed record CubeFace(Vec2[] Points, Vec2 Center, ViewOrientation Orientation, double Shade, Vec3 Normal);

/// <summary>
/// Cubo de vistas: um cubo que gira com a câmera. Clicar numa face leva à vista ortogonal dela (Topo, Frente,
/// Direita...); clicar perto de um canto leva à isométrica daquele canto. Só geometria e clique; o desenho fica na tela.
/// </summary>
public static class ViewCube
{
    /// <summary>Raio de clique dos cantos, como fração do tamanho do cubo.</summary>
    public const double CornerRadius = 0.16;

    private static readonly (Vec3 Normal, ViewOrientation Orientation)[] FaceDefs =
    [
        (Vec3.UnitZ, ViewOrientation.Top),
        (-Vec3.UnitZ, ViewOrientation.Bottom),
        (-Vec3.UnitY, ViewOrientation.Front),
        (Vec3.UnitY, ViewOrientation.Back),
        (Vec3.UnitX, ViewOrientation.Right),
        (-Vec3.UnitX, ViewOrientation.Left),
    ];

    private static Vec2 Map(Camera camera, Vec3 v, Vec2 center, double size) =>
        new(center.X + Vec3.Dot(v, camera.Right) * size / 2, center.Y - Vec3.Dot(v, camera.Up) * size / 2);

    /// <summary>Faces visíveis, de trás para a frente.</summary>
    public static IReadOnlyList<CubeFace> Faces(Camera camera, Vec2 center, double size)
    {
        var eye = camera.EyeDirection;
        var list = new List<(double Dot, CubeFace Face)>();
        foreach (var (n, o) in FaceDefs)
        {
            var dot = Vec3.Dot(n, eye);
            if (dot <= 1e-3)
                continue;
            // Dois eixos no plano da face.
            var a = Math.Abs(n.Z) > 0.5 ? Vec3.UnitX : Vec3.UnitZ;
            var b = Vec3.Cross(n, a);
            var corners = new[] { n + a + b, n - a + b, n - a - b, n + a - b }.Select(c => Map(camera, c, center, size)).ToArray();
            list.Add((dot, new CubeFace(corners, Map(camera, n, center, size), o, 0.55 + 0.45 * dot, n)));
        }

        return list.OrderBy(f => f.Dot).Select(f => f.Face).ToList();
    }

    /// <summary>Cantos visíveis na tela, com a isométrica de cada um.</summary>
    public static IReadOnlyList<(Vec2 Point, ViewOrientation Orientation)> Corners(Camera camera, Vec2 center, double size)
    {
        var eye = camera.EyeDirection;
        var list = new List<(Vec2, ViewOrientation)>();
        foreach (var sx in new[] { 1, -1 })
        foreach (var sy in new[] { 1, -1 })
        foreach (var sz in new[] { 1, -1 })
        {
            var c = new Vec3(sx, sy, sz);
            if (Vec3.Dot(c, eye) > 1e-3)
                list.Add((Map(camera, c, center, size), ViewOrientation.Corner(sx, sy, sz)));
        }

        return list;
    }

    /// <summary>Orientação escolhida pelo clique, ou nulo se o clique caiu fora do cubo.</summary>
    public static ViewOrientation? HitTest(Camera camera, Vec2 center, double size, Vec2 p)
    {
        var bestCorner = Corners(camera, center, size)
            .Select(c => (c.Orientation, Dist: (c.Point - p).Length))
            .Where(c => c.Dist <= CornerRadius * size)
            .OrderBy(c => c.Dist)
            .FirstOrDefault();
        if (bestCorner.Orientation.NameKey is not null)
            return bestCorner.Orientation;

        foreach (var f in Faces(camera, center, size).Reverse())
        {
            if (Inside(f.Points, p))
                return f.Orientation;
        }

        return null;
    }

    private static bool Inside(Vec2[] poly, Vec2 p)
    {
        var inside = false;
        for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
        {
            if ((poly[i].Y > p.Y) != (poly[j].Y > p.Y)
                && p.X < (poly[j].X - poly[i].X) * (p.Y - poly[i].Y) / (poly[j].Y - poly[i].Y) + poly[i].X)
                inside = !inside;
        }

        return inside;
    }
}

/// <summary>Níveis (cotas Z) e pórticos (planos X ou Y) do modelo, para escolher a planta, a elevação e o corte.</summary>
public static class WorkPlanes
{
    /// <summary>Valores distintos da coordenada (0 = X, 1 = Y, 2 = Z) dos nós, em ordem crescente.</summary>
    public static IReadOnlyList<double> Distinct(ModelDocument document, int axis, double tolerance = 1e-3)
    {
        var values = document.Nodes.Values.Select(n => axis switch { 0 => n.X, 1 => n.Y, _ => n.Z }).OrderBy(v => v).ToList();
        var result = new List<double>();
        foreach (var v in values)
        {
            if (result.Count == 0 || v - result[^1] > tolerance)
                result.Add(v);
        }

        return result;
    }
}
