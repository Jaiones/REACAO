using Reacao.Core.Model;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Results;

/// <summary>
/// Mapa de Cp do túnel virtual sobre os panos de carga da edificação, na vista 3D do modelo: cada pano (polígono
/// convexo) é dividido em triângulos de lado perto de <c>cell</c> metros, e cada triângulo toma o Cp do ponto amostrado
/// mais perto do seu centro entre os do pano. Cada ponto fica com um pano só: o de plano mais perto entre os que o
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
            return (p.Id, Outline: o, Center: o.Aggregate(Vec3.Zero, (a, b) => a + b) / o.Length,
                Normal: Vec3.Cross(o[1] - o[0], o[2] - o[0]).Normalized());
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
            // Leque a partir do centro (pano convexo) e cada fatia em n² triângulos.
            for (var k = 0; k < outline.Length; k++)
            {
                var (a, b) = (outline[k], outline[(k + 1) % outline.Length]);
                var size = Math.Max(Math.Max((a - center).Length, (b - center).Length), (b - a).Length);
                var n = Math.Max(1, (int)Math.Ceiling(size / cell));
                Vec3 P(int i, int j) => center + (a - center) * ((double)i / n) + (b - center) * ((double)j / n);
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

    // Ponto projetado dentro do polígono convexo (com folga de PlaneTolerance nas bordas).
    private static bool Inside(Vec3[] o, Vec3 normal, Vec3 s)
    {
        for (var k = 0; k < o.Length; k++)
        {
            var edge = o[(k + 1) % o.Length] - o[k];
            var inward = Vec3.Cross(normal, edge).Normalized();
            if (Vec3.Dot(s - o[k], inward) < -PlaneTolerance)
                return false;
        }

        return true;
    }
}
