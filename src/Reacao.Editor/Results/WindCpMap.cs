using Reacao.Core.Model;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Results;

/// <summary>
/// Mapa de Cp do túnel virtual sobre os panos de carga da edificação, na vista 3D do modelo: cada pano (também côncavo,
/// como a cobertura de um L) é triangulado por recorte de orelhas (<see cref="Triangulator"/>) e cada triângulo dividido
/// em triângulos de lado perto de <c>cell</c> metros; cada um toma o Cp do ponto amostrado mais perto do seu centro
/// entre os do pano. Cada ponto fica com um pano só: o de plano mais perto entre os que o
/// contêm (projetado), para que o ponto da cobertura junto à aresta não pinte a parede.
/// </summary>
public static class WindCpMap
{
    /// <summary>Distância ao plano do pano (m) dentro da qual um ponto amostrado conta como da face.</summary>
    public const double PlaneTolerance = 0.25;

    /// <summary>O mapa, ou nulo sem panos ou sem pontos.</summary>
    public static ShellMap? Build(IEnumerable<LoadPanel> panels, IReadOnlyList<Vector3> points, IReadOnlyList<double> cp, double cell = 1.0)
    {
        if (points.Count == 0 || points.Count != cp.Count)
            return null;
        var samples = points.Select(p => new Vec3(p.X, p.Y, p.Z)).ToArray();
        var list = panels.Where(p => p.Outline.Count >= 3).Select(p =>
        {
            var o = p.Outline.Select(v => new Vec3(v.X, v.Y, v.Z)).ToArray();
            return (p.Id, Outline: o, Center: o.Aggregate(Vec3.Zero, (a, b) => a + b) / o.Length, Normal: Newell(o));
        }).ToList();
        var owner = samples.Select(s => list
            .Select((p, k) => (k, d: Math.Abs(Vec3.Dot(s - p.Center, p.Normal)), inside: Inside(p.Outline, p.Normal, s)))
            .Where(x => x.inside && x.d <= PlaneTolerance).OrderBy(x => x.d).Select(x => (int?)x.k).FirstOrDefault()).ToArray();
        var faces = new List<MapFace>();
        for (var pk = 0; pk < list.Count; pk++)
        {
            var (id, outline, center, _) = list[pk];
            var onFace = Enumerable.Range(0, samples.Length).Where(i => owner[i] == pk).ToArray();
            if (onFace.Length == 0)
                continue;
            // Recorte de orelhas no plano do pano (serve ao côncavo) e cada triângulo em n² triângulos.
            var (u, v) = Basis(list[pk].Normal);
            var (_, tris) = Triangulator.Triangulate(outline.Select(x => (Vec3.Dot(x - center, u), Vec3.Dot(x - center, v))).ToList());
            for (var t = 0; t + 2 < tris.Count; t += 3)
            {
                var (o0, a, b) = (outline[tris[t]], outline[tris[t + 1]], outline[tris[t + 2]]);
                var size = Math.Max(Math.Max((a - o0).Length, (b - o0).Length), (b - a).Length);
                var n = Math.Max(1, (int)Math.Ceiling(size / cell));
                Vec3 P(int i, int j) => o0 + (a - o0) * ((double)i / n) + (b - o0) * ((double)j / n);
                for (var i = 0; i < n; i++)
                for (var j = 0; i + j < n; j++)
                {
                    Add(P(i, j), P(i + 1, j), P(i, j + 1));
                    if (i + j + 1 < n)
                        Add(P(i + 1, j), P(i + 1, j + 1), P(i, j + 1));
                }
            }

            void Add(Vec3 p, Vec3 q, Vec3 r)
            {
                var c = (p + q + r) / 3;
                var best = onFace.MinBy(i => (samples[i] - c).Length);
                faces.Add(new MapFace(id, [p, q, r], cp[best]));
            }
        }

        return faces.Count == 0 ? null : new ShellMap(ShellMapQuantity.Cp, faces, faces.Min(f => f.Value), faces.Max(f => f.Value));
    }

    // Normal pelo método de Newell: vale para polígono côncavo, em que os três primeiros vértices podem virar a normal.
    private static Vec3 Newell(Vec3[] o)
    {
        var n = Vec3.Zero;
        for (var k = 0; k < o.Length; k++)
        {
            var (a, b) = (o[k], o[(k + 1) % o.Length]);
            n += new Vec3((a.Y - b.Y) * (a.Z + b.Z), (a.Z - b.Z) * (a.X + b.X), (a.X - b.X) * (a.Y + b.Y));
        }

        return n.Normalized();
    }

    private static (Vec3 U, Vec3 V) Basis(Vec3 normal)
    {
        var u = Vec3.Cross(Math.Abs(normal.Z) < 0.9 ? new Vec3(0, 0, 1) : new Vec3(1, 0, 0), normal).Normalized();
        return (u, Vec3.Cross(normal, u));
    }

    // Ponto projetado dentro do polígono (também côncavo), com folga de PlaneTolerance nas bordas: par-ímpar no plano do
    // pano ou perto de uma aresta.
    private static bool Inside(Vec3[] o, Vec3 normal, Vec3 s)
    {
        var (u, v) = Basis(normal);
        var (x, y) = (Vec3.Dot(s - o[0], u), Vec3.Dot(s - o[0], v));
        var q = o.Select(p => (X: Vec3.Dot(p - o[0], u), Y: Vec3.Dot(p - o[0], v))).ToArray();
        var inside = false;
        for (int k = 0, m = q.Length - 1; k < q.Length; m = k++)
        {
            var (a, b) = (q[k], q[m]);
            if ((a.Y > y) != (b.Y > y) && x < (b.X - a.X) * (y - a.Y) / (b.Y - a.Y) + a.X)
                inside = !inside;
            var (dx, dy) = (b.X - a.X, b.Y - a.Y);
            var t = Math.Clamp(((x - a.X) * dx + (y - a.Y) * dy) / Math.Max(dx * dx + dy * dy, 1e-12), 0, 1);
            if (Math.Sqrt(Math.Pow(x - a.X - t * dx, 2) + Math.Pow(y - a.Y - t * dy, 2)) <= PlaneTolerance)
                return true;
        }

        return inside;
    }
}
