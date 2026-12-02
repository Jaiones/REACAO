namespace Reacao.Editor.Scene;

/// <summary>Tipo de ponto de atração (snap).</summary>
public enum SnapKind
{
    /// <summary>Sem atração: o ponto do plano de trabalho sob o cursor.</summary>
    Free,

    /// <summary>Restrito à direção ortogonal a partir do ponto anterior.</summary>
    Ortho,
    Grid,
    Midpoint,
    Node,
}

/// <summary>Ponto resolvido para uma ferramenta: no mundo, na tela e o que o atraiu.</summary>
public readonly record struct SnapResult(Vec3 Point, Vec2 Screen, SnapKind Kind, int? ElementId = null);

/// <summary>Opções de atração (estado só de tela, ligado aos botões Snap, Orto e Grade da barra de status).</summary>
public sealed record SnapOptions
{
    public bool Snap { get; init; } = true;

    public bool Ortho { get; init; }

    public bool Grid { get; init; } = true;

    /// <summary>Raio de atração, em pixels.</summary>
    public double Tolerance { get; init; } = 10;
}

/// <summary>
/// Resolve o ponto do cursor para as ferramentas de desenho. Prioridade: nó, meio de barra, grade; sem atração,
/// o ponto do plano de trabalho. O ortogonal prende o ponto às direções do plano a partir do ponto anterior, como no
/// AutoCAD: a atração a nós e meios vence o ortogonal; a grade não.
/// </summary>
public static class Snapper
{
    public static SnapResult? Resolve(Vec2 cursor, Frame frame, SceneModel scene, Camera camera, WorkPlane plane, SnapOptions options,
        Vec3? previous = null)
    {
        var w = frame.Width;
        var h = frame.Height;

        if (options.Snap)
        {
            var node = frame.Nodes
                .Where(n => n.InRange)
                .Select(n => (n, d: (n.P - cursor).Length))
                .Where(x => x.d <= options.Tolerance)
                .OrderBy(x => x.d)
                .Select(x => x.n)
                .FirstOrDefault();
            if (node is not null && scene.Node(node.Id) is { } sn)
                return new SnapResult(sn.Position, node.P, SnapKind.Node, node.Id);

            SnapResult? best = null;
            var bestD = options.Tolerance;
            foreach (var (_, _, id) in frame.MemberAxes)
            {
                if (scene.Member(id) is not { } m)
                    continue;
                var mid = (m.Start + m.End) * 0.5;
                var (s, _, visible) = camera.Project(mid, w, h);
                var d = (s - cursor).Length;
                if (visible && d <= bestD)
                {
                    bestD = d;
                    best = new SnapResult(mid, s, SnapKind.Midpoint, id);
                }
            }

            if (best is not null)
                return best;
        }

        if (camera.Unproject(cursor, w, h, plane.Origin, plane.Normal) is not { } free)
            return null;

        if (options.Ortho && previous is { } p0)
            return Constrain(p0, free, plane, camera, w, h);

        if (options.Snap && options.Grid && frame.GridStep > 0)
        {
            var step = frame.GridStep;
            var rel = free - plane.Origin;
            var a = Math.Round(Vec3.Dot(rel, plane.AxisA) / step) * step;
            var b = Math.Round(Vec3.Dot(rel, plane.AxisB) / step) * step;
            var g = plane.Origin + plane.AxisA * a + plane.AxisB * b;
            var (s, _, visible) = camera.Project(g, w, h);
            if (visible && (s - cursor).Length <= options.Tolerance)
                return new SnapResult(g, s, SnapKind.Grid);
        }

        return new SnapResult(free, camera.Project(free, w, h).Screen, SnapKind.Free);
    }

    /// <summary>Prende <paramref name="point"/> à direção do plano (A ou B) mais próxima, a partir de <paramref name="origin"/>.</summary>
    public static SnapResult Constrain(Vec3 origin, Vec3 point, WorkPlane plane, Camera camera, double width, double height)
    {
        var d = point - origin;
        var a = Vec3.Dot(d, plane.AxisA);
        var b = Vec3.Dot(d, plane.AxisB);
        var p = Math.Abs(a) >= Math.Abs(b) ? origin + plane.AxisA * a : origin + plane.AxisB * b;
        return new SnapResult(p, camera.Project(p, width, height).Screen, SnapKind.Ortho);
    }
}
