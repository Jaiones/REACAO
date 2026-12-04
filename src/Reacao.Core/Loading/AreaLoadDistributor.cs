using Reacao.Core.Model;

namespace Reacao.Core.Loading;

/// <summary>Como a carga de área vai para as barras do contorno.</summary>
public enum AreaLoadMethod
{
    /// <summary>
    /// Áreas de influência pelas charneiras (triângulos e trapézios), como pede a ABNT NBR 6118:2023, item 14.7.6.1,
    /// para as reações de apoio das lajes: retas a 45° entre bordas do mesmo tipo, a 60° a partir da borda engastada
    /// quando a outra é apoiada e a 90° quando a vizinha é livre. Só contornos convexos.
    /// </summary>
    Tributary,

    /// <summary>
    /// Uma direção: a carga vai em faixas paralelas a <see cref="AreaLoadOptions.SpanDirection"/> até as bordas onde a
    /// faixa termina; cada faixa reparte a sua carga como uma viga de um vão (metade para cada lado; 5/8 para o lado
    /// engastado e 3/8 para o apoiado; tudo para o apoio quando a outra ponta é livre). Bordas paralelas à faixa não
    /// recebem carga. Aceita contorno não convexo.
    /// </summary>
    OneWay,

    /// <summary>
    /// Duas direções: a carga se divide entre as faixas de <see cref="AreaLoadOptions.SpanDirection"/> e as da
    /// direção perpendicular pela igualdade das flechas das faixas que passam pelo centroide (método de Grashof e
    /// Rankine: qx·kx·lx⁴ = qy·ky·ly⁴, com k o coeficiente de flecha da viga de um vão com as ligações das pontas) e
    /// cada parcela vai como em <see cref="OneWay"/>. Sem o efeito da torção da placa, que o método ignora.
    /// </summary>
    TwoWay,
}

/// <summary>Condição de uma borda do contorno.</summary>
public enum PanelEdgeSupport
{
    /// <summary>Apoiada na barra (padrão).</summary>
    Simple,

    /// <summary>Engastada (laje contínua com a vizinha, por exemplo): recebe mais carga.</summary>
    Fixed,

    /// <summary>Livre: não recebe carga e dispensa barra.</summary>
    Free,
}

/// <summary>Opções da distribuição.</summary>
public sealed record AreaLoadOptions
{
    /// <summary>Método; o padrão são as áreas de influência.</summary>
    public AreaLoadMethod Method { get; init; } = AreaLoadMethod.Tributary;

    /// <summary>
    /// Direção das faixas em <see cref="AreaLoadMethod.OneWay"/> e da primeira faixa em
    /// <see cref="AreaLoadMethod.TwoWay"/>; é projetada no plano do contorno.
    /// </summary>
    public Vector3 SpanDirection { get; init; } = new(1, 0, 0);

    /// <summary>Condição de cada borda (lado i vai do vértice i ao i + 1); nulo = todas apoiadas.</summary>
    public IReadOnlyList<PanelEdgeSupport>? Edges { get; init; }

    /// <summary>
    /// Em <see cref="AreaLoadMethod.Tributary"/>: verdadeiro (padrão) leva a carga de cada borda uniforme ao longo
    /// dela, q·A/L, como a NBR 6118 permite; falso mantém a forma dos triângulos e trapézios.
    /// </summary>
    public bool Uniform { get; init; } = true;

    /// <summary>
    /// Em <see cref="AreaLoadMethod.TwoWay"/>: fração da carga que vai pelas faixas de
    /// <see cref="SpanDirection"/>; nulo = calculada por Grashof e Rankine.
    /// </summary>
    public double? SpanFraction { get; init; }
}

