namespace Reacao.Catalogs.Sections;

/// <summary>
/// Seção de parede fina qualquer, aberta ou fechada, ramificada ou não, descrita pela linha média: trechos retos
/// com espessura constante entre nós. Trechos de espessura zero são ligações rígidas (solda pontual entre peças):
/// passam a área setorial e o fluxo de cisalhamento, mas não têm área.
/// <para>
/// Calcula a constante de torção de Saint-Venant (células pela fórmula de Bredt generalizada para várias células,
/// partes abertas por Σ b·t³/3), o centro de cisalhamento pelo fluxo de cisalhamento (com as correções de
/// compatibilidade de cada célula) e, nas seções abertas, a constante de empenamento pela área setorial
/// normalizada. Teoria de Vlasov para parede fina: Timoshenko e Gere, Theory of Elastic Stability, 2ª ed., cap. 5;
/// Megson, Aircraft Structures, cap. 17 e 18 (seções fechadas de várias células); citados de memória.
/// </para>
/// </summary>
internal sealed class ThinWalledGraph
{
    private readonly List<(double X, double Y)> _nodes = [];
    private readonly List<(int A, int B, double T)> _edges = [];

    /// <summary>Distância abaixo da qual dois nós são o mesmo.</summary>
    private const double Tolerance = 1e-7;

    public int Node(double x, double y)
    {
        for (var i = 0; i < _nodes.Count; i++)
            if (Math.Abs(_nodes[i].X - x) < Tolerance && Math.Abs(_nodes[i].Y - y) < Tolerance)
                return i;
        _nodes.Add((x, y));
        return _nodes.Count - 1;
    }

    /// <summary>
    /// Acrescenta um trecho; espessura zero é uma ligação rígida. Um trecho repetido (duas chapas encostadas face a
    /// face, soldadas) soma as espessuras: vira uma parede só.
    /// </summary>
    public void Add((double X, double Y) a, (double X, double Y) b, double t)
    {
        var i = Node(a.X, a.Y);
        var j = Node(b.X, b.Y);
        if (i == j) return;
        var k = _edges.FindIndex(e => e.A == i && e.B == j || e.A == j && e.B == i);
        if (k < 0) _edges.Add((i, j, t));
        else _edges[k] = (_edges[k].A, _edges[k].B, _edges[k].T + t);
    }

    /// <summary>Nó mais próximo de um ponto (para ligar peças pelo ponto de contato).</summary>
    public (double X, double Y) Nearest(double x, double y) =>
        _nodes.MinBy(n => (n.X - x) * (n.X - x) + (n.Y - y) * (n.Y - y));

    /// <param name="ShearAreaX">Área efetiva de cisalhamento para força em x: V² / ∫ q²/t ds (energia do fluxo).</param>
    /// <param name="ShearAreaY">Idem para força em y.</param>
    /// <param name="OpenThickness">Maior espessura dos trechos fora das células (τ = T·t/J de Saint-Venant).</param>
    /// <param name="CellShear">Maior q/t das células por unidade de G·θ (τ = T·CellShear/J, Bredt).</param>
    /// <param name="WarpingOrdinate">Maior |ω_n| da seção aberta (σ_w = B·ω_n/C_w).</param>
    public sealed record Result(double J, double Area, (double X, double Y) ShearCenter, double Cw, int Cells,
        double ShearAreaX = 0, double ShearAreaY = 0, double OpenThickness = 0, double CellShear = 0, double WarpingOrdinate = 0);

