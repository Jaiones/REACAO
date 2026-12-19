namespace Reacao.Editor.Scene;

/// <summary>
/// Triangulação de polígono plano com furos por recorte de orelhas (ear clipping), com os furos ligados ao contorno
/// externo por pontes (D. Eberly, "Triangulation by Ear Clipping", Geometric Tools, 2008, seção 3). Serve às tampas das
/// barras na vista OpenGL: contornos de perfil com até algumas dezenas de vértices.
/// </summary>
public static class Triangulator
{
    /// <summary>
    /// Triângulos (trios de índices) sobre a lista de pontos devolvida: o contorno externo seguido dos
    /// furos, na ordem dada. Contorno e furos podem vir em qualquer sentido.
    /// </summary>
    public static (IReadOnlyList<(double U, double V)> Points, IReadOnlyList<int> Triangles) Triangulate(
        IReadOnlyList<(double U, double V)> outer, IReadOnlyList<IReadOnlyList<(double U, double V)>>? holes = null)
    {
        var points = new List<(double U, double V)>(outer);
        var ring = Enumerable.Range(0, outer.Count).ToList();
        if (Area(points, ring) < 0)
            ring.Reverse();

        // Furos da direita para a esquerda: cada ponte sai do vértice mais à direita do furo.
        var holeRings = new List<List<int>>();
        foreach (var h in holes ?? [])
        {
            if (h.Count < 3)
                continue;
            var start = points.Count;
            points.AddRange(h);
            var r = Enumerable.Range(start, h.Count).ToList();
            if (Area(points, r) > 0)
                r.Reverse();
            holeRings.Add(r);
        }

        foreach (var hole in holeRings.OrderByDescending(r => r.Max(i => points[i].U)))
            Bridge(points, ring, hole);

        return (points, Clip(points, ring));
    }

    private static double Area(List<(double U, double V)> p, List<int> ring)
    {
        var a = 0.0;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
            a += p[ring[j]].U * p[ring[i]].V - p[ring[i]].U * p[ring[j]].V;
        return a / 2;
    }

    private static double Cross((double U, double V) a, (double U, double V) b, (double U, double V) c) =>
        (b.U - a.U) * (c.V - a.V) - (b.V - a.V) * (c.U - a.U);

    private static bool InTriangle((double U, double V) p, (double U, double V) a, (double U, double V) b, (double U, double V) c) =>
        Cross(a, b, p) >= 0 && Cross(b, c, p) >= 0 && Cross(c, a, p) >= 0;

    /// <summary>Liga o furo ao anel externo por uma ponte de ida e volta, que vira parte do anel.</summary>
    private static void Bridge(List<(double U, double V)> p, List<int> ring, List<int> hole)
    {
        var mi = 0;
        for (var i = 1; i < hole.Count; i++)
            if (p[hole[i]].U > p[hole[mi]].U)
                mi = i;
        var m = p[hole[mi]];

        // Lado do anel cortado mais perto pelo raio horizontal que sai de M para a direita.
        var best = -1;
        var bestX = double.PositiveInfinity;
        for (var i = 0; i < ring.Count; i++)
        {
            var a = p[ring[i]];
            var b = p[ring[(i + 1) % ring.Count]];
            if ((a.V > m.V) == (b.V > m.V) && a.V != m.V && b.V != m.V)
                continue;
            if (Math.Abs(b.V - a.V) < 1e-15)
                continue;
            var x = a.U + (m.V - a.V) * (b.U - a.U) / (b.V - a.V);
            if (x >= m.U && x < bestX && Math.Min(a.V, b.V) <= m.V && Math.Max(a.V, b.V) >= m.V)
            {
                bestX = x;
                best = a.U >= b.U ? i : (i + 1) % ring.Count;
            }
        }

        if (best < 0)
        {
            // Raio sem corte (furo fora do contorno): liga ao vértice mais perto.
            best = Enumerable.Range(0, ring.Count).MinBy(i => Dist2(p[ring[i]], m));
        }
        else
        {
            // Vértice reflexo dentro do triângulo M, I, P bloqueia a vista de P: fica o de menor ângulo com o raio.
            var pv = p[ring[best]];
            var hit = (bestX, m.V);
            var tri = Cross(m, hit, pv) >= 0 ? (m, hit, pv) : (m, pv, hit);
            var bestAngle = double.PositiveInfinity;
            for (var i = 0; i < ring.Count; i++)
            {
                if (i == best)
                    continue;
                var q = p[ring[i]];
                var prev = p[ring[(i - 1 + ring.Count) % ring.Count]];
                var next = p[ring[(i + 1) % ring.Count]];
                if (Cross(prev, q, next) > 0 || !InTriangle(q, tri.Item1, tri.Item2, tri.Item3))
                    continue;
                var angle = Math.Abs(Math.Atan2(q.V - m.V, q.U - m.U));
                if (angle < bestAngle)
                {
                    bestAngle = angle;
                    best = i;
                }
            }
        }

        var splice = new List<int>(hole.Count + 2);
        for (var k = 0; k <= hole.Count; k++)
            splice.Add(hole[(mi + k) % hole.Count]);
        splice.Add(ring[best]);
        ring.InsertRange(best + 1, splice);
    }

    private static double Dist2((double U, double V) a, (double U, double V) b) => (a.U - b.U) * (a.U - b.U) + (a.V - b.V) * (a.V - b.V);

    private static List<int> Clip(List<(double U, double V)> p, List<int> ring)
    {
        var tris = new List<int>(Math.Max(0, ring.Count - 2) * 3);
        var r = new List<int>(ring);
        var guard = 0;
        while (r.Count > 3 && guard++ < 10 * ring.Count + 100)
        {
            var clipped = false;
            for (var i = 0; i < r.Count; i++)
            {
                int ia = r[(i - 1 + r.Count) % r.Count], ib = r[i], ic = r[(i + 1) % r.Count];
                var (a, b, c) = (p[ia], p[ib], p[ic]);
                var cross = Cross(a, b, c);
                if (cross <= 1e-18)
                {
                    // Vértice colinear (pontas das pontes, lados retos divididos): sai sem triângulo.
                    if (Math.Abs(cross) <= 1e-18 && Dist2(a, c) > 0)
                    {
                        r.RemoveAt(i);
                        clipped = true;
                        break;
                    }

                    continue;
                }

                var blocked = false;
                foreach (var k in r)
                {
                    if (k == ia || k == ib || k == ic || p[k] == a || p[k] == b || p[k] == c)
                        continue;
                    if (InTriangle(p[k], a, b, c))
                    {
                        blocked = true;
                        break;
                    }
                }

                if (blocked)
                    continue;
                tris.Add(ia);
                tris.Add(ib);
                tris.Add(ic);
                r.RemoveAt(i);
                clipped = true;
                break;
            }

            if (!clipped)
            {
                // Contorno degenerado: corta a primeira orelha convexa assim mesmo, para não travar.
                tris.AddRange([r[^1], r[0], r[1]]);
                r.RemoveAt(0);
            }
        }

        if (r.Count == 3 && Cross(p[r[0]], p[r[1]], p[r[2]]) > 1e-18)
            tris.AddRange(r);
        return tris;
    }
}
