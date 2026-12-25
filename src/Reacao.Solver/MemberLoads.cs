namespace Reacao.Solver;

/// <summary>
/// Cargas de uma barra já decompostas no sistema local. Toda carga distribuída é guardada como trecho com
/// variação linear (a uniforme é o caso particular); forças e momentos têm o mesmo tratamento.
/// </summary>
internal sealed class LocalLoadSet
{
    private readonly List<(double A, double B, double[] V1, double[] V2, bool IsMoment)> _distributed = new();
    private readonly List<(double A, double[] V, bool IsMoment)> _points = new();

    /// <summary>Variação de comprimento da barra livre (temperatura uniforme, falta de ajuste).</summary>
    public double Elongation { get; set; }

    /// <summary>Curvatura livre v″ no plano x–y, por gradiente de temperatura ao longo de y (−α·gy).</summary>
    public double FreeCurvatureXY { get; set; }

    /// <summary>Curvatura livre w″ no plano x–z, por gradiente de temperatura ao longo de z (−α·gz).</summary>
    public double FreeCurvatureXZ { get; set; }

    /// <summary>
    /// Variação da deformação livre de uma ponta à outra (α·(T₁ − T₀), temperatura que varia no eixo). A média já
    /// está em <see cref="Elongation"/>; a deformação livre é Elongation/L + FreeStrainVariation·(x/L − 1/2).
    /// </summary>
    public double FreeStrainVariation { get; set; }

    public bool IsEmpty =>
        _distributed.Count == 0 && _points.Count == 0 &&
        Elongation == 0 && FreeCurvatureXY == 0 && FreeCurvatureXZ == 0 && FreeStrainVariation == 0;

    public void AddDistributed(double a, double b, double[] v1, double[] v2, bool isMoment)
    {
        _distributed.Add((a, b, v1, v2, isMoment));
        _summed = null;
    }

    public void AddPoint(double a, double[] v, bool isMoment) => _points.Add((a, v, isMoment));

    /// <summary>
    /// Cargas do trecho [a, b] da barra, com as posições medidas a partir de a. As deformações impostas
    /// (temperatura, falta de ajuste) são repartidas em proporção ao comprimento.
    /// </summary>
    public LocalLoadSet Slice(double a, double b, double totalLength, bool includeEnd)
    {
        var s = new LocalLoadSet
        {
            // Integral da deformação livre linear no trecho: média vezes comprimento, mais a parte que varia.
            Elongation = (Elongation + FreeStrainVariation * ((a + b) / 2 - totalLength / 2)) * (b - a) / totalLength,
            FreeStrainVariation = FreeStrainVariation * (b - a) / totalLength,
            FreeCurvatureXY = FreeCurvatureXY,
            FreeCurvatureXZ = FreeCurvatureXZ,
        };

        foreach (var (da, db, v1, v2, isMoment) in _distributed)
        {
            var lo = Math.Max(a, da);
            var hi = Math.Min(b, db);
            if (hi - lo <= 1e-14 * totalLength)
            {
                continue;
            }

            double[] At(double x)
            {
                var t = (x - da) / (db - da);
                return new[] { v1[0] + (v2[0] - v1[0]) * t, v1[1] + (v2[1] - v1[1]) * t, v1[2] + (v2[2] - v1[2]) * t };
            }

            s.AddDistributed(lo - a, hi - a, At(lo), At(hi), isMoment);
        }

        foreach (var (pa, v, isMoment) in _points)
        {
            if (pa >= a && (pa < b || (includeEnd && pa <= b)))
            {
                s.AddPoint(pa - a, v, isMoment);
            }
        }

        return s;
    }

    /// <summary>Cópia das cargas (sem as deformações impostas), para somar a reação da base elástica.</summary>
    public LocalLoadSet CopyLoads()
    {
        var s = new LocalLoadSet();
        s._distributed.AddRange(_distributed);
        s._points.AddRange(_points);
        return s;
    }

    /// <summary>Posições em que o carregamento muda (inícios e fins de trecho, cargas concentradas).</summary>
    public IEnumerable<double> Breakpoints =>
        _distributed.SelectMany(d => new[] { d.A, d.B }).Concat(_points.Select(p => p.A));

    /// <summary>
    /// Resultante das cargas aplicadas entre a extremidade inicial e a seção em <paramref name="x"/>:
    /// [Fx, Fy, Fz, Mx, My, Mz] em eixos locais, com os momentos tomados em relação ao ponto da seção.
    /// Cargas concentradas exatamente em x só entram quando <paramref name="inclusive"/> é verdadeiro.
    /// </summary>
    public double[] Before(double x, bool inclusive = false)
    {
        var r = new double[6];
        Before(x, r, inclusive);
        return r;
    }

