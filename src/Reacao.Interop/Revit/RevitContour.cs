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

    /// <summary>Espessuras da mesa e da alma de dois perfis encostados pelo dorso, já unidos: um I com a alma no meio.</summary>
    public static (double Flange, double Web) Thickness(IReadOnlyList<double> loop)
    {
        ArgumentNullException.ThrowIfNull(loop);
        var (y, z) = (Range(0), Range(1));
        // A linha do meio da altura corta a alma; a de um quarto da largura, as duas mesas.
        var (web, flange) = (Cuts(1, (z.Min + z.Max) / 2), Cuts(0, y.Min + (y.Max - y.Min) / 4));
        return (flange.Count < 2 ? 0 : flange[1] - flange[0], web.Count < 2 ? 0 : web[^1] - web[0]);

        (double Min, double Max) Range(int from) => loop.Where((_, i) => i % 2 == from) is var v ? (v.Min(), v.Max()) : default;
        List<double> Cuts(int across, double at) => [.. Enumerable.Range(0, loop.Count / 2).Select(i => (A: 2 * i, B: (2 * i + 2) % loop.Count))
            .Where(e => loop[e.A + across] < at != loop[e.B + across] < at)
            .Select(e => loop[e.A + 1 - across] + (at - loop[e.A + across]) / (loop[e.B + across] - loop[e.A + across]) * (loop[e.B + 1 - across] - loop[e.A + 1 - across])).Order()];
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
