using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Editing;

// Lançar uma planta de concreto como no Eberick (planta do Paiva pela tela, 26/12): a viga inteira num clique e a laje
// pelo contorno das vigas.
public static partial class DrawEdits
{
    /// <summary>
    /// A barra e as que seguem alinhadas com ela, de nó em nó (a viga contínua inteira, trecho por trecho). Para em ponta
    /// solta ou onde nenhuma barra continua na mesma direção.
    /// </summary>
    public static IReadOnlyList<int> Aligned(ModelDocument d, int memberId)
    {
        if (!d.Members.TryGetValue(memberId, out var first))
            return [];
        var axis = Direction(d, first);
        var found = new List<int> { memberId };
        var seen = new HashSet<int> { memberId };
        for (var i = 0; i < found.Count; i++)
        {
            var m = d.Members[found[i]];
            foreach (var node in new[] { m.Start.Id, m.End.Id })
                foreach (var next in d.Members.Values.Where(x => !seen.Contains(x.Id) && (x.Start.Id == node || x.End.Id == node)))
                {
                    var dir = Direction(d, next);
                    if (Math.Abs(Math.Abs(dir.X * axis.X + dir.Y * axis.Y + dir.Z * axis.Z) - 1) > 1e-6)
                        continue;
                    seen.Add(next.Id);
                    found.Add(next.Id);
                }
        }

        return found;
    }

    private static Vec3 Direction(ModelDocument d, Member m)
    {
        var (a, b) = (N(d, m.Start), N(d, m.End));
        var v = new Vec3(b.X - a.X, b.Y - a.Y, b.Z - a.Z);
        var length = Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);
        return length < 1e-12 ? v : new Vec3(v.X / length, v.Y / length, v.Z / length);
    }

    /// <summary>
    /// Contorno do menor vão fechado por barras horizontais na cota de <paramref name="p"/> que contém o ponto (a laje entre
    /// as vigas); nulo fora de qualquer vão fechado. Os cantos alinhados saem do contorno.
    /// </summary>
    public static IReadOnlyList<Vec3>? FaceAt(ModelDocument d, Vec3 p, double tolerance = 1e-3)
    {
        var adjacent = new Dictionary<int, HashSet<int>>();
        var at = new Dictionary<int, Node>();
        foreach (var m in d.Members.Values)
        {
            var (a, b) = (N(d, m.Start), N(d, m.End));
            if (a.Id == b.Id || Math.Abs(a.Z - p.Z) > tolerance || Math.Abs(b.Z - p.Z) > tolerance)
                continue;
            (at[a.Id], at[b.Id]) = (a, b);
            (adjacent.TryGetValue(a.Id, out var la) ? la : adjacent[a.Id] = []).Add(b.Id);
            (adjacent.TryGetValue(b.Id, out var lb) ? lb : adjacent[b.Id] = []).Add(a.Id);
        }

        // Vizinhos de cada nó em ordem anti-horária; a face à esquerda de u→v segue para o vizinho logo antes de u em v.
        var around = adjacent.ToDictionary(kv => kv.Key, kv => kv.Value.OrderBy(w => Math.Atan2(at[w].Y - at[kv.Key].Y, at[w].X - at[kv.Key].X)).ToList());
        var walked = new HashSet<(int, int)>();
        List<Vec3>? best = null;
        var bestArea = double.MaxValue;
        foreach (var (u0, list) in around)
            foreach (var v0 in list)
            {
                if (!walked.Add((u0, v0)))
                    continue;
                var face = new List<int> { u0 };
                var (u, v) = (u0, v0);
                while (v != u0 && face.Count <= at.Count * 2)
                {
                    face.Add(v);
                    var ring = around[v];
                    var w = ring[(ring.IndexOf(u) - 1 + ring.Count) % ring.Count];
                    (u, v) = (v, w);
                    walked.Add((u, v));
                }

                if (v != u0)
                    continue;
                var poly = face.Select(id => new Vec3(at[id].X, at[id].Y, p.Z)).ToList();
                var area = Area(poly);
                if (area > tolerance * tolerance && area < bestArea && Inside(poly, p))
                    (best, bestArea) = (poly, area);
            }

        return best is null ? null : Simplify(best, tolerance);
    }

    private static double Area(IReadOnlyList<Vec3> poly)
    {
        var sum = 0.0;
        for (var i = 0; i < poly.Count; i++)
        {
            var (a, b) = (poly[i], poly[(i + 1) % poly.Count]);
            sum += a.X * b.Y - b.X * a.Y;
        }

        return sum / 2;
    }

    private static bool Inside(IReadOnlyList<Vec3> poly, Vec3 p)
    {
        var inside = false;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
            if ((poly[i].Y > p.Y) != (poly[j].Y > p.Y) && p.X < (poly[j].X - poly[i].X) * (p.Y - poly[i].Y) / (poly[j].Y - poly[i].Y) + poly[i].X)
                inside = !inside;
        return inside;
    }

    // Tira os cantos em linha reta (nós de pilar no meio da viga) e as idas e voltas de barra solta dentro do vão.
    private static List<Vec3> Simplify(List<Vec3> poly, double tolerance)
    {
        var changed = true;
        while (changed && poly.Count > 3)
        {
            changed = false;
            for (var i = 0; i < poly.Count && poly.Count > 3; i++)
            {
                var (a, b, c) = (poly[(i - 1 + poly.Count) % poly.Count], poly[i], poly[(i + 1) % poly.Count]);
                var cross = (b.X - a.X) * (c.Y - b.Y) - (b.Y - a.Y) * (c.X - b.X);
                if (Math.Abs(cross) < tolerance * tolerance || Math.Abs(a.X - c.X) < tolerance && Math.Abs(a.Y - c.Y) < tolerance)
                {
                    poly.RemoveAt(i);
                    changed = true;
                    break;
                }
            }
        }

        return poly;
    }
}
