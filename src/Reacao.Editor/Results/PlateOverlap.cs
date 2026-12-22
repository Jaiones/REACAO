using Reacao.Core.Model;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Results;

/// <summary>
/// Lajes (ou paredes) uma sobre a outra no mesmo plano, como um pavimento copiado em cima de outro que já tinha laje: o
/// cálculo soma as duas, com o dobro do peso, das cargas e da rigidez, e nada no desenho mostra.
/// </summary>
internal static class PlateOverlap
{
    private const double Tolerance = 1e-3;

    public static IEnumerable<ResultMessage> Check(StructuralModel model)
    {
        var plates = model.Plates.Where(p => p.Outline.Count >= 3).ToList();
        var pairs = new List<(int A, int B)>();
        // Varredura em x: só compara as placas cujas caixas se cruzam.
        var boxes = plates.Select(p => (Plate: p, X0: p.Outline.Min(v => v.X), X1: p.Outline.Max(v => v.X))).OrderBy(b => b.X0).ToList();
        for (var i = 0; i < boxes.Count; i++)
        {
            for (var j = i + 1; j < boxes.Count && boxes[j].X0 <= boxes[i].X1 + Tolerance; j++)
            {
                if (Overlaps(boxes[i].Plate, boxes[j].Plate))
                    pairs.Add((Math.Min(boxes[i].Plate.Id, boxes[j].Plate.Id), Math.Max(boxes[i].Plate.Id, boxes[j].Plate.Id)));
            }
        }

        if (pairs.Count == 0)
            return [];
        pairs.Sort();
        var text = string.Join("; ", pairs.Take(10).Select(p => $"{p.A} e {p.B}")) + (pairs.Count > 10 ? $" e mais {pairs.Count - 10}" : "");
        return [new ResultMessage(MessageSeverity.Warning, "LAJES_SOBREPOSTAS",
            $"Lajes uma sobre a outra no mesmo plano: {text}. O cálculo soma peso, cargas e rigidez das duas; apague a que sobra.", [])];
    }

    private static bool Overlaps(Plate a, Plate b)
    {
        bool Apart(Func<Vector3, double> axis) =>
            a.Outline.Max(axis) < b.Outline.Min(axis) - Tolerance || b.Outline.Max(axis) < a.Outline.Min(axis) - Tolerance;
        if (Apart(v => v.Y) || Apart(v => v.Z))
            return false;
        var n = PlaneGeometry.Normal(a.Outline);
        if (b.Outline.Any(v => Math.Abs(Vector3.Dot(v - a.Outline[0], n)) > Tolerance))
            return false;

        // Projeção no plano coordenado mais aberto; a área comum é a soma das áreas dos triângulos recortados.
        Func<Vector3, (double U, double V)> uv = Math.Abs(n.Z) >= Math.Abs(n.X) && Math.Abs(n.Z) >= Math.Abs(n.Y) ? v => (v.X, v.Y)
            : Math.Abs(n.X) >= Math.Abs(n.Y) ? v => (v.Y, v.Z) : v => (v.X, v.Z);
        var (ta, tb) = (Triangles(a, uv), Triangles(b, uv));
        var common = ta.Sum(p => tb.Sum(q => Common(p, q)));
        return common > 1e-3 * Math.Min(ta.Sum(Area), tb.Sum(Area));
    }

    private static List<(double U, double V)[]> Triangles(Plate plate, Func<Vector3, (double U, double V)> uv)
    {
        var (points, index) = Triangulator.Triangulate([.. plate.Outline.Select(uv)],
            [.. (plate.Openings ?? []).Select(o => (IReadOnlyList<(double U, double V)>)[.. o.Select(uv)])]);
        var list = new List<(double U, double V)[]>();
        for (var k = 0; k + 2 < index.Count; k += 3)
        {
            (double U, double V)[] t = [points[index[k]], points[index[k + 1]], points[index[k + 2]]];
            list.Add(Signed(t) < 0 ? [t[0], t[2], t[1]] : t);
        }

        return list;
    }

    // Recorte de Sutherland e Hodgman do triângulo p pelos três lados de q (os dois em sentido anti-horário).
    private static double Common((double U, double V)[] p, (double U, double V)[] q)
    {
        var region = p.ToList();
        for (var k = 0; k < 3 && region.Count > 0; k++)
        {
            var (a, b) = (q[k], q[(k + 1) % 3]);
            double Side((double U, double V) c) => (b.U - a.U) * (c.V - a.V) - (b.V - a.V) * (c.U - a.U);
            var next = new List<(double U, double V)>();
            for (var i = 0; i < region.Count; i++)
            {
                var (c, d) = (region[i], region[(i + 1) % region.Count]);
                var (fc, fd) = (Side(c), Side(d));
                if (fc >= 0)
                    next.Add(c);
                if ((fc >= 0) != (fd >= 0))
                    next.Add((c.U + (d.U - c.U) * fc / (fc - fd), c.V + (d.V - c.V) * fc / (fc - fd)));
            }

            region = next;
        }

        return Area(region);
    }

    private static double Area(IReadOnlyList<(double U, double V)> p) => Math.Abs(Signed(p));

    private static double Signed(IReadOnlyList<(double U, double V)> p) =>
        Enumerable.Range(0, p.Count).Sum(i => p[i].U * p[(i + 1) % p.Count].V - p[(i + 1) % p.Count].U * p[i].V) / 2;
}