    public Result Solve()
    {
        if (_edges.Count == 0) throw new InvalidOperationException("Seção de parede fina sem trechos.");
        var n = _nodes.Count;
        var adjacency = Enumerable.Range(0, n).Select(_ => new List<int>()).ToArray();
        for (var e = 0; e < _edges.Count; e++)
        {
            adjacency[_edges[e].A].Add(e);
            adjacency[_edges[e].B].Add(e);
        }

        // Árvore geradora por busca em largura; os trechos fora dela fecham as células.
        var parentEdge = Enumerable.Repeat(-1, n).ToArray();
        var depth = Enumerable.Repeat(-1, n).ToArray();
        var order = new List<int> { 0 };
        depth[0] = 0;
        var inTree = new bool[_edges.Count];
        for (var k = 0; k < order.Count; k++)
        {
            var u = order[k];
            foreach (var e in adjacency[u])
            {
                var v = Other(e, u);
                if (depth[v] >= 0) continue;
                depth[v] = depth[u] + 1;
                parentEdge[v] = e;
                inTree[e] = true;
                order.Add(v);
            }
        }
        if (order.Count != n) throw new ArgumentException("As peças da seção não estão ligadas entre si.");

        // Propriedades da linha média.
        double area = 0, sx = 0, sy = 0;
        foreach (var (a, b, t) in _edges)
        {
            var da = t * Length(a, b);
            area += da;
            sx += da * (_nodes[a].X + _nodes[b].X) / 2;
            sy += da * (_nodes[a].Y + _nodes[b].Y) / 2;
        }
        double cx = sx / area, cy = sy / area;
        double ixx = 0, iyy = 0, ixy = 0;
        foreach (var (a, b, t) in _edges)
        {
            double xa = _nodes[a].X - cx, ya = _nodes[a].Y - cy, xb = _nodes[b].X - cx, yb = _nodes[b].Y - cy;
            var w = t * Length(a, b) / 6;
            ixx += w * (2 * ya * ya + 2 * ya * yb + 2 * yb * yb);
            iyy += w * (2 * xa * xa + 2 * xa * xb + 2 * xb * xb);
            ixy += w * (2 * xa * ya + xa * yb + xb * ya + 2 * xb * yb);
        }

        // Células: cada trecho fora da árvore fecha um ciclo com o caminho da árvore entre as suas pontas.
        var cycles = new List<(int Edge, int Sign)[]>();
        for (var e = 0; e < _edges.Count; e++)
        {
            if (inTree[e]) continue;
            var path = new List<(int, int)> { (e, +1) }; // percorrido de A para B, volta de B até A pela árvore
            var (a, b, _) = _edges[e];
            var up = new List<(int, int)>();
            var down = new List<(int, int)>();
            int x = b, y = a;
            while (x != y)
            {
                if (depth[x] >= depth[y])
                {
                    var pe = parentEdge[x];
                    up.Add((pe, _edges[pe].A == x ? +1 : -1)); // de x para o pai
                    x = Other(pe, x);
                }
                else
                {
                    var pe = parentEdge[y];
                    down.Add((pe, _edges[pe].B == y ? +1 : -1)); // do pai para y, percorrido no fim
                    y = Other(pe, y);
                }
            }
            down.Reverse();
            path.AddRange(up);
            path.AddRange(down);
            cycles.Add(path.ToArray());
        }

        var m = cycles.Count;
        var flex = new double[m, m];
        var twiceArea = new double[m];
        var onCycle = new bool[_edges.Count];
        for (var k = 0; k < m; k++)
        {
            foreach (var (e, s) in cycles[k])
            {
                onCycle[e] = true;
                var (a, b, _) = _edges[e];
                var (p, q) = s > 0 ? (a, b) : (b, a);
                twiceArea[k] += _nodes[p].X * _nodes[q].Y - _nodes[q].X * _nodes[p].Y;
            }
            for (var l = 0; l < m; l++)
                foreach (var (e, s) in cycles[k])
                    foreach (var (f, r) in cycles[l])
                        if (e == f) flex[k, l] += s * r * Compliance(e);
        }

        // Torção: F·q = 2A por unidade de G·θ; J = 2 Σ q·A. Trechos fora das células entram como abertos.
        var q0 = m > 0 ? SolveLinear(flex, twiceArea) : [];
        var j = 0.0;
        for (var k = 0; k < m; k++) j += q0[k] * twiceArea[k];
        for (var e = 0; e < _edges.Count; e++)
            if (!onCycle[e]) j += Length(_edges[e].A, _edges[e].B) * Math.Pow(_edges[e].T, 3) / 3;
        var cellFlow = new double[_edges.Count];
        for (var k = 0; k < m; k++)
            foreach (var (e, s) in cycles[k])
                cellFlow[e] += s * q0[k];
        double openThickness = 0, cellShear = 0;
        for (var e = 0; e < _edges.Count; e++)
            if (onCycle[e]) cellShear = Math.Max(cellShear, Math.Abs(cellFlow[e]) / _edges[e].T);
            else openThickness = Math.Max(openThickness, _edges[e].T);

        // Centro de cisalhamento pelo fluxo de cisalhamento de duas forças unitárias.
        var det = ixx * iyy - ixy * ixy;
        (double X, double Y) Resultant(double vx, double vy, out double moment, out double energy)
        {
            // σ' = a·x + b·y com ∫σ'·x dA = Vx e ∫σ'·y dA = Vy.
            var aa = (ixx * vx - ixy * vy) / det;
            var bb = (iyy * vy - ixy * vx) / det;
            double F(int node) => aa * (_nodes[node].X - cx) + bb * (_nodes[node].Y - cy);

            // Fluxo aberto em cada trecho, no sentido A → B: valor em A e integral ao longo do trecho.
            var qStart = new double[_edges.Count];
            var qInt = new double[_edges.Count];
            var arriving = new double[n]; // soma dos fluxos que saem do nó para os filhos
            void Segment(int e, double qAtEnd, bool endIsB)
            {
                var (a, b, t) = _edges[e];
                var l = Length(a, b);
                double fa = F(a), fb = F(b);
                // dq/ds = −t·f no sentido A → B.
                var qa = endIsB ? qAtEnd + t * l * (fa + fb) / 2 : qAtEnd;
                qStart[e] = qa;
                qInt[e] = qa * l - t * l * l * (2 * fa + fb) / 6;
            }

            // Trechos fora da árvore: cortados na ponta B, ficam livres lá.
            for (var e = 0; e < _edges.Count; e++)
                if (!inTree[e])
                {
                    Segment(e, 0, endIsB: true);
                    arriving[_edges[e].A] += qStart[e];
                }

            for (var k = order.Count - 1; k > 0; k--)
            {
                var v = order[k];
                var e = parentEdge[v];
                var vIsB = _edges[e].B == v;
                // No nó v, o que chega pelo trecho do pai sai pelos filhos.
                if (vIsB) Segment(e, arriving[v], endIsB: true);
                else
                {
                    // Sentido A → B sai de v: q em A (= v) é o oposto do que chega a v.
                    var (a, b, t) = _edges[e];
                    var l = Length(a, b);
                    double fa = F(a), fb = F(b);
                    var qa = -arriving[v];
                    qStart[e] = qa;
                    qInt[e] = qa * l - t * l * l * (2 * fa + fb) / 6;
                    arriving[Other(e, v)] += -(qa - t * l * (fa + fb) / 2);
                    continue;
                }
                arriving[Other(e, v)] += qStart[e];
            }

            // Compatibilidade das células: sem giro, ∮ q/t ds = 0 em cada uma.
            var shift = new double[_edges.Count];
            if (m > 0)
            {
                var rhs = new double[m];
                for (var k = 0; k < m; k++)
                    foreach (var (e, s) in cycles[k])
                        rhs[k] -= s * qInt[e] / Thickness(e);
                var corr = SolveLinear(flex, rhs);
                for (var k = 0; k < m; k++)
                    foreach (var (e, s) in cycles[k])
                    {
                        qInt[e] += s * corr[k] * Length(_edges[e].A, _edges[e].B);
                        shift[e] += s * corr[k];
                    }
            }

            // Energia ∫ q²/t ds: q é do 2º grau no trecho; Gauss de 3 pontos integra q² exatamente.
            energy = 0;
            ReadOnlySpan<double> gx = [-Math.Sqrt(0.6), 0, Math.Sqrt(0.6)];
            ReadOnlySpan<double> gw = [5.0 / 9, 8.0 / 9, 5.0 / 9];
            for (var e = 0; e < _edges.Count; e++)
            {
                var (a, b, t) = _edges[e];
                if (!(t > 0)) continue;
                var l = Length(a, b);
                double fa = F(a), fb = F(b);
                for (var i = 0; i < 3; i++)
                {
                    var s = l * (1 + gx[i]) / 2;
                    var q = qStart[e] + shift[e] - t * (fa * s + (fb - fa) * s * s / (2 * l));
                    energy += gw[i] * l / 2 * q * q / t;
                }
            }

            double fx = 0, fy = 0;
            moment = 0;
            for (var e = 0; e < _edges.Count; e++)
            {
                var (a, b, _) = _edges[e];
                var l = Length(a, b);
                if (!(l > 0)) continue;
                double dx = (_nodes[b].X - _nodes[a].X) / l, dy = (_nodes[b].Y - _nodes[a].Y) / l;
                fx += qInt[e] * dx;
                fy += qInt[e] * dy;
                moment += qInt[e] * (_nodes[a].X * dy - _nodes[a].Y * dx);
            }
            return (fx, fy);
        }

        var (_, fyY) = Resultant(0, 1, out var momentY, out var energyY);
        var (fxX, _) = Resultant(1, 0, out var momentX, out var energyX);
        var sc = (X: momentY / fyY, Y: -momentX / fxX);

        // Empenamento (só seções abertas): área setorial com polo no centro de cisalhamento, normalizada.
        double cw = 0, ordinate = 0;
        if (m == 0)
        {
            var w = new double[n];
            foreach (var v in order.Skip(1))
            {
                var e = parentEdge[v];
                var u = Other(e, v);
                w[v] = w[u] + (_nodes[u].X - sc.X) * (_nodes[v].Y - sc.Y) - (_nodes[v].X - sc.X) * (_nodes[u].Y - sc.Y);
            }
            double mean = 0;
            foreach (var (a, b, t) in _edges) mean += t * Length(a, b) * (w[a] + w[b]) / 2;
            mean /= area;
            ordinate = w.Max(x => Math.Abs(x - mean));
            foreach (var (a, b, t) in _edges)
            {
                double wa = w[a] - mean, wb = w[b] - mean;
                cw += t * Length(a, b) / 3 * (wa * wa + wa * wb + wb * wb);
            }
        }

        return new Result(j, area, sc, cw, m, fxX * fxX / energyX, fyY * fyY / energyY, openThickness, cellShear, ordinate);
    }

