using Reacao.Core.Model;

namespace Reacao.Core.Preprocessing;

/// <summary>Cargas que um pano levou às barras e a parte que não achou barra.</summary>
/// <param name="Loads">Cargas distribuídas nas barras (trechos de valor constante).</param>
/// <param name="Unassigned">Força que não chegou a nenhuma barra (kN, na direção da carga).</param>
public sealed record PanelDistributionResult(IReadOnlyList<MemberDistributedLoad> Loads, double Unassigned);

/// <summary>
/// Distribuição da carga de um pano às barras do seu plano (ADR 0050). O pano é dividido numa grade fina; a força de
/// cada célula vai para uma barra:
/// <list type="bullet">
/// <item>em duas direções, para a barra mais próxima, o que reparte o pano pelas bissetrizes entre as barras (num
/// retângulo apoiado nos quatro lados, triângulos e trapézios com linhas a 45°, a regra das áreas de influência que a
/// NBR 6118:2023, 14.7.6.1, admite para as reações das lajes);</item>
/// <item>numa direção, para a barra mais próxima ao longo da direção do vão.</item>
/// </list>
/// Na barra, as forças das células são somadas em trechos do tamanho da célula e viram cargas distribuídas
/// constantes por trecho. A soma é corrigida para a área exata do pano, de modo que a força total se conserva.
/// </summary>
public static class PanelLoadDistribution
{
    /// <summary>Divisões da grade ao longo do maior lado do retângulo que envolve o pano.</summary>
    public const int DefaultResolution = 200;

    /// <summary>
    /// Afastamento do plano do pano em que uma barra ainda é dele (m). A tela grava as coordenadas com 0,1 mm, então o nó
    /// de uma terça em água inclinada fica alguns centésimos de milímetro fora do plano: com 10⁻⁶ m a terça era ignorada,
    /// sem aviso, e a carga dela ia para as vizinhas.
    /// </summary>
    internal const double PlaneTolerance = 1e-3;

    /// <summary>Distribui a carga <paramref name="load"/> do pano <paramref name="panel"/> às barras de <paramref name="model"/>.</summary>
    public static PanelDistributionResult Distribute(
        StructuralModel model, LoadPanel panel, PanelLoad load, int resolution = DefaultResolution, double tolerance = 1e-6)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(panel);
        ArgumentNullException.ThrowIfNull(load);
        var outline = panel.Outline;
        var normal = PlaneGeometry.Normal(outline);
        var origin = outline[0];
        var u = (outline[1] - origin - normal * Vector3.Dot(outline[1] - origin, normal)).Normalized();
        var v = Vector3.Cross(normal, u);
        (double X, double Y) To2D(Vector3 p) => (Vector3.Dot(p - origin, u), Vector3.Dot(p - origin, v));
        var polygon = outline.Select(To2D).ToArray();
        var size = polygon.Max(p => Math.Max(Math.Abs(p.X), Math.Abs(p.Y)));
        var tol = Math.Max(tolerance, PlaneTolerance);

        var wanted = panel.Members?.ToHashSet();
        var bars = new List<(Member Member, (double X, double Y) A, (double X, double Y) B)>();
        foreach (var m in model.Members.OrderBy(m => m.Id))
        {
            // Sem lista de barras, o pano não carrega treliça nem barra de um só sentido (contraventamento): elas só
            // recebem esforço normal, pelos nós.
            if (wanted is not null ? !wanted.Contains(m.Id) : m.Behavior == MemberBehavior.Truss || m.AxialLimit != AxialLimit.None)
            {
                continue;
            }

            var a = new Vector3(m.Start.X, m.Start.Y, m.Start.Z);
            var b = new Vector3(m.End.X, m.End.Y, m.End.Z);
            if (Math.Abs(Vector3.Dot(a - origin, normal)) > tol || Math.Abs(Vector3.Dot(b - origin, normal)) > tol)
            {
                continue;
            }

            var a2 = To2D(a);
            var b2 = To2D(b);
            if (wanted is not null || Touches(polygon, a2, b2, tol))
            {
                bars.Add((m, a2, b2));
            }
        }

