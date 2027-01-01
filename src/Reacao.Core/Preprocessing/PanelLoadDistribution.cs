using Reacao.Core.Model;

namespace Reacao.Core.Preprocessing;

/// <summary>Cargas que um pano levou às barras e a parte que não achou barra.</summary>
/// <param name="Loads">Cargas distribuídas nas barras (trechos de valor constante).</param>
/// <param name="Unassigned">Força que não chegou a nenhuma barra (kN, na direção da carga).</param>
public sealed record PanelDistributionResult(IReadOnlyList<MemberDistributedLoad> Loads, double Unassigned);

/// <summary>
/// Distribuição da carga de um pano às barras do seu plano (ADR 0050):
/// <list type="bullet">
/// <item>em duas direções, o pano é dividido numa grade fina e a força de cada célula vai para a barra mais próxima, o que reparte o pano pelas bissetrizes entre as barras (num
/// retângulo apoiado nos quatro lados, triângulos e trapézios com linhas a 45°, a regra das áreas de influência que a
/// NBR 6118:2023, 14.7.6.1, admite para as reações das lajes);</item>
/// <item>numa direção, para a barra mais próxima ao longo da direção do vão: o pano é cortado em tiras nessa direção, com
/// cortes nos vértices e nas pontas das barras, e cada tira se reparte pelo meio da distância entre as barras (exato).</item>
/// </list>
/// Na barra, as forças são somadas em trechos do tamanho da célula e viram cargas distribuídas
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

            // Na planta do pano vale o eixo físico (nó + trecho rígido), o mesmo do comprimento em que a carga é posta:
            // com o pilar fora do eixo da viga, a linha dos nós cruzava o pano.
            var a2 = To2D(m.StartPoint);
            var b2 = To2D(m.EndPoint);
            if (wanted is not null || Touches(polygon, a2, b2, tol))
            {
                bars.Add((m, a2, b2));
            }
        }

        // Faixas (vento por zona, formato 65): a pressão de cada célula é a da faixa dela; sem faixas, peso 1.
        Band? band = load.Bands is { } bands
            ? new Band(bands, Vector3.Dot(origin, bands.Axis), Vector3.Dot(u, bands.Axis), Vector3.Dot(v, bands.Axis))
            : null;
        var shares = SharesOf(panel, polygon, bars, u, v, size, resolution, band);

        // A parte de cada barra vale q·(área exata / total repartido): a força total é a do pano.
        // Com faixas, o peso de cada célula é a pressão da faixa; dividir pela soma dos pesos fecha a força do pano mesmo com a
        // grade cortando as faixas fora dos limites (sem isso sobrava ~0,1 % entre carga e reação).
        var weights = shares.Unassigned + shares.Bins.Sum(b => b?.Sum() ?? 0);
        var cellForce = band is not null && Math.Abs(weights) > 1e-9 * shares.Total
            ? load.Value * PlaneGeometry.Area(outline) / weights
            : shares.Total == 0 ? 0 : (load.Bands is { } lb ? load.Value / lb.Reference : load.Value) * PlaneGeometry.Area(outline) / shares.Total;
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
                while (k + 1 < forces.Length && Math.Abs(forces[k + 1] - forces[start]) <= 1e-9 * Math.Abs(forces[start]))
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
    private sealed record Shares(int Resolution, (int Id, (double X, double Y) A, (double X, double Y) B)[] Bars, double[]?[] Bins, double Unassigned, double Total);

    // O mesmo pano aparece em todos os casos (vento, sobrecarga) e a cada edição do modelo na tela: a grade só é refeita
    // quando muda uma barra do plano. O pano é imutável; mudou o pano, mudou a chave.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<LoadPanel, Shares> Cache = new();

    /// <summary>Faixas no plano do pano: t(X, Y) = T0 + X·Du + Y·Dv é a coordenada ao longo do eixo delas.</summary>
    private sealed record Band(PanelLoadBands Bands, double T0, double Du, double Dv)
    {
        public double At((double X, double Y) p) => Bands.At(T0 + p.X * Du + p.Y * Dv);

        /// <summary>Integral da pressão no segmento a–b (pressão × comprimento), cortado onde muda de faixa.</summary>
        public double Along((double X, double Y) a, (double X, double Y) b)
        {
            var length = Distance(a, b);
            if (length <= 0) return 0;
            var (ta, tb) = (T0 + a.X * Du + a.Y * Dv, T0 + b.X * Du + b.Y * Dv);
            if (Math.Abs(tb - ta) < 1e-12) return Bands.At(ta) * length;
            var (lo, hi) = (Math.Min(ta, tb), Math.Max(ta, tb));
            var cuts = Bands.Steps.Select(s => s.From).Where(f => f > lo && f < hi).Prepend(lo).Append(hi).ToList();
            var sum = 0.0;
            for (var i = 0; i + 1 < cuts.Count; i++)
                sum += Bands.At((cuts[i] + cuts[i + 1]) / 2) * (cuts[i + 1] - cuts[i]);
            return sum / (hi - lo) * length;
        }
    }

    // Com faixas, a repartição depende da carga: não vai para o cache da geometria.
    private static Shares SharesOf(LoadPanel panel, (double X, double Y)[] polygon,
        List<(Member Member, (double X, double Y) A, (double X, double Y) B)> bars, Vector3 u, Vector3 v, double size, int resolution, Band? band = null)
    {
        if (band is null && Cache.TryGetValue(panel, out var shares) && shares.Resolution == resolution && shares.Bars.Length == bars.Count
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

        if (panel.Distribution == PanelDistribution.OneWay)
        {
            var d = panel.SpanDirection ?? throw new ArgumentException($"Pano {panel.Id}: falta a direção do vão.", nameof(panel));
            var s = (Vector3.Dot(d, u), Vector3.Dot(d, v));
            var len = Math.Sqrt(s.Item1 * s.Item1 + s.Item2 * s.Item2);
            var strips = Strips(polygon, bars, (s.Item1 / len, s.Item2 / len), h, size, band);
            shares = new Shares(resolution, bars.Select(b => (b.Member.Id, b.A, b.B)).ToArray(), strips.Bins, strips.Unassigned, strips.Total);
            if (band is null) Cache.AddOrUpdate(panel, shares);
            return shares;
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
                var targets = Nearest(bars, p, tie);
                if (targets.Count == 0)
                {
                    unassigned += band?.At(p) ?? 1;
                    continue;
                }

                foreach (var (index, t) in targets)
                {
                    var bar = bars[index];
                    var count = Math.Max(1, (int)Math.Ceiling(Distance(bar.A, bar.B) / Math.Min(hx, hy) - 1e-9));
                    var forces = bins[index] ??= new double[count];
                    forces[Math.Min(count - 1, (int)(t * count))] += (band?.At(p) ?? 1) / targets.Count;
                }
            }
        }

        shares = new Shares(resolution, bars.Select(b => (b.Member.Id, b.A, b.B)).ToArray(), bins, unassigned, cellCount);
        if (band is null) Cache.AddOrUpdate(panel, shares);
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

    /// <summary>
    /// Pano numa direção, por tiras ao longo do vão <paramref name="s"/>: em cada tira a linha do meio cruza as barras, e
    /// cada barra leva o pedaço do pano até o meio da distância às vizinhas (barras no mesmo ponto dividem por igual). As
    /// tiras se cortam nos vértices do pano e nas pontas das barras, onde a repartição muda; entre dois cortes ela varia
    /// linearmente, e o valor do meio é o exato.
    /// </summary>
    private static (double[]?[] Bins, double Unassigned, double Total) Strips((double X, double Y)[] polygon,
        List<(Member Member, (double X, double Y) A, (double X, double Y) B)> bars, (double X, double Y) s, double h, double size, Band? band = null)
    {
        (double S, double P) Turn((double X, double Y) q) => (q.X * s.X + q.Y * s.Y, q.Y * s.X - q.X * s.Y);
        (double X, double Y) Back(double S, double P) => (S * s.X - P * s.Y, S * s.Y + P * s.X);
        // Pressão × comprimento no trecho da tira (sem faixas, o comprimento).
        double Weight(double from, double to, double p) => band is null ? to - from : band.Along(Back(from, p), Back(to, p));
        var tol = 1e-6 * Math.Max(1, size);
        var outline = polygon.Select(Turn).ToArray();
        // Barra paralela à direção do vão não recebe nada.
        var lines = bars.Select((b, k) => (Index: k, A: Turn(b.A), B: Turn(b.B))).Where(l => Math.Abs(l.A.P - l.B.P) > tol).ToList();
        double low = outline.Min(q => q.P), high = outline.Max(q => q.P);
        var cuts = new List<double> { low };
        foreach (var c in outline.Select(q => q.P).Concat(lines.SelectMany(l => new[] { l.A.P, l.B.P })).Append(high).Order())
        {
            if (c > cuts[^1] + tol && c <= high)
                cuts.Add(c);
        }

        var bins = new double[bars.Count][];
        double unassigned = 0, total = 0;
        for (var c = 0; c + 1 < cuts.Count; c++)
        {
            var count = Math.Max(1, (int)Math.Ceiling((cuts[c + 1] - cuts[c]) / h - 1e-9));
            var width = (cuts[c + 1] - cuts[c]) / count;
            for (var i = 0; i < count; i++)
            {
                var from = cuts[c] + i * width;
                var middle = from + width / 2;
                double At((double S, double P) a, (double S, double P) b) => a.S + (middle - a.P) / (b.P - a.P) * (b.S - a.S);
                var edges = outline.Select((q, j) => (A: q, B: outline[(j + 1) % outline.Length]))
                    .Where(e => e.A.P > middle != e.B.P > middle).Select(e => At(e.A, e.B)).Order().ToList();
                var crossings = lines.Where(l => l.A.P > middle != l.B.P > middle).Select(l => (l.Index, l.A, l.B, S: At(l.A, l.B))).OrderBy(l => l.S).ToList();
                var groups = new List<(double S, int First, int Count)>();
                for (var k = 0; k < crossings.Count; k++)
                {
                    if (groups.Count > 0 && crossings[k].S - groups[^1].S <= tol)
                        groups[^1] = groups[^1] with { Count = groups[^1].Count + 1 };
                    else
                        groups.Add((crossings[k].S, k, 1));
                }

                for (var e = 0; e + 1 < edges.Count; e += 2)
                {
                    total += (edges[e + 1] - edges[e]) * width;
                    if (groups.Count == 0)
                        unassigned += Weight(edges[e], edges[e + 1], middle) * width;
                    for (var g = 0; g < groups.Count; g++)
                    {
                        var start = g == 0 ? edges[e] : Math.Max(edges[e], (groups[g - 1].S + groups[g].S) / 2);
                        var end = g == groups.Count - 1 ? edges[e + 1] : Math.Min(edges[e + 1], (groups[g].S + groups[g + 1].S) / 2);
                        if (end <= start)
                            continue;
                        var area = Weight(start, end, middle) * width / groups[g].Count;
                        foreach (var bar in crossings.Skip(groups[g].First).Take(groups[g].Count))
                            Spread(bar.Index, (from - bar.A.P) / (bar.B.P - bar.A.P), (from + width - bar.A.P) / (bar.B.P - bar.A.P), area);
                    }
                }
            }
        }

        return (bins, unassigned, total);

        // A força da tira se espalha por igual no trecho t0–t1 da barra, repartida pelos pedaços que ele cobre.
        void Spread(int index, double t0, double t1, double area)
        {
            var (_, a, b) = bars[index];
            var forces = bins[index] ??= new double[Math.Max(1, (int)Math.Ceiling(Distance(a, b) / h - 1e-9))];
            var (lo, hi) = (Math.Clamp(Math.Min(t0, t1), 0, 1) * forces.Length, Math.Clamp(Math.Max(t0, t1), 0, 1) * forces.Length);
            if (hi - lo <= 1e-12)
                return;
            for (var k = (int)lo; k < Math.Min(forces.Length, hi); k++)
                forces[k] += area * Math.Max(0, Math.Min(hi, k + 1) - Math.Max(lo, k)) / (hi - lo);
        }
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
