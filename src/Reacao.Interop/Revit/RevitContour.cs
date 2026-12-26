namespace Reacao.Interop.Revit;

/// <summary>Contorno da seção como laços de pares y, z em metros.</summary>
public static class RevitContour
{
    /// <summary>Abertura (m) até a qual o vão entre os cantos arredondados de dois perfis encostados é fechado: o Revit não desenha fenda tão fina.</summary>
    private const double Slit = 0.001;

    /// <summary>
    /// Os laços com os que se encostam por um lado inteiro (dois Ue costas com costas) unidos num só. O Revit só põe ligação na barra de um
    /// sólido.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<double>> Join(IReadOnlyList<IReadOnlyList<double>> loops)
    {
        ArgumentNullException.ThrowIfNull(loops);
        var points = loops.Select(l => Enumerable.Range(0, l.Count / 2).Select(i => (Y: l[2 * i], Z: l[2 * i + 1])).ToList()).ToList();
        for (var a = 0; a < points.Count; a++)
        {
            for (var b = points.Count - 1; b > a; b--)
            {
                if (Stitch(points[a], points[b]) is not { } joined)
                    continue;
                points[a] = joined;
                points.RemoveAt(b);
                b = points.Count;
            }
        }

        return points.Count == loops.Count ? loops : points.ConvertAll(p => (IReadOnlyList<double>)p.SelectMany(v => new[] { v.Y, v.Z }).ToList());
    }

    private static List<(double Y, double Z)>? Stitch(List<(double Y, double Z)> one, List<(double Y, double Z)> other)
    {
        for (var i = 0; i < one.Count; i++)
        {
            // O lado comum é percorrido em sentidos opostos.
            var (from, to) = (one[i], one[(i + 1) % one.Count]);
            var j = other.FindIndex(p => Apart(p, to) < 1e-6);
            if (Apart(from, to) < Slit || j < 0 || Apart(other[(j + 1) % other.Count], from) >= 1e-6)
                continue;
            // De ponta a ponta do lado comum, por fora dele. De cada par de vértices que a fenda fecha, o último fica, só de um lado.
            var first = Enumerable.Range(1, one.Count).Select(k => one[(i + k) % one.Count]).ToList();
            var second = Enumerable.Range(1, other.Count).Select(k => other[(j + k) % other.Count]).ToList();
            var (low, high) = (Close(first, second), Close(second, first));
            return [.. first.Skip(high).Take(first.Count - low + 1 - high), .. second.Skip(low).Take(second.Count - low + 1 - high)];
        }

        return null;
    }

    /// <summary>Quantos vértices saem do fim de um e do começo do outro até a abertura entre eles passar da fenda.</summary>
    private static int Close(List<(double Y, double Z)> end, List<(double Y, double Z)> start)
    {
        var k = 0;
        while (k < Math.Min(end.Count, start.Count) / 4 && Apart(end[^(k + 1)], start[k]) < Slit)
            k++;
        return k;
    }

    private static double Apart((double Y, double Z) a, (double Y, double Z) b) => Math.Sqrt(Math.Pow(a.Y - b.Y, 2) + Math.Pow(a.Z - b.Z, 2));
}