        var shares = SharesOf(panel, polygon, bars, u, v, size, resolution);
        var cellCount = shares.CellCount;

        // Cada célula vale q·(área exata / número de células): a força total é a do pano.
        var cellForce = cellCount == 0 ? 0 : load.Value * PlaneGeometry.Area(outline) / cellCount;
        // Normal do pano: a mesma distribuição, decomposta nas três direções globais.
        var parts = load.Direction == LoadDirection.LocalZ
            ? new[] { (LoadDirection.GlobalX, normal.X), (LoadDirection.GlobalY, normal.Y), (LoadDirection.GlobalZ, normal.Z) }.Where(c => Math.Abs(c.Item2) > 1e-12).ToArray()
            : new[] { (load.Direction, 1.0) };
        var loads = new List<MemberDistributedLoad>();
        for (var index = 0; index < bars.Count; index++)
        {
            if (shares.Bins[index] is not { } forces)
            {
                continue;
            }

            var member = bars[index].Member;
            var length = member.Length;
            var step = length / forces.Length;
            var k = 0;
            while (k < forces.Length)
            {
                var start = k;
                while (k + 1 < forces.Length && forces[k + 1] == forces[start])
                {
                    k++;
                }

                k++;
                if (forces[start] == 0)
                {
                    continue;
                }

                var w = forces[start] * cellForce / step;
                var end = k == forces.Length ? (double?)null : k * step;
                foreach (var (direction, factor) in parts)
                {
                    loads.Add(new MemberDistributedLoad(member, direction, w * factor, w * factor, start * step, end));
                }
            }
        }

