using Reacao.Codes.Nbr;

namespace Reacao.Codes.Wind;

/// <summary>Isopleta da velocidade básica V0 (m/s): pontos em graus (longitude, latitude); fechada quando contorna uma região.</summary>
public sealed record Isopleth(double V0, bool Closed, IReadOnlyList<(double Longitude, double Latitude)> Points);

/// <summary>
/// Isopletas da velocidade básica V0 (Figura 1 da ABNT NBR 6123:2023, 5.1) digitalizadas em graus WGS84, com o contorno do
/// Brasil (Natural Earth). <see cref="BasicSpeedAt"/> lê o V0 num ponto: entre duas isopletas de valores diferentes
/// interpola pela distância às duas; além da última isopleta (do outro lado dela) vale o valor dela. É uma leitura do
/// mapa para ajudar o usuário: o V0 adotado continua sendo decisão do projetista (ADR 0120).
/// </summary>
public sealed class WindIsopleths
{
    private static readonly Lazy<WindIsopleths> Lazy2023 = new(() => new WindIsopleths(EmbeddedData.Read<Data>("nbr6123-2023-isopletas.json")));

    private readonly double _coastTolerance;

    private WindIsopleths(Data d)
    {
        Isopleths = d.Isopletas.Select(i => new Isopleth(i.V0, i.Fechada, i.Pontos.Select(p => (p[0], p[1])).ToList())).ToList();
        Outline = d.Contorno.Select(r => (IReadOnlyList<(double, double)>)r.Select(p => (p[0], p[1])).ToList()).ToList();
        _coastTolerance = d.ToleranciaCosta;
        Source = d.Fonte;
    }

    /// <summary>Isopletas da edição de 2023.</summary>
    public static WindIsopleths Edition2023 => Lazy2023.Value;

    public IReadOnlyList<Isopleth> Isopleths { get; }

    /// <summary>Contorno do Brasil: anéis (o continente e as ilhas maiores) em graus (longitude, latitude).</summary>
    public IReadOnlyList<IReadOnlyList<(double Longitude, double Latitude)>> Outline { get; }

    /// <summary>Como as curvas e o contorno foram obtidos.</summary>
    public string Source { get; }

    /// <summary>
    /// V0 (m/s) lido do mapa em (longitude, latitude), em graus. Nulo fora do Brasil; vale até <c>toleranciaCosta</c>
    /// graus além do contorno, para as cidades da costa e as ilhas pequenas.
    /// </summary>
    public double? BasicSpeedAt(double longitude, double latitude)
    {
        if (!double.IsFinite(longitude) || !double.IsFinite(latitude)) return null;
        var k = Math.Cos(latitude * Math.PI / 180);
        (double X, double Y) P((double Lon, double Lat) q) => (q.Lon * k, q.Lat);
        var p = (longitude * k, latitude);
        if (!Outline.Any(r => Inside(p, r.Select(P).ToList())) && Outline.Min(r => Distance(p, r.Select(P).ToList(), false).D) > _coastTolerance)
            return null;

        // Isopleta mais próxima de cada valor.
        var nearest = Isopleths
            .Select(i => (i.V0, Hit: Distance(p, i.Points.Select(P).ToList(), i.Closed)))
            .GroupBy(t => t.V0)
            .Select(g => g.MinBy(t => t.Hit.D))
            .OrderBy(t => t.Hit.D)
            .ToList();
        var (v1, h1) = nearest[0];
        if (nearest.Count == 1) return v1;
        var (v2, h2) = nearest[1];
        // Se o caminho até a outra isopleta cruza uma de valor v1, o ponto está além de v1: vale v1.
        foreach (var i in Isopleths.Where(i => i.V0 == v1))
        {
            var pts = i.Points.Select(P).ToList();
            for (var j = 0; j + 1 < pts.Count; j++)
                if (Cross(p, h2.Q, pts[j], pts[j + 1])) return v1;
        }
        return v1 + (v2 - v1) * h1.D / (h1.D + h2.D);
    }

    private static (double D, (double X, double Y) Q) Distance((double X, double Y) p, IReadOnlyList<(double X, double Y)> line, bool closed)
    {
        var best = (D: double.PositiveInfinity, Q: p);
        var n = closed ? line.Count : line.Count - 1;
        for (var j = 0; j < n; j++)
        {
            var (a, b) = (line[j], line[(j + 1) % line.Count]);
            var (dx, dy) = (b.X - a.X, b.Y - a.Y);
            var len2 = dx * dx + dy * dy;
            var t = len2 > 0 ? Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2, 0, 1) : 0;
            var q = (a.X + t * dx, a.Y + t * dy);
            var d = Math.Sqrt((p.X - q.Item1) * (p.X - q.Item1) + (p.Y - q.Item2) * (p.Y - q.Item2));
            if (d < best.D) best = (d, q);
        }
        return best;
    }

    internal static bool Inside((double X, double Y) p, IReadOnlyList<(double X, double Y)> ring)
    {
        var inside = false;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
            if ((ring[i].Y > p.Y) != (ring[j].Y > p.Y)
                && p.X < (ring[j].X - ring[i].X) * (p.Y - ring[i].Y) / (ring[j].Y - ring[i].Y) + ring[i].X)
                inside = !inside;
        return inside;
    }

    private static bool Cross((double X, double Y) p1, (double X, double Y) p2, (double X, double Y) a, (double X, double Y) b)
    {
        static int O((double X, double Y) p, (double X, double Y) q, (double X, double Y) r) =>
            Math.Sign((q.X - p.X) * (r.Y - p.Y) - (q.Y - p.Y) * (r.X - p.X));
        return O(p1, p2, a) != O(p1, p2, b) && O(a, b, p1) != O(a, b, p2);
    }

    private sealed class Data
    {
        public string Fonte { get; set; } = string.Empty;
        public double ToleranciaCosta { get; set; }
        public List<IsoData> Isopletas { get; set; } = new();
        public List<List<double[]>> Contorno { get; set; } = new();
    }

    private sealed class IsoData
    {
        public double V0 { get; set; }
        public bool Fechada { get; set; }
        public List<double[]> Pontos { get; set; } = new();
    }
}