    private int Other(int e, int node) => _edges[e].A == node ? _edges[e].B : _edges[e].A;

    private double Length(int a, int b) => double.Hypot(_nodes[b].X - _nodes[a].X, _nodes[b].Y - _nodes[a].Y);

    private double Thickness(int e) => _edges[e].T > 0
        ? _edges[e].T
        : throw new ArgumentException("Ligação rígida dentro de uma célula fechada.");

    private double Compliance(int e) => Length(_edges[e].A, _edges[e].B) / Thickness(e);

    private static double[] SolveLinear(double[,] a, double[] b)
    {
        var n = b.Length;
        var m = (double[,])a.Clone();
        var x = (double[])b.Clone();
        for (var c = 0; c < n; c++)
        {
            var p = c;
            for (var r = c + 1; r < n; r++)
                if (Math.Abs(m[r, c]) > Math.Abs(m[p, c])) p = r;
            if (p != c)
            {
                for (var k = 0; k < n; k++) (m[c, k], m[p, k]) = (m[p, k], m[c, k]);
                (x[c], x[p]) = (x[p], x[c]);
            }
            for (var r = c + 1; r < n; r++)
            {
                var f = m[r, c] / m[c, c];
                for (var k = c; k < n; k++) m[r, k] -= f * m[c, k];
                x[r] -= f * x[c];
            }
        }
        for (var r = n - 1; r >= 0; r--)
        {
            for (var k = r + 1; k < n; k++) x[r] -= m[r, k] * x[k];
            x[r] /= m[r, r];
        }
        return x;
    }
}