        return new PanelDistributionResult(loads, shares.Unassigned * cellForce);
    }

    /// <summary>
    /// Barras que o pano carregaria, mas que ficaram um pouco fora do plano dele (mais que a tolerância e até
    /// <paramref name="maxOffset"/> m): a carga delas vai, sem aviso, para as que estão no plano. Acontece com o canto do
    /// contorno digitado na altura do pilar, e não na da terça. Devolve a barra e o maior afastamento das pontas (m).
    /// </summary>
    public static IReadOnlyList<(Member Member, double Offset)> OffPlane(StructuralModel model, LoadPanel panel, double maxOffset = 0.15)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(panel);
        var outline = panel.Outline;
        var normal = PlaneGeometry.Normal(outline);
        var origin = outline[0];
        var u = (outline[1] - origin - normal * Vector3.Dot(outline[1] - origin, normal)).Normalized();
        var v = Vector3.Cross(normal, u);
        (double X, double Y) To2D(Vector3 p) => (Vector3.Dot(p - origin, u), Vector3.Dot(p - origin, v));
        var polygon = outline.Select(To2D).ToArray();
        var wanted = panel.Members?.ToHashSet();
        var found = new List<(Member, double)>();
        foreach (var m in model.Members.OrderBy(m => m.Id))
        {
            if (wanted is not null ? !wanted.Contains(m.Id) : m.Behavior == MemberBehavior.Truss || m.AxialLimit != AxialLimit.None)
                continue;
            var a = new Vector3(m.Start.X, m.Start.Y, m.Start.Z);
            var b = new Vector3(m.End.X, m.End.Y, m.End.Z);
            var offset = Math.Max(Math.Abs(Vector3.Dot(a - origin, normal)), Math.Abs(Vector3.Dot(b - origin, normal)));
            // o meio da barra dentro do contorno: a barra que só encosta na borda (o banzo da outra água) não conta
            var (pa, pb) = (To2D(a), To2D(b));
            if (offset > PlaneTolerance && offset <= maxOffset && Inside(polygon, ((pa.X + pb.X) / 2, (pa.Y + pb.Y) / 2)))
                found.Add((m, offset));
        }

        return found;
    }

    /// <summary>
    /// Barras que recebem do pano bem mais do que a faixa delas: a largura de influência (força por kN/m² dividida pelo
    /// comprimento, m) passa de <paramref name="factor"/> vezes a faixa geométrica, que é metade da distância até a barra
    /// paralela vizinha de cada lado, ou a distância até a borda do contorno quando não há vizinha. Só no pano numa
    /// direção, nas barras atravessadas pela direção do vão. Barras paralelas a até 15 cm do plano contam como
    /// vizinhas: é o caso em que elas ficaram fora do plano e a carga delas foi para uma só. Devolve a barra, a largura
    /// que recebeu e a faixa dela (m).
    /// </summary>
    public static IReadOnlyList<(Member Member, double Width, double Strip)> Concentrated(StructuralModel model, LoadPanel panel,
        double factor = 1.5)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(panel);
        // Só o pano numa direção tem faixa: no de duas direções a repartição por área de influência é outra conta.
        // Com a lista de barras, quem escolheu para onde vai a carga foi o usuário (o oitão pendurado no banzo da tesoura).
        if (panel.Distribution != PanelDistribution.OneWay || panel.SpanDirection is not { } spanDirection || panel.Members is not null)
            return [];
        var result = Distribute(model, panel, new PanelLoad(panel.Id, 1, LoadDirection.GlobalZ));
        var outline = panel.Outline;
        var normal = PlaneGeometry.Normal(outline);
        var origin = outline[0];
        var u = (outline[1] - origin - normal * Vector3.Dot(outline[1] - origin, normal)).Normalized();
        var v = Vector3.Cross(normal, u);
        (double X, double Y) To2D(Node n)
        {
            var p = new Vector3(n.X, n.Y, n.Z);
            return (Vector3.Dot(p - origin, u), Vector3.Dot(p - origin, v));
        }

        var polygon = outline.Select(p => (Vector3.Dot(p - origin, u), Vector3.Dot(p - origin, v))).ToArray();
        var wanted = panel.Members?.ToHashSet();
        // vizinhas possíveis: as barras que o pano carregaria, no plano ou até 15 cm dele, com o meio dentro ou na borda
        var near = new List<(Member M, (double X, double Y) A, (double X, double Y) B)>();
        foreach (var m in model.Members)
        {
            if (wanted is not null ? !wanted.Contains(m.Id) : m.Behavior == MemberBehavior.Truss || m.AxialLimit != AxialLimit.None)
                continue;
            var off = Math.Max(Math.Abs(Vector3.Dot(new Vector3(m.Start.X, m.Start.Y, m.Start.Z) - origin, normal)),
                Math.Abs(Vector3.Dot(new Vector3(m.End.X, m.End.Y, m.End.Z) - origin, normal)));
            var (a, b) = (To2D(m.Start), To2D(m.End));
            if (off <= 0.15 && Touches(polygon, a, b, 1e-3))
                near.Add((m, a, b));
        }

        var found = new List<(Member, double, double)>();
        foreach (var g in result.Loads.GroupBy(l => l.Member))
        {
            var m = g.Key;
            var width = Math.Abs(g.Sum(l => l.StartValue * ((l.EndPosition ?? m.Length) - l.StartPosition))) / m.Length;
            var (a, b) = (To2D(m.Start), To2D(m.End));
            var len = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
            if (len < 1e-9)
                continue;
            var d = ((b.X - a.X) / len, (b.Y - a.Y) / len);
            var n = (-d.Item2, d.Item1);
            var mid = ((a.X + b.X) / 2, (a.Y + b.Y) / 2);
            double Along((double X, double Y) p) => (p.X - a.X) * d.Item1 + (p.Y - a.Y) * d.Item2;
            double Across((double X, double Y) p) => (p.X - mid.Item1) * n.Item1 + (p.Y - mid.Item2) * n.Item2;
            // só as barras que recebem pelo vão (atravessadas pela direção do vão) têm faixa
            var span3 = spanDirection - normal * Vector3.Dot(spanDirection, normal);
            var span = (Vector3.Dot(span3, u), Vector3.Dot(span3, v));
            var spanLength = Math.Sqrt(span.Item1 * span.Item1 + span.Item2 * span.Item2);
            if (spanLength < 1e-9 || Math.Abs((span.Item1 * d.Item1 + span.Item2 * d.Item2) / spanLength) > Math.Sin(30 * Math.PI / 180))
                continue;
            // sem vizinha de um lado, a faixa vai até a borda inteira (o beiral sem barra é todo dela); com vizinha, metade
            double plus = Ray(polygon, mid, n), minus = Ray(polygon, mid, (-n.Item1, -n.Item2));
            bool plusNeighbor = false, minusNeighbor = false;
            foreach (var (o, oa, ob) in near)
            {
                if (o.Id == m.Id)
                    continue;
                var ol = Math.Sqrt((ob.X - oa.X) * (ob.X - oa.X) + (ob.Y - oa.Y) * (ob.Y - oa.Y));
                if (ol < 1e-9 || Math.Abs(((ob.X - oa.X) * d.Item1 + (ob.Y - oa.Y) * d.Item2) / ol) < Math.Cos(10 * Math.PI / 180))
                    continue;
                // trechos que se sobrepõem ao longo da barra
                double t0 = Math.Min(Along(oa), Along(ob)), t1 = Math.Max(Along(oa), Along(ob));
                if (t1 <= 1e-6 || t0 >= len - 1e-6)
                    continue;
                var s = (Across(oa) + Across(ob)) / 2;
                if (s > 1e-3 && (!plusNeighbor || s < plus))
                    (plus, plusNeighbor) = (s, true);
                else if (s < -1e-3 && (!minusNeighbor || -s < minus))
                    (minus, minusNeighbor) = (-s, true);
            }

            var strip = (plusNeighbor ? plus / 2 : plus) + (minusNeighbor ? minus / 2 : minus);
            if (width > factor * strip && width - strip > 0.1)
                found.Add((m, width, strip));
        }

        return found.OrderBy(f => f.Item1.Id).ToList();
    }

    // Distância do ponto à borda do contorno ao longo da direção dada; sem cruzar, zero (barra fora ou na borda).
    private static double Ray((double X, double Y)[] polygon, (double X, double Y) p, (double X, double Y) dir)
    {
        var best = double.PositiveInfinity;
        for (int i = 0, j = polygon.Length - 1; i < polygon.Length; j = i++)
        {
            var (q, r) = (polygon[j], polygon[i]);
            var e = (X: r.X - q.X, Y: r.Y - q.Y);
            var den = dir.X * e.Y - dir.Y * e.X;
            if (Math.Abs(den) < 1e-12)
                continue;
            var w = (X: q.X - p.X, Y: q.Y - p.Y);
            var t = (w.X * e.Y - w.Y * e.X) / den;
            var k = (w.X * dir.Y - w.Y * dir.X) / den;
            if (t > 1e-9 && k >= -1e-9 && k <= 1 + 1e-9)
                best = Math.Min(best, t);
        }

        return double.IsInfinity(best) ? 0 : best;
    }

    /// <summary>Quantas células do pano cada barra recebe, trecho a trecho: só geometria, vale para qualquer carga do pano.</summary>
    private sealed record Shares(int Resolution, (int Id, (double X, double Y) A, (double X, double Y) B)[] Bars, double[]?[] Bins, double Unassigned, int CellCount);

    // O mesmo pano aparece em todos os casos (vento, sobrecarga) e a cada edição do modelo na tela: a grade só é refeita
    // quando muda uma barra do plano. O pano é imutável; mudou o pano, mudou a chave.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<LoadPanel, Shares> Cache = new();

    private static Shares SharesOf(LoadPanel panel, (double X, double Y)[] polygon,
        List<(Member Member, (double X, double Y) A, (double X, double Y) B)> bars, Vector3 u, Vector3 v, double size, int resolution)
    {
        if (Cache.TryGetValue(panel, out var shares) && shares.Resolution == resolution && shares.Bars.Length == bars.Count
            && shares.Bars.Zip(bars).All(x => x.First == (x.Second.Member.Id, x.Second.A, x.Second.B)))
        {
            return shares;
        }

        double minX = polygon.Min(p => p.X), maxX = polygon.Max(p => p.X);
        double minY = polygon.Min(p => p.Y), maxY = polygon.Max(p => p.Y);
        var h = Math.Max(maxX - minX, maxY - minY) / Math.Max(resolution, 1);
        var nx = Math.Max(1, (int)Math.Round((maxX - minX) / h));
        var ny = Math.Max(1, (int)Math.Round((maxY - minY) / h));
        var hx = (maxX - minX) / nx;
        var hy = (maxY - minY) / ny;

        (double X, double Y) span = default;
        if (panel.Distribution == PanelDistribution.OneWay)
        {
            var d = panel.SpanDirection ?? throw new ArgumentException($"Pano {panel.Id}: falta a direção do vão.", nameof(panel));
            var s = (Vector3.Dot(d, u), Vector3.Dot(d, v));
            var len = Math.Sqrt(s.Item1 * s.Item1 + s.Item2 * s.Item2);
            span = (s.Item1 / len, s.Item2 / len);
        }

        // Empate (ponto à mesma distância de duas barras, sobre a bissetriz ou no meio do vão): a célula é repartida
        // igualmente, para que pano e barras simétricos deem cargas simétricas.
        var tie = 1e-9 * Math.Max(1, size);
        var bins = new double[bars.Count][];
        var unassigned = 0.0;
        var cellCount = 0;
        for (var i = 0; i < nx; i++)
        {
            for (var j = 0; j < ny; j++)
            {
                var p = (X: minX + (i + 0.5) * hx, Y: minY + (j + 0.5) * hy);
                if (!Inside(polygon, p))
                {
                    continue;
                }

                cellCount++;
                var targets = panel.Distribution == PanelDistribution.TwoWay ? Nearest(bars, p, tie) : AlongSpan(bars, p, span, tie);
                if (targets.Count == 0)
                {
                    unassigned += 1;
                    continue;
                }

                foreach (var (index, t) in targets)
                {
                    var bar = bars[index];
                    var count = Math.Max(1, (int)Math.Ceiling(Distance(bar.A, bar.B) / Math.Min(hx, hy) - 1e-9));
                    var forces = bins[index] ??= new double[count];
                    forces[Math.Min(count - 1, (int)(t * count))] += 1.0 / targets.Count;
                }
            }
        }

        shares = new Shares(resolution, bars.Select(b => (b.Member.Id, b.A, b.B)).ToArray(), bins, unassigned, cellCount);
        Cache.AddOrUpdate(panel, shares);
        return shares;
    }

    // Duas passadas sem lista intermediária: são 40 mil células por pano e centenas de panos num prédio.
    private static List<(int Index, double T)> Nearest(
        List<(Member Member, (double X, double Y) A, (double X, double Y) B)> bars, (double X, double Y) p, double tie)
    {
        (double T, double Distance) To(int k)
        {
            var (_, a, b) = bars[k];
            var t = Project(a, b, p);
            return (t, Distance((a.X + t * (b.X - a.X), a.Y + t * (b.Y - a.Y)), p));
        }

        var min = double.PositiveInfinity;
        for (var k = 0; k < bars.Count; k++)
        {
            min = Math.Min(min, To(k).Distance);
        }

        var found = new List<(int, double)>(2);
        for (var k = 0; k < bars.Count; k++)
        {
            var (t, distance) = To(k);
            if (distance <= min + tie)
            {
                found.Add((k, t));
            }
        }

        return found;
    }

    private static List<(int Index, double T)> AlongSpan(
        List<(Member Member, (double X, double Y) A, (double X, double Y) B)> bars, (double X, double Y) p, (double X, double Y) s, double tie)
    {
        var found = new List<(int, double, double)>();
        for (var k = 0; k < bars.Count; k++)
        {
            var (_, a, b) = bars[k];
            var e = (X: b.X - a.X, Y: b.Y - a.Y);
            var det = s.X * -e.Y - s.Y * -e.X;
            if (Math.Abs(det) < 1e-12 * Math.Max(1, Distance(a, b)))
            {
                continue; // barra paralela à direção do vão
            }

            // p + λ·s = a + t·e
            var r = (X: a.X - p.X, Y: a.Y - p.Y);
            var lambda = (r.X * -e.Y - r.Y * -e.X) / det;
            var t = (s.X * r.Y - s.Y * r.X) / det;
            if (t >= -1e-9 && t <= 1 + 1e-9)
            {
                found.Add((k, Math.Clamp(t, 0, 1), Math.Abs(lambda)));
            }
        }

        return Closest(found, tie);
    }

    private static List<(int Index, double T)> Closest(List<(int Index, double T, double Distance)> found, double tie)
    {
        if (found.Count == 0)
        {
            return new List<(int, double)>();
        }

        var min = found.Min(f => f.Distance);
        return found.Where(f => f.Distance <= min + tie).Select(f => (f.Index, f.T)).ToList();
    }

    private static double Project((double X, double Y) a, (double X, double Y) b, (double X, double Y) p)
    {
        var ex = b.X - a.X;
        var ey = b.Y - a.Y;
        var l2 = ex * ex + ey * ey;
        return l2 == 0 ? 0 : Math.Clamp(((p.X - a.X) * ex + (p.Y - a.Y) * ey) / l2, 0, 1);
    }

    private static double Distance((double X, double Y) a, (double X, double Y) b) =>
        Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    /// <summary>Ponto dentro do polígono (regra par-ímpar).</summary>
    internal static bool Inside((double X, double Y)[] polygon, (double X, double Y) p)
    {
        var inside = false;
        for (int i = 0, j = polygon.Length - 1; i < polygon.Length; j = i++)
        {
            var (xi, yi) = polygon[i];
            var (xj, yj) = polygon[j];
            if ((yi > p.Y) != (yj > p.Y) && p.X < (xj - xi) * (p.Y - yi) / (yj - yi) + xi)
            {
                inside = !inside;
            }
        }

        return inside;
    }

    /// <summary>Verdadeiro quando o segmento toca o polígono (dentro, sobre a borda ou cruzando-a).</summary>
    private static bool Touches((double X, double Y)[] polygon, (double X, double Y) a, (double X, double Y) b, double tol)
    {
        if (Inside(polygon, a) || Inside(polygon, b) || Inside(polygon, ((a.X + b.X) / 2, (a.Y + b.Y) / 2)))
        {
            return true;
        }

        for (int i = 0, j = polygon.Length - 1; i < polygon.Length; j = i++)
        {
            if (SegmentDistance(a, b, polygon[j], polygon[i]) <= tol)
            {
                return true;
            }
        }

        return false;
    }

    private static double SegmentDistance((double X, double Y) a, (double X, double Y) b, (double X, double Y) c, (double X, double Y) d)
    {
        static double Cross((double X, double Y) o, (double X, double Y) p, (double X, double Y) q) =>
            (p.X - o.X) * (q.Y - o.Y) - (p.Y - o.Y) * (q.X - o.X);
        var d1 = Cross(c, d, a);
        var d2 = Cross(c, d, b);
        var d3 = Cross(a, b, c);
        var d4 = Cross(a, b, d);
        if (((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0)) && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0)))
        {
            return 0;
        }

        double PointSegment((double X, double Y) p, (double X, double Y) s0, (double X, double Y) s1)
        {
            var t = Project(s0, s1, p);
            return Distance(p, (s0.X + t * (s1.X - s0.X), s0.Y + t * (s1.Y - s0.Y)));
        }

        return new[] { PointSegment(a, c, d), PointSegment(b, c, d), PointSegment(c, a, b), PointSegment(d, a, b) }.Min();
    }
}
