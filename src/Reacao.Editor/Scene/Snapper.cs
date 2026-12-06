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

    /// <summary>Cruzamento de duas barras (como o "interseção" do AutoCAD).</summary>
    Intersection,

    /// <summary>Ponta de uma linha da máscara DWG (o "ponto final" do AutoCAD).</summary>
    Endpoint,

    /// <summary>Pé da perpendicular do ponto anterior a uma barra.</summary>
    Perpendicular,

    /// <summary>Ponto da barra mais perto do cursor (projeção sobre a linha, o "próximo" do AutoCAD).</summary>
    Nearest,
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
/// Resolve o ponto do cursor para as ferramentas de desenho, com as atrações do AutoCAD (avaliação de 05/12, item 3).
/// Prioridade: nó, cruzamento de eixos, interseção de barras, meio de barra, perpendicular a partir do ponto anterior,
/// ponto mais próximo sobre a barra e grade; sem atração, o ponto do plano de trabalho. O ortogonal prende o ponto às direções do plano a partir do ponto anterior, como no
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

            // Cruzamento de eixos estruturais.
            var cross = frame.AxisCrossings.Select(c => (c, d: (c.Screen - cursor).Length)).Where(x => x.d <= options.Tolerance)
                .OrderBy(x => x.d).Select(x => ((Vec2 Screen, Vec3 World)?)x.c).FirstOrDefault();
            if (cross is { } hit)
                return new SnapResult(hit.World, hit.Screen, SnapKind.Grid);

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

            // Máscara DWG: ponta de linha antes do resto, como o "ponto final" do AutoCAD.
            if (UnderlayEndpoint(cursor, frame, options.Tolerance) is { } end)
                return end;

            // Barras que passam perto do cursor na tela (segmento projetado).
            var near = new List<(SceneMember M, Vec2 A, Vec2 B, double T)>();
            foreach (var (_, _, id) in frame.MemberAxes)
            {
                if (scene.Member(id) is not { } m)
                    continue;
                var (a, _, va) = camera.Project(m.Start, w, h);
                var (b, _, vb) = camera.Project(m.End, w, h);
                if (!va || !vb)
                    continue;
                var ab = b - a;
                var len2 = Vec2.Dot(ab, ab);
                if (len2 < 1e-9)
                    continue;
                var t = Math.Clamp(Vec2.Dot(cursor - a, ab) / len2, 0, 1);
                if ((a + ab * t - cursor).Length <= options.Tolerance)
                    near.Add((m, a, b, t));
            }

            for (var i = 0; i < near.Count; i++)
            for (var j = i + 1; j < near.Count; j++)
            {
                if (Intersection(near[i].M, near[j].M) is { } x)
                {
                    var (sx, _, vx) = camera.Project(x, w, h);
                    if (vx && (sx - cursor).Length <= options.Tolerance)
                        return new SnapResult(x, sx, SnapKind.Intersection);
                }
            }

            if (previous is { } from)
            {
                foreach (var n in near)
                {
                    var d = n.M.End - n.M.Start;
                    var t = Vec3.Dot(from - n.M.Start, d) / Vec3.Dot(d, d);
                    if (t is < 0 or > 1)
                        continue;
                    var foot = n.M.Start + d * t;
                    var (sf, _, vf) = camera.Project(foot, w, h);
                    if (vf && (sf - cursor).Length <= options.Tolerance && (foot - from).Length > 1e-6)
                        return new SnapResult(foot, sf, SnapKind.Perpendicular, n.M.Id);
                }
            }

            if (near.Count > 0)
            {
                var n = near.MinBy(x => (x.A + (x.B - x.A) * x.T - cursor).Length);
                // shortcut: o parâmetro vem da tela; em perspectiva o ponto escorrega um pouco ao longo da barra, trocar por raio × reta se incomodar.
                var p = n.M.Start + (n.M.End - n.M.Start) * n.T;
                return new SnapResult(p, camera.Project(p, w, h).Screen, SnapKind.Nearest, n.M.Id);
            }

            if (UnderlayLine(cursor, frame, options.Tolerance) is { } line)
                return line;
        }

        // Orto: prende à direção global X, Y ou Z mais alinhada com o mouse na tela, a partir do último ponto. Funciona
        // fora do plano de trabalho (pilar a partir da base numa vista 3D).
        if (options.Ortho && previous is { } p0 && ConstrainToAxes(p0, cursor, camera, w, h) is { } ortho)
            return ortho;

        if (camera.Unproject(cursor, w, h, plane.Origin, plane.Normal) is not { } free)
            return null;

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

    private static SnapResult? UnderlayEndpoint(Vec2 cursor, Frame frame, double tolerance)
    {
        SnapResult? best = null;
        var bestD = tolerance;
        foreach (var u in frame.Underlay)
        {
            foreach (var (s, w) in new[] { (u.A, u.WA), (u.B, u.WB) })
            {
                var d = (s - cursor).Length;
                if (d <= bestD)
                {
                    bestD = d;
                    best = new SnapResult(w, s, SnapKind.Endpoint);
                }
            }
        }

        return best;
    }

    /// <summary>Linhas da máscara perto do cursor: cruzamento de duas (interseção) ou o ponto mais próximo de uma.</summary>
    private static SnapResult? UnderlayLine(Vec2 cursor, Frame frame, double tolerance)
    {
        var near = new List<(UnderlayPrim U, double T, double D)>();
        foreach (var u in frame.Underlay)
        {
            var ab = u.B - u.A;
            var len2 = Vec2.Dot(ab, ab);
            if (len2 < 1e-9)
                continue;
            var t = Math.Clamp(Vec2.Dot(cursor - u.A, ab) / len2, 0, 1);
            var d = (u.A + ab * t - cursor).Length;
            if (d <= tolerance)
                near.Add((u, t, d));
        }

        for (var i = 0; i < near.Count; i++)
        for (var j = i + 1; j < near.Count; j++)
        {
            // Cruzamento na tela; o ponto do modelo sai pelo parâmetro na primeira linha (as linhas da máscara são planas).
            var (p, r) = (near[i].U, near[j].U);
            var (d1, d2) = (p.B - p.A, r.B - r.A);
            var den = d1.X * d2.Y - d1.Y * d2.X;
            if (Math.Abs(den) < 1e-9)
                continue;
            var q = r.A - p.A;
            var t = (q.X * d2.Y - q.Y * d2.X) / den;
            var s = (q.X * d1.Y - q.Y * d1.X) / den;
            if (t is < 0 or > 1 || s is < 0 or > 1)
                continue;
            var screen = p.A + d1 * t;
            if ((screen - cursor).Length <= tolerance)
                return new SnapResult(p.WA + (p.WB - p.WA) * t, screen, SnapKind.Intersection);
        }

        if (near.Count == 0)
            return null;
        var n = near.MinBy(x => x.D);
        return new SnapResult(n.U.WA + (n.U.WB - n.U.WA) * n.T, n.U.A + (n.U.B - n.U.A) * n.T, SnapKind.Nearest);
    }

    /// <summary>Ponto onde os eixos de duas barras se cruzam dentro das duas (nulo se não se cruzam ou são paralelas).</summary>
    public static Vec3? Intersection(SceneMember m1, SceneMember m2)
    {
        var d1 = m1.End - m1.Start;
        var d2 = m2.End - m2.Start;
        var r = m1.Start - m2.Start;
        double a = Vec3.Dot(d1, d1), b = Vec3.Dot(d1, d2), c = Vec3.Dot(d2, d2), d = Vec3.Dot(d1, r), e = Vec3.Dot(d2, r);
        var den = a * c - b * b;
        if (den < 1e-12 * a * c)
            return null;
        var s = (b * e - c * d) / den;
        var t = (a * e - b * d) / den;
        if (s is < -1e-9 or > 1 + 1e-9 || t is < -1e-9 or > 1 + 1e-9)
            return null;
        var p1 = m1.Start + d1 * s;
        var p2 = m2.Start + d2 * t;
        // Pontas comuns já são nós; só interessa o cruzamento no meio das barras.
        var tol = 1e-4 * Math.Sqrt(Math.Max(a, c));
        return (p1 - p2).Length <= tol && s is > 1e-6 and < 1 - 1e-6 ? (p1 + p2) * 0.5 : null;
    }

    /// <summary>
    /// Prende o cursor à reta por <paramref name="origin"/> na direção global (X, Y ou Z) cuja imagem na tela passa
    /// mais perto do cursor. Direções que a vista mostra de ponta (comprimento na tela quase nulo) ficam de fora. Nulo
    /// quando a origem não aparece na vista.
    /// </summary>
    public static SnapResult? ConstrainToAxes(Vec3 origin, Vec2 cursor, Camera camera, double width, double height)
    {
        var (s0, _, visible) = camera.Project(origin, width, height);
        if (!visible)
            return null;
        // Comprimento de referência: um passo que apareça na tela, para medir a direção projetada de cada eixo.
        var probe = Math.Max(camera.ViewHeight, 1e-6) * 0.1;
        SnapResult? best = null;
        var bestDistance = double.PositiveInfinity;
        foreach (var axis in new[] { Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ })
        {
            var (s1, _, v1) = camera.Project(origin + axis * probe, width, height);
            var dir = s1 - s0;
            var len2 = dir.X * dir.X + dir.Y * dir.Y;
            if (!v1 || len2 < 4.0) // menos de 2 px: eixo visto de ponta
                continue;
            var rel = cursor - s0;
            var t = (rel.X * dir.X + rel.Y * dir.Y) / len2;
            var off = rel - dir * t;
            if (off.Length >= bestDistance)
                continue;
            bestDistance = off.Length;
            var p = origin + axis * (t * probe);
            best = new SnapResult(p, camera.Project(p, width, height).Screen, SnapKind.Ortho);
        }

        return best;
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
