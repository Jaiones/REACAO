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

    /// <summary>Centro de arco ou círculo da máscara DWG, ou centro de um pano ou laje (5.4e).</summary>
    Center,

    /// <summary>Ponto de tangência, a partir do ponto anterior, num arco ou círculo da máscara DWG (5.4e).</summary>
    Tangent,

    /// <summary>Prolongamento do eixo de uma barra além das pontas, até um comprimento dela (5.4e).</summary>
    Extension,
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
/// Prioridade: nó, cruzamento de eixos, meio de barra, centro (arco ou círculo da máscara, pano, laje), ponta da máscara,
/// interseção de barras, perpendicular e tangente a partir do ponto anterior, ponto mais próximo sobre a barra, linha da
/// máscara, grade e prolongamento da barra; sem atração, o ponto do plano de trabalho. O ortogonal prende o ponto às direções do plano a partir do ponto anterior, como no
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

            if (Center(cursor, frame, scene, camera, options.Tolerance) is { } center)
                return center;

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

            if (previous is { } from2 && Tangent(cursor, frame, camera, from2, options.Tolerance) is { } tangent)
                return tangent;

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

        // Prolongamento depois da grade: um ponto da grade sobre a reta da barra continua valendo.
        if (options.Snap && Extension(cursor, frame, scene, camera, options.Tolerance) is { } extension)
            return extension;

        return new SnapResult(free, camera.Project(free, w, h).Screen, SnapKind.Free);
    }

    /// <summary>Centro mais perto do cursor: arcos e círculos da máscara e o centro (média dos cantos) de panos e lajes.</summary>
    private static SnapResult? Center(Vec2 cursor, Frame frame, SceneModel scene, Camera camera, double tolerance)
    {
        // shortcut: média dos cantos, exata em retângulos e polígonos regulares; trocar pelo centroide da área se aparecer pano irregular.
        static Vec3 Mean(IReadOnlyList<Vec3> pts) => pts.Aggregate(Vec3.Zero, (s, p) => s + p) * (1.0 / pts.Count);
        var visiblePanels = frame.Panels.Select(p => p.Id).ToHashSet();
        var visiblePlates = frame.Plates.Select(p => p.Id).ToHashSet();
        var candidates = frame.Options.Underlay.Circles.Select(c => c.Center)
            .Concat(scene.Panels.Where(p => visiblePanels.Contains(p.Id) && p.Corners.Count > 0).Select(p => Mean(p.Corners)))
            .Concat(scene.Plates.Where(p => visiblePlates.Contains(p.Id) && p.Corners.Count > 0).Select(p => Mean(p.Corners)));
        SnapResult? best = null;
        var bestD = tolerance;
        foreach (var c in candidates)
        {
            var (s, _, visible) = camera.Project(c, frame.Width, frame.Height);
            var d = (s - cursor).Length;
            if (visible && d <= bestD)
            {
                bestD = d;
                best = new SnapResult(c, s, SnapKind.Center);
            }
        }

        return best;
    }

    /// <summary>
    /// Tangência a partir de <paramref name="from"/> num arco ou círculo da máscara: o ponto anterior vai ao plano do
    /// círculo, e cada círculo dá dois pontos (C + r·(cos(φ ± α), sen(φ ± α)), com cos α = r/d); vale o mais perto do cursor.
    /// </summary>
    private static SnapResult? Tangent(Vec2 cursor, Frame frame, Camera camera, Vec3 from, double tolerance)
    {
        SnapResult? best = null;
        var bestD = tolerance;
        foreach (var c in frame.Options.Underlay.Circles)
        {
            var dx = from.X - c.Center.X;
            var dy = from.Y - c.Center.Y;
            var dist = Math.Sqrt(dx * dx + dy * dy);
            if (dist <= c.Radius * (1 + 1e-9))
                continue;
            var phi = Math.Atan2(dy, dx);
            var alpha = Math.Acos(c.Radius / dist);
            foreach (var a in new[] { phi + alpha, phi - alpha })
            {
                var t = new Vec3(c.Center.X + c.Radius * Math.Cos(a), c.Center.Y + c.Radius * Math.Sin(a), c.Center.Z);
                var (s, _, visible) = camera.Project(t, frame.Width, frame.Height);
                var d = (s - cursor).Length;
                if (visible && d <= bestD)
                {
                    bestD = d;
                    best = new SnapResult(t, s, SnapKind.Tangent);
                }
            }
        }

        return best;
    }

    /// <summary>Prolongamento do eixo de uma barra na tela, além de uma das pontas e até um comprimento dela.</summary>
    private static SnapResult? Extension(Vec2 cursor, Frame frame, SceneModel scene, Camera camera, double tolerance)
    {
        SnapResult? best = null;
        var bestD = tolerance;
        foreach (var (a, b, id) in frame.MemberAxes)
        {
            var ab = b - a;
            var len2 = Vec2.Dot(ab, ab);
            if (len2 < 1e-9 || scene.Member(id) is not { } m)
                continue;
            var t = Vec2.Dot(cursor - a, ab) / len2;
            if (t is >= 0 and <= 1 || t < -1 || t > 2)
                continue;
            var d = (a + ab * t - cursor).Length;
            if (d > bestD)
                continue;
            // shortcut: o parâmetro vem da tela, como no "próximo"; em perspectiva escorrega um pouco ao longo da reta.
            var p = m.Start + (m.End - m.Start) * t;
            var (s, _, visible) = camera.Project(p, frame.Width, frame.Height);
            if (!visible)
                continue;
            bestD = d;
            best = new SnapResult(p, s, SnapKind.Extension, id);
        }

        return best;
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