/// <summary>Carga que coube a uma borda do contorno.</summary>
/// <param name="Index">Lado do contorno (do vértice <paramref name="Index"/> ao seguinte).</param>
/// <param name="Support">Condição da borda.</param>
/// <param name="Length">Comprimento do lado.</param>
/// <param name="Force">Força total que a borda recebe (mesmo sinal da pressão).</param>
/// <param name="Members">Barras que recebem a carga, do início para o fim do lado.</param>
public sealed record AreaLoadEdge(int Index, PanelEdgeSupport Support, double Length, double Force, IReadOnlyList<Member> Members);

/// <summary>Resultado da distribuição: as cargas lineares e concentradas nas barras e o resumo por borda.</summary>
public sealed record AreaLoadDistribution(
    double Area,
    double Pressure,
    IReadOnlyList<MemberDistributedLoad> Distributed,
    IReadOnlyList<MemberPointLoad> Concentrated,
    IReadOnlyList<AreaLoadEdge> Edges)
{
    /// <summary>Fração da carga que foi pelas faixas de <see cref="AreaLoadOptions.SpanDirection"/> (duas direções).</summary>
    public double? SpanFraction { get; init; }

    /// <summary>Põe as cargas no caso e devolve o caso.</summary>
    public LoadCase AddTo(LoadCase loadCase)
    {
        foreach (var l in Distributed)
        {
            loadCase.Add(l);
        }

        foreach (var l in Concentrated)
        {
            loadCase.Add(l);
        }

        return loadCase;
    }
}

/// <summary>
/// Distribuição de carga de área (kN/m²) para as barras do contorno, como os "panos" de carga dos programas de
/// pórtico: a laje não entra no modelo, só a carga dela nas vigas. O contorno é plano e os seus lados correm sobre
/// barras de pórtico (uma ou várias por lado, ponta com ponta); a área e as cargas são medidas no plano do contorno
/// (num pano inclinado, a pressão é por metro quadrado de pano). Lados livres dispensam barra.
/// </summary>
/// <remarks>
/// Onde a barra tem trecho rígido no sentido do eixo, a parte da carga sobre ele vira força concentrada na ponta do
/// trecho deformável. Cargas sobre barras de treliça não são criadas: o lado precisa de barras de pórtico.
/// </remarks>
public static class AreaLoadDistributor
{
    /// <summary>Distribui a pressão <paramref name="pressure"/> (força por área, com sinal) na direção global dada.</summary>
    /// <param name="outline">Vértices do contorno, em sequência; cada lado corre sobre barras (ou é livre).</param>
    /// <param name="direction">Direção da carga: <see cref="LoadDirection.GlobalX"/>, <c>GlobalY</c> ou <c>GlobalZ</c>.</param>
    public static AreaLoadDistribution Distribute(
        StructuralModel model,
        IReadOnlyList<Vector3> outline,
        double pressure,
        LoadDirection direction = LoadDirection.GlobalZ,
        AreaLoadOptions? options = null,
        double tolerance = 1e-6)
    {
        options ??= new AreaLoadOptions();
        if (direction is not (LoadDirection.GlobalX or LoadDirection.GlobalY or LoadDirection.GlobalZ))
        {
            throw new ArgumentException("A carga de área vai numa direção global (X, Y ou Z).", nameof(direction));
        }

        if (!double.IsFinite(pressure))
        {
            throw new ArgumentException("A pressão precisa ser um número finito.", nameof(pressure));
        }

        var panel = new Panel(outline, tolerance);
        var n = panel.Count;
        var supports = options.Edges ?? Enumerable.Repeat(PanelEdgeSupport.Simple, n).ToArray();
        if (supports.Count != n)
        {
            throw new ArgumentException($"São {n} lados e {supports.Count} condições de borda.", nameof(options));
        }

        if (supports.All(s => s == PanelEdgeSupport.Free))
        {
            throw new ArgumentException("O contorno precisa de pelo menos uma borda apoiada ou engastada.", nameof(options));
        }

        var edgeLoads = Enumerable.Range(0, n).Select(_ => new EdgeLoad()).ToArray();
        double? fraction = null;
        switch (options.Method)
        {
            case AreaLoadMethod.Tributary:
                Tributary(panel, supports, pressure, options.Uniform, edgeLoads);
                break;
            case AreaLoadMethod.OneWay:
                OneWay(panel, supports, panel.InPlane(options.SpanDirection), pressure, edgeLoads);
                break;
            case AreaLoadMethod.TwoWay:
                var dx = panel.InPlane(options.SpanDirection);
                var dy = (-dx.V, dx.U);
                fraction = options.SpanFraction ?? GrashofRankine(panel, supports, dx, dy);
                if (fraction is < 0 or > 1 || !double.IsFinite(fraction.Value))
                {
                    throw new ArgumentException("A fração das duas direções precisa estar entre 0 e 1.", nameof(options));
                }

                OneWay(panel, supports, dx, pressure * fraction.Value, edgeLoads);
                OneWay(panel, supports, dy, pressure * (1 - fraction.Value), edgeLoads);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(options));
        }