    /// <summary>A mesma resultante, somada em <paramref name="r"/> (zerado por quem chama), sem alocar a cada seção.</summary>
    public void Before(double x, double[] r, bool inclusive = false)
    {
        if (_distributed.Count > SummedFrom)
        {
            (_summed ??= Summed.Of(_distributed)).Add(x, r);
            AddPoints(x, inclusive, r);
            return;
        }

        foreach (var (a, b, v1, v2, isMoment) in _distributed)
        {
            if (x <= a)
            {
                continue;
            }

            var d = Math.Min(b, x) - a;   // comprimento carregado até a seção
            var arm = x - a;              // distância do início do trecho até a seção
            for (var i = 0; i < 3; i++)
            {
                var k = (v2[i] - v1[i]) / (b - a);
                var sum = v1[i] * d + k * d * d / 2;                                        // ∫ q ds
                var first = v1[i] * (arm * d - d * d / 2) + k * (arm * d * d / 2 - d * d * d / 3); // ∫ (x − s)·q ds
                if (isMoment)
                {
                    r[3 + i] += sum;
                    continue;
                }

                r[i] += sum;
                // Momento em relação à seção: (s − x, 0, 0) × q = (0, (x − s)·qz, −(x − s)·qy)
                if (i == 2)
                {
                    r[4] += first;
                }
                else if (i == 1)
                {
                    r[5] -= first;
                }
            }
        }

        AddPoints(x, inclusive, r);
    }

    private void AddPoints(double x, bool inclusive, double[] r)
    {
        foreach (var (a, v, isMoment) in _points)
        {
            if (a > x || (a == x && !inclusive))
            {
                continue;
            }

            if (isMoment)
            {
                r[3] += v[0];
                r[4] += v[1];
                r[5] += v[2];
                continue;
            }

            r[0] += v[0];
            r[1] += v[1];
            r[2] += v[2];
            r[4] += (x - a) * v[2];
            r[5] -= (x - a) * v[1];
        }
    }

    // Acima disto as cargas distribuídas são somadas uma vez por trecho entre cortes: o vento repartido pelos panos
    // chega a centenas de pedaços por barra e cada esforço numa seção percorria todos eles.
    private const int SummedFrom = 8;

    private Summed? _summed;

    /// <summary>
    /// As cargas distribuídas somadas em cada trecho entre cortes, q(s) = c₀ + c₁·s (s a partir do início da barra), com
    /// as integrais acumuladas F = ∫q ds e G = ∫s·q ds até cada corte: a resultante até x sai de F(x) e o momento em
    /// relação à seção de x·F(x) − G(x), sem percorrer as cargas.
    /// </summary>
    private sealed class Summed
    {
        private readonly double[] _cuts;
        private readonly double[] _c0;
        private readonly double[] _c1;
        private readonly double[] _f;
        private readonly double[] _g;

        private Summed(double[] cuts, double[] c0, double[] c1, double[] f, double[] g) => (_cuts, _c0, _c1, _f, _g) = (cuts, c0, c1, f, g);

        // Componentes 0–2: forças; 3–5: momentos distribuídos (só a resultante). Seis valores por trecho ou corte, em sequência.
        public static Summed Of(List<(double A, double B, double[] V1, double[] V2, bool IsMoment)> loads)
        {
            var cuts = loads.SelectMany(l => new[] { l.A, l.B }).Distinct().Order().ToArray();
            var n = cuts.Length - 1;
            var c0 = new double[6 * n];
            var c1 = new double[6 * n];
            foreach (var (a, b, v1, v2, isMoment) in loads)
            {
                if (!(b > a))
                    continue;
                var off = isMoment ? 3 : 0;
                for (var j = Array.BinarySearch(cuts, a); j < n && cuts[j] < b; j++)
                {
                    for (var i = 0; i < 3; i++)
                    {
                        var k = (v2[i] - v1[i]) / (b - a);
                        c0[6 * j + off + i] += v1[i] - k * a;
                        c1[6 * j + off + i] += k;
                    }
                }
            }

            var f = new double[6 * (n + 1)];
            var g = new double[6 * (n + 1)];
            for (var j = 0; j < n; j++)
            {
                var (s0, s1) = (cuts[j], cuts[j + 1]);
                for (var i = 0; i < 6; i++)
                {
                    var at = 6 * j + i;
                    f[at + 6] = f[at] + c0[at] * (s1 - s0) + c1[at] * (s1 * s1 - s0 * s0) / 2;
                    g[at + 6] = g[at] + c0[at] * (s1 * s1 - s0 * s0) / 2 + c1[at] * (s1 * s1 * s1 - s0 * s0 * s0) / 3;
                }
            }

            return new Summed(cuts, c0, c1, f, g);
        }

        public void Add(double x, double[] r)
        {
            if (_cuts.Length < 2 || x <= _cuts[0])
                return;
            var n = _cuts.Length - 1;
            var j = Array.BinarySearch(_cuts, x);
            j = j >= 0 ? Math.Min(j, n) : ~j - 1;
            var s0 = _cuts[Math.Min(j, n)];
            var end = Math.Min(x, _cuts[n]);
            Span<double> F = stackalloc double[6];
            Span<double> G = stackalloc double[6];
            for (var i = 0; i < 6; i++)
            {
                (F[i], G[i]) = (_f[6 * j + i], _g[6 * j + i]);
                if (j < n && end > s0)
                {
                    F[i] += _c0[6 * j + i] * (end - s0) + _c1[6 * j + i] * (end * end - s0 * s0) / 2;
                    G[i] += _c0[6 * j + i] * (end * end - s0 * s0) / 2 + _c1[6 * j + i] * (end * end * end - s0 * s0 * s0) / 3;
                }
            }

            for (var i = 0; i < 3; i++)
            {
                r[i] += F[i];
                r[3 + i] += F[3 + i];
            }

            // ∫(x − s)·q ds = x·F − G; momento em relação à seção: (0, (x − s)·qz, −(x − s)·qy).
            r[4] += x * F[2] - G[2];
            r[5] -= x * F[1] - G[1];
        }
    }
}
