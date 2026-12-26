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

    /// <summary>
    /// Medidas que o Revit pede do perfil I, de dois perfis encostados pelo dorso já unidos (alma no meio da largura): espessuras, raio entre a mesa e
    /// a alma, perímetro e módulos plásticos do contorno.
    /// </summary>
    public static RevitIShape IShape(IReadOnlyList<double> loop)
    {
        ArgumentNullException.ThrowIfNull(loop);
        const int strips = 2000;
        var (left, right) = (Of(0).Min(), Of(0).Max());
        var (low, high) = (Of(1).Min(), Of(1).Max());
        var (y0, z0) = ((left + right) / 2, (low + high) / 2);

        // A linha do meio da altura corta a alma; a de um quarto da largura, as duas mesas.
        var flange = Cuts(0, left + (right - left) / 4) is [var under, var over, ..] ? over - under : 0;
        var web = Web(z0);
        // Da metade da altura para cima, a alma acaba onde a largura dela cresce.
        var step = (high - low) / 2 / strips;
        var toe = Enumerable.Range(1, strips - 1).Select(k => k * step).FirstOrDefault(d => Web(z0 + d) > web + 1e-5, (high - low) / 2 - flange);
        var perimeter = Enumerable.Range(0, loop.Count / 2).Sum(i => (2 * i, (2 * i + 2) % loop.Count) is var (a, b)
            ? Math.Sqrt(Math.Pow(loop[a] - loop[b], 2) + Math.Pow(loop[a + 1] - loop[b + 1], 2)) : 0);
        return new RevitIShape(flange, web, Math.Max(0, (high - low) / 2 - toe - flange), perimeter, Plastic(1, low, high, z0), Plastic(0, left, right, y0));

        IEnumerable<double> Of(int axis) => loop.Where((_, i) => i % 2 == axis);
        double Web(double at)
        {
            var cuts = Cuts(1, at);
            return cuts.FindIndex(c => c > y0) is var k and > 0 ? cuts[k] - cuts[k - 1] : 0;
        }

        // Área vezes a distância ao eixo de simetria, em faixas.
        double Plastic(int across, double from, double to, double axis) => Enumerable.Range(0, strips).Sum(k =>
        {
            var at = from + (k + 0.5) * (to - from) / strips;
            return Cuts(across, at).Chunk(2).Sum(c => c.Length == 2 ? c[1] - c[0] : 0) * Math.Abs(at - axis) * (to - from) / strips;
        });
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

/// <summary>Medidas do perfil I tiradas do contorno (m).</summary>
public sealed record RevitIShape(double Flange, double Web, double Fillet, double Perimeter, double StrongPlastic, double WeakPlastic);