        var distributed = new List<MemberDistributedLoad>();
        var concentrated = new List<MemberPointLoad>();
        var edges = new List<AreaLoadEdge>();
        for (var i = 0; i < n; i++)
        {
            var load = edgeLoads[i];
            var force = load.Total;
            IReadOnlyList<Member> members = Array.Empty<Member>();
            if (load.Pieces.Count > 0 || load.Points.Count > 0)
            {
                members = panel.MembersOn(model, i);
                foreach (var m in members)
                {
                    Map(panel, i, m, load, direction, distributed, concentrated);
                }
            }

            edges.Add(new AreaLoadEdge(i, supports[i], panel.Length(i), force, members));
        }

        return new AreaLoadDistribution(panel.Area, pressure, distributed, concentrated, edges) { SpanFraction = fraction };
    }

    // ------------------------------------------------------------------ áreas de influência

    private static double Weight(PanelEdgeSupport s) => s switch
    {
        PanelEdgeSupport.Simple => 1,
        // Reta a 60° da borda engastada: num ponto dela, distância à engastada / distância à apoiada = tg 60°.
        PanelEdgeSupport.Fixed => Math.Sqrt(3),
        _ => 0,
    };

    private static void Tributary(Panel panel, IReadOnlyList<PanelEdgeSupport> supports, double q, bool uniform, EdgeLoad[] loads)
    {
        if (!panel.IsConvex)
        {
            throw new NotSupportedException("As áreas de influência só valem para contorno convexo: divida o pano em partes convexas.");
        }

        for (var i = 0; i < panel.Count; i++)
        {
            var wi = Weight(supports[i]);
            if (wi == 0)
            {
                continue;
            }

            // Região da borda i: pontos do pano mais perto (pela distância ponderada às retas dos lados) da borda i
            // que de qualquer outra borda com carga. Num contorno convexo é a face da borda no esqueleto das
            // bissetrizes; cada condição é um semiplano, e a região é um polígono convexo.
            var region = panel.Polygon.ToList();
            for (var j = 0; j < panel.Count && region.Count > 0; j++)
            {
                var wj = Weight(supports[j]);
                if (j == i || wj == 0)
                {
                    continue;
                }

                region = Clip(region, p => panel.Distance(j, p) / wj - panel.Distance(i, p) / wi);
            }

            var area = PolygonArea(region);
            if (area <= 0)
            {
                continue;
            }

            var length = panel.Length(i);
            if (uniform)
            {
                var w = q * area / length;
                loads[i].Pieces.Add((0, length, w, w));
                continue;
            }

            // Forma: largura da região na normal ao lado, em cada abscissa (linear entre as projeções dos vértices).
            var local = region.Select(p => (S: panel.Along(i, p), N: panel.Distance(i, p))).ToList();
            var stops = local.Select(p => p.S).Distinct().OrderBy(s => s).ToList();
            for (var k = 0; k + 1 < stops.Count; k++)
            {
                double s0 = stops[k], s1 = stops[k + 1];
                if (s1 - s0 <= 1e-12 * length)
                {
                    continue;
                }

                double w0 = q * Width(local, s0, s0 + (s1 - s0) * 1e-9), w1 = q * Width(local, s1, s1 - (s1 - s0) * 1e-9);
                AddPiece(loads[i], length, s0, s1, w0, w1);
            }
        }
    }

    /// <summary>Extensão em N do polígono convexo na abscissa s (perto de s, do lado de <paramref name="probe"/>).</summary>
    private static double Width(List<(double S, double N)> polygon, double s, double probe)
    {
        double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
        for (var k = 0; k < polygon.Count; k++)
        {
            var a = polygon[k];
            var b = polygon[(k + 1) % polygon.Count];
            if ((a.S - probe) * (b.S - probe) > 0 || Math.Abs(b.S - a.S) < 1e-15)
            {
                continue;
            }

            var t = (s - a.S) / (b.S - a.S);
            var nn = a.N + (b.N - a.N) * t;
            lo = Math.Min(lo, nn);
            hi = Math.Max(hi, nn);
        }

        return hi > lo ? hi - lo : 0;
    }

    /// <summary>Trecho linear no lado; a parte fora de [0, L] (região que passa da ponta) vira força na ponta.</summary>
    private static void AddPiece(EdgeLoad load, double length, double s0, double s1, double w0, double w1)
    {
        double W(double s) => w0 + (w1 - w0) * (s - s0) / (s1 - s0);
        if (s0 < 0)
        {
            var e = Math.Min(s1, 0);
            load.Points.Add((0, (W(s0) + W(e)) / 2 * (e - s0)));
        }

        if (s1 > length)
        {
            var b = Math.Max(s0, length);
            load.Points.Add((length, (W(b) + W(s1)) / 2 * (s1 - b)));
        }

        double c0 = Math.Max(s0, 0), c1 = Math.Min(s1, length);
        if (c1 > c0)
        {
            load.Pieces.Add((c0, c1, W(c0), W(c1)));
        }
    }

    // ------------------------------------------------------------------ uma e duas direções

    /// <summary>Parcela da faixa que vai para a ponta i, com a ponta j do outro lado.</summary>
    private static double Share(PanelEdgeSupport i, PanelEdgeSupport j) => (i, j) switch
    {
        (PanelEdgeSupport.Free, PanelEdgeSupport.Free) => throw new ArgumentException("Uma faixa da carga termina em duas bordas livres e não tem apoio."),
        (PanelEdgeSupport.Free, _) => 0,
        (_, PanelEdgeSupport.Free) => 1,
        (PanelEdgeSupport.Fixed, PanelEdgeSupport.Simple) => 5.0 / 8,
        (PanelEdgeSupport.Simple, PanelEdgeSupport.Fixed) => 3.0 / 8,
        _ => 0.5,
    };

    /// <summary>Coeficiente da flecha máxima da viga de um vão sob carga uniforme, f = k·q·l⁴/(E·I).</summary>
    private static double DeflectionCoefficient(PanelEdgeSupport a, PanelEdgeSupport b) => (a, b) switch
    {
        (PanelEdgeSupport.Free, PanelEdgeSupport.Free) => throw new ArgumentException("Uma faixa da carga termina em duas bordas livres e não tem apoio."),
        (PanelEdgeSupport.Free, _) or (_, PanelEdgeSupport.Free) => 1.0 / 8,
        (PanelEdgeSupport.Fixed, PanelEdgeSupport.Fixed) => 1.0 / 384,
        (PanelEdgeSupport.Fixed, _) or (_, PanelEdgeSupport.Fixed) => 1.0 / 185,
        _ => 5.0 / 384,
    };

    private static double GrashofRankine(Panel panel, IReadOnlyList<PanelEdgeSupport> supports, (double U, double V) dx, (double U, double V) dy)
    {
        var c = panel.Centroid;
        if (!panel.Contains(c))
        {
            throw new NotSupportedException("O centroide fica fora do pano: dê a fração das duas direções (SpanFraction) ou divida o pano.");
        }

        (double Length, double K) Strip((double U, double V) d)
        {
            var (fwd, ef) = panel.Ray(c, d);
            var (back, eb) = panel.Ray(c, (-d.U, -d.V));
            return (fwd + back, DeflectionCoefficient(supports[ef], supports[eb]));
        }

        var (lx, kx) = Strip(dx);
        var (ly, ky) = Strip(dy);
        double ax = kx * Math.Pow(lx, 4), ay = ky * Math.Pow(ly, 4);
        return ay / (ax + ay);
    }

    private static void OneWay(Panel panel, IReadOnlyList<PanelEdgeSupport> supports, (double U, double V) d, double q, EdgeLoad[] loads)
    {
        if (q == 0)
        {
            return;
        }

        for (var i = 0; i < panel.Count; i++)
        {
            var (a, b) = panel.Ends(i);
            var length = panel.Length(i);
            var t = ((b.U - a.U) / length, (b.V - a.V) / length);
            var sin = t.Item1 * d.V - t.Item2 * d.U;
            if (Math.Abs(sin) < 1e-9)
            {
                continue;
            }

            // A faixa sai do lado para dentro do pano.
            var inward = panel.InwardNormal(i);
            (double U, double V) dir = inward.U * d.U + inward.V * d.V > 0 ? d : (-d.U, -d.V);

            // Abscissas onde a faixa passa por um vértice: entre elas, a faixa termina no mesmo lado.
            var stops = new SortedSet<double> { 0, length };
            foreach (var p in panel.Polygon)
            {
                // a + s·t + r·dir = p  →  s pela regra de Cramer.
                var det = t.Item1 * dir.V - t.Item2 * dir.U;
                var s = ((p.U - a.U) * dir.V - (p.V - a.V) * dir.U) / det;
                if (s > 1e-9 * length && s < length * (1 - 1e-9))
                {
                    stops.Add(s);
                }
            }

            var xs = stops.ToArray();
            for (var k = 0; k + 1 < xs.Length; k++)
            {
                double s0 = xs[k], s1 = xs[k + 1];
                var mid = (s0 + s1) / 2;
                var (_, j) = panel.Ray((a.U + t.Item1 * mid, a.V + t.Item2 * mid), dir);
                var share = Share(supports[i], supports[j]);
                if (share == 0)
                {
                    continue;
                }

                double Chord(double s) => panel.RayToLine((a.U + t.Item1 * s, a.V + t.Item2 * s), dir, j);
                var factor = q * share * Math.Abs(sin);
                loads[i].Pieces.Add((s0, s1, factor * Chord(s0), factor * Chord(s1)));
            }
        }
    }

    // ------------------------------------------------------------------ cargas nas barras

    private static void Map(
        Panel panel, int edge, Member m, EdgeLoad load, LoadDirection direction,
        List<MemberDistributedLoad> distributed, List<MemberPointLoad> concentrated)
    {
        var (sa, sb) = (panel.Abscissa(edge, m.Start), panel.Abscissa(edge, m.End));
        double lo = Math.Min(sa, sb), hi = Math.Max(sa, sb);
        var start = m.StartPoint;
        var axis = (m.EndPoint - start) * (1 / m.Length);
        var length = m.Length;
        double X(double s) => Vector3.Dot(panel.Point3(edge, s) - start, axis);

        void Point(double x, double f)
        {
            if (f != 0)
            {
                concentrated.Add(new MemberPointLoad(m, direction, f, Math.Clamp(x, 0, length)));
            }
        }

        foreach (var (s0, s1, w0, w1) in load.Pieces)
        {
            double c0 = Math.Max(s0, lo), c1 = Math.Min(s1, hi);
            if (c1 - c0 <= 1e-12 * Math.Max(1, hi - lo))
            {
                continue;
            }

            double W(double s) => w0 + (w1 - w0) * (s - s0) / (s1 - s0);
            double x0 = X(c0), x1 = X(c1), v0 = W(c0), v1 = W(c1);
            if (x0 > x1)
            {
                (x0, x1, v0, v1) = (x1, x0, v1, v0);
            }

            double V(double x) => v0 + (v1 - v0) * (x - x0) / (x1 - x0);

            // Parte sobre trecho rígido (fora de [0, L] da barra deformável): força na ponta.
            if (x0 < 0)
            {
                var e = Math.Min(x1, 0);
                Point(0, (v0 + V(e)) / 2 * (e - x0));
            }

            if (x1 > length)
            {
                var b = Math.Max(x0, length);
                Point(length, (V(b) + v1) / 2 * (x1 - b));
            }

            double d0 = Math.Max(x0, 0), d1 = Math.Min(x1, length);
            if (d1 - d0 > 1e-12 * length)
            {
                distributed.Add(new MemberDistributedLoad(m, direction, V(d0), V(d1), d0, d1));
            }
        }

        foreach (var (s, f) in load.Points)
        {
            // A força na ponta do lado vai para a barra que tem aquela ponta.
            var tol = 1e-9 * Math.Max(1, hi);
            if (s >= lo - tol && s <= hi + tol && load.PointTaken.Add(s))
            {
                Point(X(s), f);
            }
        }
    }

    private sealed class EdgeLoad
    {
        public List<(double S0, double S1, double W0, double W1)> Pieces { get; } = new();

        public List<(double S, double F)> Points { get; } = new();

        public HashSet<double> PointTaken { get; } = new();

        public double Total => Pieces.Sum(p => (p.W0 + p.W1) / 2 * (p.S1 - p.S0)) + Points.Sum(p => p.F);
    }

    // ------------------------------------------------------------------ geometria plana

    private static List<(double U, double V)> Clip(List<(double U, double V)> polygon, Func<(double U, double V), double> f)
    {
        var result = new List<(double U, double V)>();
        for (var k = 0; k < polygon.Count; k++)
        {
            var a = polygon[k];
            var b = polygon[(k + 1) % polygon.Count];
            double fa = f(a), fb = f(b);
            if (fa >= 0)
            {
                result.Add(a);
            }

            if ((fa >= 0) != (fb >= 0))
            {
                var t = fa / (fa - fb);
                result.Add((a.U + (b.U - a.U) * t, a.V + (b.V - a.V) * t));
            }
        }

        return result;
    }

    private static double PolygonArea(IReadOnlyList<(double U, double V)> p)
    {
        var a = 0.0;
        for (var k = 0; k < p.Count; k++)
        {
            var (u0, v0) = p[k];
            var (u1, v1) = p[(k + 1) % p.Count];
            a += u0 * v1 - u1 * v0;
        }

        return a / 2;
    }

    /// <summary>Contorno no seu plano, em coordenadas (U, V) com a área positiva (sentido anti-horário).</summary>
    private sealed class Panel
    {
        private readonly Vector3 _origin, _u, _v, _normal;
        private readonly double _tolerance;

        public Panel(IReadOnlyList<Vector3> outline, double tolerance)
        {
            if (outline.Count < 3)
            {
                throw new ArgumentException("O contorno precisa de pelo menos três vértices.", nameof(outline));
            }

            _tolerance = tolerance;
            var normal = Vector3.Zero;
            for (var i = 0; i < outline.Count; i++)
            {
                normal += Vector3.Cross(outline[i], outline[(i + 1) % outline.Count]);
            }

            if (normal.Length < 1e-12)
            {
                throw new ArgumentException("O contorno não tem área.", nameof(outline));
            }

            _normal = normal.Normalized();
            _origin = outline[0];
            _u = (outline[1] - _origin).Normalized();
            _v = Vector3.Cross(_normal, _u);
            Outline = outline;
            Polygon = outline.Select(p =>
            {
                var d = p - _origin;
                if (Math.Abs(Vector3.Dot(d, _normal)) > tolerance)
                {
                    throw new ArgumentException("Os vértices do contorno precisam estar no mesmo plano.", nameof(outline));
                }

                return (Vector3.Dot(d, _u), Vector3.Dot(d, _v));
            }).ToList();

            for (var i = 0; i < Count; i++)
            {
                if (Length(i) <= tolerance)
                {
                    throw new ArgumentException($"O lado {i} do contorno tem comprimento nulo.", nameof(outline));
                }
            }

            Area = PolygonArea(Polygon);
            double cu = 0, cv = 0;
            for (var k = 0; k < Count; k++)
            {
                var (u0, v0) = Polygon[k];
                var (u1, v1) = Polygon[(k + 1) % Count];
                var cross = u0 * v1 - u1 * v0;
                cu += (u0 + u1) * cross;
                cv += (v0 + v1) * cross;
            }

            Centroid = (cu / (6 * Area), cv / (6 * Area));
            IsConvex = Enumerable.Range(0, Count).All(k =>
            {
                var (a, b) = Ends(k);
                var c = Polygon[(k + 2) % Count];
                return (b.U - a.U) * (c.V - b.V) - (b.V - a.V) * (c.U - b.U) >= -1e-12 * Length(k) * Length((k + 1) % Count);
            });
        }

        public IReadOnlyList<Vector3> Outline { get; }

        public List<(double U, double V)> Polygon { get; }

        public int Count => Polygon.Count;

        public double Area { get; }

        public (double U, double V) Centroid { get; }

        public bool IsConvex { get; }

        public ((double U, double V) A, (double U, double V) B) Ends(int i) => (Polygon[i], Polygon[(i + 1) % Count]);

        public double Length(int i)
        {
            var (a, b) = Ends(i);
            return Math.Sqrt((b.U - a.U) * (b.U - a.U) + (b.V - a.V) * (b.V - a.V));
        }

        public (double U, double V) InwardNormal(int i)
        {
            var (a, b) = Ends(i);
            var l = Length(i);
            return (-(b.V - a.V) / l, (b.U - a.U) / l);
        }

        /// <summary>Distância (com sinal; positiva para dentro) do ponto à reta do lado i.</summary>
        public double Distance(int i, (double U, double V) p)
        {
            var (a, _) = Ends(i);
            var n = InwardNormal(i);
            return (p.U - a.U) * n.U + (p.V - a.V) * n.V;
        }

        /// <summary>Abscissa da projeção do ponto no lado i, a partir do vértice i.</summary>
        public double Along(int i, (double U, double V) p)
        {
            var (a, b) = Ends(i);
            var l = Length(i);
            return ((p.U - a.U) * (b.U - a.U) + (p.V - a.V) * (b.V - a.V)) / l;
        }

        public (double U, double V) InPlane(Vector3 direction)
        {
            var d = (Vector3.Dot(direction, _u), Vector3.Dot(direction, _v));
            var l = Math.Sqrt(d.Item1 * d.Item1 + d.Item2 * d.Item2);
            if (l < 1e-9 * Math.Max(1, direction.Length))
            {
                throw new ArgumentException("A direção das faixas é normal ao plano do contorno.");
            }

            return (d.Item1 / l, d.Item2 / l);
        }

        public bool Contains((double U, double V) p)
        {
            var inside = false;
            for (int i = 0, j = Count - 1; i < Count; j = i++)
            {
                var (ui, vi) = Polygon[i];
                var (uj, vj) = Polygon[j];
                if ((vi > p.V) != (vj > p.V) && p.U < (uj - ui) * (p.V - vi) / (vj - vi) + ui)
                {
                    inside = !inside;
                }
            }

            return inside;
        }

        /// <summary>Primeiro lado atingido pelo raio que sai de p na direção d (distância e lado).</summary>
        public (double Distance, int Edge) Ray((double U, double V) p, (double U, double V) d)
        {
            var best = (Distance: double.PositiveInfinity, Edge: -1);
            var scale = Math.Sqrt(Math.Abs(Area));
            for (var i = 0; i < Count; i++)
            {
                var (a, b) = Ends(i);
                double eu = b.U - a.U, ev = b.V - a.V;
                var det = d.U * -ev - d.V * -eu;
                if (Math.Abs(det) < 1e-14 * Length(i))
                {
                    continue;
                }

                double ru = a.U - p.U, rv = a.V - p.V;
                var r = (ru * -ev - rv * -eu) / det;
                var s = (d.U * rv - d.V * ru) / det;
                if (r > 1e-9 * scale && s >= -1e-12 && s <= 1 + 1e-12 && r < best.Distance)
                {
                    best = (r, i);
                }
            }

            if (best.Edge < 0)
            {
                throw new InvalidOperationException("A faixa de carga não encontrou o lado oposto do contorno.");
            }

            return best;
        }

        /// <summary>Distância de p, na direção d, até a reta do lado i.</summary>
        public double RayToLine((double U, double V) p, (double U, double V) d, int i)
        {
            var n = InwardNormal(i);
            return -Distance(i, p) / (d.U * n.U + d.V * n.V);
        }

        public Vector3 Point3(int i, double s)
        {
            var a = Outline[i];
            var b = Outline[(i + 1) % Count];
            return a + (b - a) * (s / (b - a).Length);
        }

        /// <summary>Abscissa do nó no lado i (o nó precisa estar sobre a reta do lado).</summary>
        public double Abscissa(int i, Node node)
        {
            var a = Outline[i];
            var dir = (Outline[(i + 1) % Count] - a).Normalized();
            return Vector3.Dot(new Vector3(node.X, node.Y, node.Z) - a, dir);
        }

        /// <summary>Barras de pórtico sobre o lado i, ponta com ponta, cobrindo o lado inteiro.</summary>
        public IReadOnlyList<Member> MembersOn(StructuralModel model, int i)
        {
            var a = Outline[i];
            var b = Outline[(i + 1) % Count];
            var length = (b - a).Length;
            var dir = (b - a) * (1 / length);
            bool OnLine(Node n, out double s)
            {
                var d = new Vector3(n.X, n.Y, n.Z) - a;
                s = Vector3.Dot(d, dir);
                return (d - dir * s).Length <= _tolerance && s >= -_tolerance && s <= length + _tolerance;
            }

            var found = new List<(double Lo, double Hi, Member M)>();
            foreach (var m in model.Members)
            {
                if (m.Behavior == MemberBehavior.Frame && OnLine(m.Start, out var s0) && OnLine(m.End, out var s1) && Math.Abs(s1 - s0) > _tolerance)
                {
                    found.Add((Math.Min(s0, s1), Math.Max(s0, s1), m));
                }
            }

            found.Sort((x, y) => x.Lo.CompareTo(y.Lo));
            var reach = 0.0;
            foreach (var (lo, hi, m) in found)
            {
                if (lo > reach + _tolerance)
                {
                    break;
                }

                if (lo < reach - _tolerance)
                {
                    throw new ArgumentException($"As barras sobre o lado {i} do contorno se sobrepõem (barra {m.Id}).");
                }

                reach = hi;
            }

            if (reach < length - _tolerance)
            {
                throw new ArgumentException(
                    $"O lado {i} do contorno recebe carga, mas as barras de pórtico não o cobrem de ponta a ponta (falta a partir de {reach:G4}). Lance as barras ou marque a borda como livre.");
            }

            return found.Select(f => f.M).ToList();
        }
    }
}
