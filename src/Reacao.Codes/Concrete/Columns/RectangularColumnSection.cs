using System.Numerics;

namespace Reacao.Codes.Concrete.Columns;

/// <summary>Barra longitudinal na seção: posição a partir do centro, m, e área, m².</summary>
public sealed record ReinforcingBar(double X, double Y, double Area);

/// <summary>
/// Seção retangular (ou circular, por <see cref="Circular"/>) de concreto armado no ELU sob flexão composta normal e oblíqua pela ABNT NBR 6118:2023 (17.2.2):
/// seções planas, concreto no diagrama parábola-retângulo (8.2.10.1) integrado por fibras, aço elastoplástico com
/// Es = 210 GPa e fyd (8.3.6), deformações-limite pelos domínios (εcu no concreto, 10 ‰ na barra mais tracionada e εc2 no
/// ponto a (1 − εc2/εcu)·h da borda no domínio 5). Eixos: X na largura b, Y na altura h, origem no centro.
/// Compressão positiva; Mx = Σσ·A·y (positivo comprime a face +Y) e My = Σσ·A·x (positivo comprime a face +X).
/// Unidades kN e m. shortcut: não desconta o concreto no lugar das barras (erro desprezível nas taxas usuais).
/// </summary>
public sealed class RectangularColumnSection
{
    private const double Es = 210e6;
    private const double SteelLimit = 0.010;
    // Fibras do concreto, uma lista por grandeza: a integração soma várias por vez.
    private readonly double[] _x, _y, _a;
    // As fibras de mesma altura somadas em faixas: a flexão em Mx só vê y (40 a 60 faixas em vez de até 3.600 fibras).
    private readonly double[] _rowY, _rowA;
    private readonly IReadOnlyList<ReinforcingBar> _bars;
    private readonly ConcreteDesignParameters _concrete;
    private readonly double _b, _h, _fyd;
    private readonly bool _circle;
    // Seção composta: os vértices dos retângulos; nulo no retângulo e no círculo.
    private readonly (double X, double Y)[]? _corners;

    /// <param name="fibers">Divisões da seção em cada direção para integrar o concreto.</param>
    public RectangularColumnSection(double b, double h, IReadOnlyList<ReinforcingBar> bars, ConcreteDesignParameters concrete,
        double fyk = 500_000, DesignSituation situation = DesignSituation.Normal, int fibers = 40)
        : this(b, h, false, bars, concrete, fyk, situation, fibers)
    {
    }

    private RectangularColumnSection(double b, double h, bool circle, IReadOnlyList<ReinforcingBar> bars, ConcreteDesignParameters concrete,
        double fyk, DesignSituation situation, int fibers)
    {
        if (!(b > 0 && h > 0)) throw new ArgumentException("Exige b e h maiores que zero.");
        bool Inside(ReinforcingBar r) => circle ? Math.Sqrt(r.X * r.X + r.Y * r.Y) < b / 2 : Math.Abs(r.X) < b / 2 && Math.Abs(r.Y) < h / 2;
        if (bars.Count == 0 || bars.Any(r => !(r.Area > 0 && Inside(r))))
            throw new ArgumentException("Exige ao menos uma barra, com área positiva e dentro da seção.", nameof(bars));
        (_b, _h, _circle, _bars, _concrete) = (b, h, circle, bars, concrete);
        _fyd = Nbr6118.Fyd(fyk, situation);
        var (dx, dy) = (b / fibers, h / fibers);
        var list = new List<(double, double, double)>(fibers * fibers);
        for (var i = 0; i < fibers; i++)
            for (var j = 0; j < fibers; j++)
            {
                var (x, y) = (-b / 2 + (i + 0.5) * dx, -h / 2 + (j + 0.5) * dy);
                if (!circle || x * x + y * y <= b * b / 4)
                    list.Add((x, y, dx * dy));
            }

        // Círculo: as fibras quadradas dentro do contorno, reescaladas para a área exata πD²/4.
        var scale = circle ? Math.PI * b * b / 4 / list.Sum(f => f.Item3) : 1;
        (_x, _y, _a) = ([.. list.Select(f => f.Item1)], [.. list.Select(f => f.Item2)], [.. list.Select(f => f.Item3 * scale)]);
        var rows = list.GroupBy(f => f.Item2).Select(g => (Y: g.Key, A: g.Sum(f => f.Item3) * scale)).ToArray();
        (_rowY, _rowA) = ([.. rows.Select(r => r.Y)], [.. rows.Select(r => r.A)]);
    }

    /// <summary>Seção circular de diâmetro <paramref name="diameter"/>, com as mesmas hipóteses da retangular.</summary>
    public static RectangularColumnSection Circular(double diameter, IReadOnlyList<ReinforcingBar> bars, ConcreteDesignParameters concrete,
        double fyk = 500_000, DesignSituation situation = DesignSituation.Normal, int fibers = 60) =>
        new(diameter, diameter, true, bars, concrete, fyk, situation, fibers);

    /// <summary>
    /// Seção composta de retângulos que não se sobrepõem (L, T, U), com a origem dos eixos de quem chama (o centroide). Os
    /// momentos levam sinal: a seção não é simétrica. Fibras de até 2 cm.
    /// </summary>
    public static RectangularColumnSection Composite(IReadOnlyList<(double X0, double X1, double Y0, double Y1)> rectangles, IReadOnlyList<ReinforcingBar> bars,
        ConcreteDesignParameters concrete, double fyk = 500_000, DesignSituation situation = DesignSituation.Normal) => new(rectangles, bars, concrete, fyk, situation);

    private RectangularColumnSection(IReadOnlyList<(double X0, double X1, double Y0, double Y1)> rectangles, IReadOnlyList<ReinforcingBar> bars,
        ConcreteDesignParameters concrete, double fyk, DesignSituation situation)
    {
        if (rectangles.Count == 0 || rectangles.Any(r => !(r.X1 > r.X0 && r.Y1 > r.Y0)))
            throw new ArgumentException("Exige retângulos com lados positivos.", nameof(rectangles));
        if (bars.Count == 0 || bars.Any(r => !(r.Area > 0 && rectangles.Any(q => r.X > q.X0 && r.X < q.X1 && r.Y > q.Y0 && r.Y < q.Y1))))
            throw new ArgumentException("Exige ao menos uma barra, com área positiva e dentro da seção.", nameof(bars));
        (_b, _h, _bars, _concrete) = (rectangles.Max(r => r.X1) - rectangles.Min(r => r.X0), rectangles.Max(r => r.Y1) - rectangles.Min(r => r.Y0), bars, concrete);
        _fyd = Nbr6118.Fyd(fyk, situation);
        _corners = [.. rectangles.SelectMany(r => new[] { (r.X0, r.Y0), (r.X1, r.Y0), (r.X1, r.Y1), (r.X0, r.Y1) })];
        var list = new List<(double X, double Y, double A)>();
        foreach (var r in rectangles)
        {
            var (nx, ny) = ((int)Math.Ceiling((r.X1 - r.X0) / 0.02 - 1e-9), (int)Math.Ceiling((r.Y1 - r.Y0) / 0.02 - 1e-9));
            var (dx, dy) = ((r.X1 - r.X0) / nx, (r.Y1 - r.Y0) / ny);
            for (var i = 0; i < nx; i++)
                for (var j = 0; j < ny; j++)
                    list.Add((r.X0 + (i + 0.5) * dx, r.Y0 + (j + 0.5) * dy, dx * dy));
        }

        (_x, _y, _a) = ([.. list.Select(f => f.X)], [.. list.Select(f => f.Y)], [.. list.Select(f => f.A)]);
        (_rowY, _rowA) = (_y, _a);
    }

    /// <summary>Esforços resistentes com a face comprimida na direção θ (rad, a partir de +X) e linha neutra a x da borda.</summary>
    public (double N, double Mx, double My) Resultant(double theta, double x)
    {
        var (ux, uy) = (Math.Cos(theta), Math.Sin(theta));
        // t do ponto mais comprimido (quina, ou a borda no círculo) e altura da seção nessa direção.
        var top = _circle ? _b / 2 : Math.Abs(ux) * _b / 2 + Math.Abs(uy) * _h / 2;
        var depth = 2 * top;
        if (_corners is not null)
        {
            top = _corners.Max(c => c.X * ux + c.Y * uy);
            depth = top - _corners.Min(c => c.X * ux + c.Y * uy);
        }

        var d = top - _bars.Min(r => r.X * ux + r.Y * uy);
        var (ecu, ec2) = (_concrete.EpsCu, _concrete.EpsC2);
        var k = ecu / x;
        if (d > x) k = Math.Min(k, SteelLimit / (d - x));
        if (x > depth) k = Math.Min(k, ec2 / (x - (1 - ec2 / ecu) * depth));
        var t0 = top - x;

        double n = 0, mx = 0, my = 0;
        var i = 0;
        // Até C50 a parábola tem expoente 2: a mesma conta de ConcreteDesignParameters.Stress, em blocos. É onde a
        // verificação dos pilares passa quase todo o tempo.
        if (_concrete.FckMPa <= 50 && Vector.IsHardwareAccelerated)
        {
            var peak = _concrete.Stress(ec2);
            Vector<double> sn = default, sx = default, sy = default;
            for (; i + Vector<double>.Count <= _a.Length; i += Vector<double>.Count)
            {
                var (fx, fy) = (new Vector<double>(_x, i), new Vector<double>(_y, i));
                var r = Vector<double>.One - Vector.Min(Vector.Max(k * (fx * ux + fy * uy - new Vector<double>(t0)), Vector<double>.Zero) / ec2, Vector<double>.One);
                var f = (Vector<double>.One - r * r) * new Vector<double>(_a, i);
                (sn, sx, sy) = (sn + f, sx + f * fy, sy + f * fx);
            }

            (n, mx, my) = (peak * Vector.Sum(sn), peak * Vector.Sum(sx), peak * Vector.Sum(sy));
        }

        for (; i < _a.Length; i++)
        {
            var strain = k * (_x[i] * ux + _y[i] * uy - t0);
            if (strain <= 0) continue;
            var f = _concrete.Stress(Math.Min(strain, ecu)) * _a[i];
            (n, mx, my) = (n + f, mx + f * _y[i], my + f * _x[i]);
        }

        foreach (var r in _bars)
        {
            var f = Math.Clamp(Es * k * (r.X * ux + r.Y * uy - t0), -_fyd, _fyd) * r.Area;
            (n, mx, my) = (n + f, mx + f * r.Y, my + f * r.X);
        }

        return (n, mx, my);
    }

    /// <summary>
    /// Momento Mx (flexão no plano YZ, face +Y comprimida) para a normal <paramref name="n"/> e a curvatura
    /// <paramref name="curvature"/> (1/m), com o pico do concreto em <paramref name="peakOverFcd"/>·fcd e o aço em fyd:
    /// a relação momento-curvatura de 15.3.1, com 1,10 nas deformações. Null se a borda passa de εcu antes de
    /// equilibrar a normal.
    /// </summary>
    public double? MomentAtCurvature(double n, double curvature, double peakOverFcd = 1.10)
    {
        var (ecu, scale) = (_concrete.EpsCu, peakOverFcd / (0.85 * _concrete.EtaC));
        (double N, double M) At(double e0)
        {
            double sn = 0, sm = 0;
            var i = 0;
            if (_concrete.FckMPa <= 50 && Vector.IsHardwareAccelerated) // como em Resultant
            {
                var (ec2, peak) = (_concrete.EpsC2, scale * _concrete.Stress(_concrete.EpsC2));
                Vector<double> vn = default, vm = default;
                for (; i + Vector<double>.Count <= _rowA.Length; i += Vector<double>.Count)
                {
                    var y = new Vector<double>(_rowY, i);
                    var q = Vector<double>.One - Vector.Min(Vector.Max(new Vector<double>(e0) + curvature * y, Vector<double>.Zero) / ec2, Vector<double>.One);
                    var f = (Vector<double>.One - q * q) * new Vector<double>(_rowA, i);
                    (vn, vm) = (vn + f, vm + f * y);
                }

                (sn, sm) = (peak * Vector.Sum(vn), peak * Vector.Sum(vm));
            }

            for (; i < _rowA.Length; i++)
            {
                var f = scale * _concrete.Stress(Math.Min(e0 + curvature * _rowY[i], ecu)) * _rowA[i];
                (sn, sm) = (sn + f, sm + f * _rowY[i]);
            }

            foreach (var r in _bars)
            {
                var f = Math.Clamp(Es * (e0 + curvature * r.Y), -_fyd, _fyd) * r.Area;
                (sn, sm) = (sn + f, sm + f * r.Y);
            }

            return (sn, sm);
        }

        var (lo, hi) = (-0.05, ecu - curvature * _h / 2);
        if (hi <= lo || At(hi).N - n is not (>= 0 and var above) || At(lo).N - n is not (<= 0 and var below)) return null;
        // 1e-11 de deformação já não muda o momento.
        return At(Root(e => At(e).N - n, lo, below, hi, above, 1e-11)).M;
    }

    /// <summary>
    /// Tração na barra mais tracionada sob os esforços dados, como fração de fyd (0 = todas comprimidas; 1 = escoou ou a seção
    /// não equilibra): seções planas e as leis de 17.2.2, com a rigidez secante de cada fibra repetida até a deformação parar.
    /// </summary>
    public double SteelTension(double n, double mx, double my)
    {
        // Seção inteira comprimida, sem fissura: nem precisa iterar.
        var (ix, iy) = _circle ? (Math.PI * Math.Pow(_b, 4) / 64, Math.PI * Math.Pow(_b, 4) / 64) : (_b * _h * _h * _h / 12, _h * _b * _b * _b / 12);
        var edge = _circle ? Math.Sqrt(mx * mx + my * my) * _b / 2 / ix : Math.Abs(mx) * _h / 2 / ix + Math.Abs(my) * _b / 2 / iy;
        if (_corners is null && n / (_circle ? Math.PI * _b * _b / 4 : _b * _h) >= edge)
            return 0;
        double e0 = 0, kx = 0, ky = 0;
        var e1 = _concrete.Stress(1e-6) / 1e-6; // tangente na origem
        for (var step = 0; step < 200; step++)
        {
            double a = 0, ax = 0, ay = 0, axx = 0, ayy = 0, axy = 0;
            void Add(double k, double x, double y) => (a, ax, ay, axx, ayy, axy) = (a + k, ax + k * x, ay + k * y, axx + k * x * x, ayy + k * y * y, axy + k * x * y);
            var i = 0;
            if (_concrete.FckMPa <= 50 && Vector.IsHardwareAccelerated) // como em Resultant
            {
                var (ec2, peak) = (_concrete.EpsC2, _concrete.Stress(_concrete.EpsC2));
                Vector<double> v = default, vx = default, vy = default, vxx = default, vyy = default, vxy = default;
                for (; i + Vector<double>.Count <= _a.Length; i += Vector<double>.Count)
                {
                    var (x, y, k) = (new Vector<double>(_x, i), new Vector<double>(_y, i), new Vector<double>(e1));
                    if (step > 0)
                    {
                        var strain = new Vector<double>(e0) + kx * y + ky * x;
                        var r = Vector<double>.One - Vector.Min(strain / ec2, Vector<double>.One);
                        var secant = Vector.ConditionalSelect(Vector.LessThan(strain, new Vector<double>(1e-6)), k, peak * (Vector<double>.One - r * r) / strain);
                        k = Vector.ConditionalSelect(Vector.GreaterThan(strain, Vector<double>.Zero), secant, Vector<double>.Zero);
                    }

                    k *= new Vector<double>(_a, i);
                    var (sx, sy) = (k * x, k * y);
                    (v, vx, vy, vxx, vyy, vxy) = (v + k, vx + sx, vy + sy, vxx + sx * x, vyy + sy * y, vxy + sx * y);
                }

                (a, ax, ay, axx, ayy, axy) = (Vector.Sum(v), Vector.Sum(vx), Vector.Sum(vy), Vector.Sum(vxx), Vector.Sum(vyy), Vector.Sum(vxy));
            }

            for (; i < _a.Length; i++)
            {
                var strain = e0 + kx * _y[i] + ky * _x[i];
                if (step == 0 || strain > 0)
                    Add((step == 0 || strain < 1e-6 ? e1 : _concrete.Stress(Math.Min(strain, _concrete.EpsCu)) / strain) * _a[i], _x[i], _y[i]);
            }

            foreach (var r in _bars)
                Add(Math.Min(Es, _fyd / Math.Max(Math.Abs(e0 + kx * r.Y + ky * r.X), 1e-12)) * r.Area, r.X, r.Y);

            if (Plane(a, ax, ay, axx, ayy, axy, n, mx, my) is not { } next)
                return 1;
            var change = Math.Abs(next.E - e0) + Math.Abs(next.X - kx) * _h + Math.Abs(next.Y - ky) * _b;
            (e0, kx, ky) = next;
            var strainMax = -_bars.Min(r => e0 + kx * r.Y + ky * r.X);
            if (strainMax * Es >= 3 * _fyd)
                return 1;
            if (change < 1e-6)
                return Math.Clamp(strainMax * Es / _fyd, 0, 1);
        }

        return 1;
    }

    // [a ay ax; ay ayy axy; ax axy axx]·(e0, kx, ky) = (n, mx, my): a deformação plana que equilibra os esforços com essas rigidezes.
    private static (double E, double X, double Y)? Plane(double a, double ax, double ay, double axx, double ayy, double axy, double n, double mx, double my)
    {
        var (c1, c2, c3) = (ayy * axx - axy * axy, axy * ax - ay * axx, ay * axy - ayy * ax);
        var det = a * c1 + ay * c2 + ax * c3;
        return !(Math.Abs(det) > 0) ? null : ((c1 * n + c2 * mx + c3 * my) / det,
            (c2 * n + (a * axx - ax * ax) * mx + (ay * ax - a * axy) * my) / det,
            (c3 * n + (ay * ax - a * axy) * mx + (a * ayy - ay * ay) * my) / det);
    }

    /// <summary>
    /// Barra mais tracionada em serviço e a tensão dela no estádio II (17.3.3.2): concreto elástico só na compressão e αe = 15.
    /// kN/m²; zero com todas comprimidas.
    /// </summary>
    public (ReinforcingBar Bar, double Stress) CrackedStress(double n, double mx, double my)
    {
        (double E, double X, double Y) plane = default;
        double Strain(double x, double y) => plane.E + plane.X * y + plane.Y * x;
        // O contorno é recortado na linha neutra e integrado pelos vértices: são milhares de chamadas num prédio. A primeira volta é o estádio I.
        for (var step = 0; step < 100; step++)
        {
            double a = 0, ax = 0, ay = 0, axx = 0, ayy = 0, axy = 0;
            foreach (var outline in _outlines ??= Outlines())
            {
                (double X, double Y)? last = null, start = null;
                void Edge(double x1, double y1)
                {
                    if (last is { } p)
                    {
                        // Green: cada lado soma o triângulo dele com a origem.
                        var w = Es / 15 * (p.X * y1 - x1 * p.Y) / 24;
                        (a, ax, ay) = (a + 12 * w, ax + 4 * w * (p.X + x1), ay + 4 * w * (p.Y + y1));
                        (axx, ayy, axy) = (axx + 2 * w * (p.X * p.X + p.X * x1 + x1 * x1), ayy + 2 * w * (p.Y * p.Y + p.Y * y1 + y1 * y1),
                            axy + w * (p.X * y1 + 2 * p.X * p.Y + 2 * x1 * y1 + x1 * p.Y));
                    }

                    (last, start) = ((x1, y1), start ?? (x1, y1));
                }

                for (var i = 0; i < outline.Length; i++)
                {
                    var (p, q) = (outline[i], outline[(i + 1) % outline.Length]);
                    var (from, to) = step == 0 ? (1, 1) : (Strain(p.X, p.Y), Strain(q.X, q.Y));
                    if (from > 0)
                        Edge(p.X, p.Y);
                    if (from > 0 != to > 0 && from / (from - to) is var t)
                        Edge(p.X + t * (q.X - p.X), p.Y + t * (q.Y - p.Y));
                }

                if (start is { } first)
                    Edge(first.X, first.Y);
            }

            foreach (var r in _bars)
                if (Es * r.Area is var k)
                    (a, ax, ay, axx, ayy, axy) = (a + k, ax + k * r.X, ay + k * r.Y, axx + k * r.X * r.X, ayy + k * r.Y * r.Y, axy + k * r.X * r.Y);
            if (Plane(a, ax, ay, axx, ayy, axy, n, mx, my) is not { } next)
                break;
            var change = Math.Abs(next.E - plane.E) + Math.Abs(next.X - plane.X) * _h + Math.Abs(next.Y - plane.Y) * _b;
            plane = next;
            if (change < 1e-9)
                break;
        }

        var bar = _bars.MinBy(r => Strain(r.X, r.Y))!;
        return (bar, Math.Max(0, -Es * Strain(bar.X, bar.Y)));
    }

    private (double X, double Y)[][]? _outlines;

    // Contornos no sentido anti-horário; o círculo é o polígono de 72 lados de mesma área.
    private (double X, double Y)[][] Outlines() => _corners is not null ? [.. _corners.Chunk(4)]
        : _circle ? [[.. Enumerable.Range(0, 72).Select(i => i * Math.PI / 36).Select(t => (Math.Cos(t), Math.Sin(t)))
            .Select(u => _b / 2 * Math.Sqrt(Math.PI / 36 / Math.Sin(Math.PI / 36)) is var r ? (r * u.Item1, r * u.Item2) : u)]]
        : [[(-_b / 2, -_h / 2), (_b / 2, -_h / 2), (_b / 2, _h / 2), (-_b / 2, _h / 2)]];

    /// <summary>A maior <see cref="SteelTension(double, double, double)"/> dos esforços dados; para na primeira barra que escoa.</summary>
    public double SteelTension(IEnumerable<(double N, double Mx, double My)> forces)
    {
        var most = 0.0;
        foreach (var (n, mx, my) in forces)
            if ((most = Math.Max(most, SteelTension(n, mx, my))) >= 1) break;
        return most;
    }

    /// <summary>
    /// Rigidez secante (EI)sec da reta AB da Figura 15.1 (15.3.1): na curva com 1,10·fcd e N = Nd/γf3, o ponto B tem
    /// M = MRd/γf3, com MRd o resistente de cálculo sob Nd (17.2.2). kN·m². Null se a curva não chega a B.
    /// </summary>
    public double? SecantStiffness(double nd, double gammaF3 = 1.1)
    {
        if (Resistance(nd, Math.PI / 2) is not { } r || r.Mx <= 0) return null;
        var (n, target) = (nd / gammaF3, r.Mx / gammaF3);
        double lo = 0, hi = 2 * _concrete.EpsCu / _h;
        if ((MomentAtCurvature(n, hi) ?? 0) < target)
        {
            // Procura a maior curvatura que ainda equilibra a normal.
            for (var i = 0; i < 60 && MomentAtCurvature(n, hi) is null; i++) hi *= 0.9;
            if ((MomentAtCurvature(n, hi) ?? 0) < target) return null;
        }

        if (!(MomentAtCurvature(n, lo) < target)) return double.PositiveInfinity; // barras tortas: o momento de B já existe sem curvatura
        return target / Root(k => (MomentAtCurvature(n, k) ?? double.PositiveInfinity) - target, lo, MomentAtCurvature(n, lo)!.Value - target, hi, MomentAtCurvature(n, hi)!.Value - target, 1e-12);
    }

    /// <summary>Altura da seção, em Y, m.</summary>
    public double Height => _h;

    /// <summary>Raio de giração na direção da flexão: h/√12 no retângulo, D/4 no círculo.</summary>
    public double Gyration => _circle ? _b / 4 : _h / Math.Sqrt(12);

    /// <summary>Compressão centrada máxima (encurtamento uniforme εc2).</summary>
    public double MaxCompression => Resultant(Math.PI / 2, 1e4 * _h).N;

    /// <summary>Tração máxima, todas as barras em fyd.</summary>
    public double MaxTension => -_fyd * _bars.Sum(r => r.Area);

    /// <summary>
    /// Momentos resistentes (Mx, My) sob a normal <paramref name="nd"/> com a face comprimida na direção θ; null se nd
    /// passa da compressão ou da tração máximas.
    /// </summary>
    public (double Mx, double My)? Resistance(double nd, double theta)
    {
        // u = ln x: x varre 10 ordens de grandeza e N cresce com ele.
        var (lo, hi) = (Math.Log(1e-6 * _h), Math.Log(1e4 * (_b + _h)));
        var (below, above) = (Resultant(theta, Math.Exp(lo)).N - nd, Resultant(theta, Math.Exp(hi)).N - nd);
        if (above < 0 || below > 0) return null;
        var (_, mx, my) = Resultant(theta, Math.Exp(Root(u => Resultant(theta, Math.Exp(u)).N - nd, lo, below, hi, above, 1e-11)));
        return (mx, my);
    }

    /// <summary>
    /// Raiz de f entre <paramref name="lo"/> (f ≤ 0) e <paramref name="hi"/> (f ≥ 0) por Chandrupatla (1997): interpolação quadrática
    /// inversa quando ela é confiável, senão bissecção.
    /// </summary>
    private static double Root(Func<double, double> function, double lo, double below, double hi, double above, double tolerance)
    {
        // A raiz na própria ponta: o sinal de f não a separa do resto.
        if (below == 0) return lo;
        var (x1, f1, x2, f2) = (lo, below, hi, above);
        var t = 0.5;
        while (true)
        {
            var x = x1 + t * (x2 - x1);
            var f = function(x);
            // x1 é sempre o ponto novo, x2 o do outro lado da raiz e x3 o que saiu.
            double x3, f3;
            if (f < 0 == f1 < 0) (x3, f3) = (x1, f1);
            else (x3, f3, x2, f2) = (x2, f2, x1, f1);
            (x1, f1) = (x, f);
            var width = Math.Abs(x2 - x1);
            if (width <= tolerance)
                return Math.Abs(f1) < Math.Abs(f2) ? x1 : x2;

            var (xi, phi) = ((x1 - x2) / (x3 - x2), (f1 - f2) / (f3 - f2));
            t = phi * phi < xi && (1 - phi) * (1 - phi) < 1 - xi
                ? f1 / (f2 - f1) * f3 / (f2 - f3) + (x3 - x1) / (x2 - x1) * f1 / (f3 - f1) * f2 / (f3 - f2)
                : 0.5;
            // Perto da raiz o passo cai logo do outro lado dela, e o intervalo fecha.
            var edge = Math.Min(0.5, tolerance / 2 / width);
            t = Math.Clamp(t, edge, 1 - edge);
        }
    }

    /// <summary>
    /// Sentidos dos momentos a conferir: um só quando as barras são simétricas nas duas direções; os dois de cada momento em
    /// cuja direção elas não são (barra fora do meio da face), porque a seção resiste menos num deles.
    /// </summary>
    public IReadOnlyList<(int X, int Y)> Senses => _senses ??= [.. from x in _bars.All(r => Has(r.X, -r.Y, r.Area)) ? new[] { 1 } : [1, -1]
        from y in _bars.All(r => Has(-r.X, r.Y, r.Area)) ? new[] { 1 } : [1, -1] select (x, y)];

    private IReadOnlyList<(int X, int Y)>? _senses;

    private bool Has(double x, double y, double area) =>
        _bars.Any(r => Math.Abs(r.X - x) < 1e-6 && Math.Abs(r.Y - y) < 1e-6 && Math.Abs(r.Area - area) < 1e-9);

    /// <summary>Momentos dados em módulo, no sentido que mais solicita a seção, e o <see cref="Utilization"/> nele.</summary>
    public (double Mx, double My, double Utilization) Worst(double nd, double mx, double my) =>
        Senses.Select(s => (Mx: s.X * mx, My: s.Y * my)).Select(m => (m.Mx, m.My, Utilization(nd, m.Mx, m.My))).MaxBy(m => m.Item3);

    /// <summary>
    /// Aproveitamento sob (Nd, Mxd, Myd): |Md| dividido pelo momento resistente na mesma direção, lido na envoltória de
    /// <paramref name="directions"/> pontos sob Nd (15.8.3.3.5 e 17.2.2). Sem momento, Nd/NRd. ≤ 1 atende; infinito se
    /// Nd passa da capacidade axial.
    /// </summary>
    public double Utilization(double nd, double mxd, double myd, int directions = 72)
    {
        var m = Math.Sqrt(mxd * mxd + myd * myd);
        if (m < 1e-9)
            return nd >= 0 ? nd / MaxCompression : nd / MaxTension;
        if (EdgeAcross(RingAt(nd), mxd / m, myd / m, directions) is { } edge)
            return m / edge;
        var points = Enumerable.Range(0, directions).Select(i => Vertex(RingAt(nd), i, directions)).OfType<(double Mx, double My)>().ToList();
        if (points.Count < 3) return double.PositiveInfinity;

        // Raio da origem na direção da solicitação cortando a envoltória (convexa).
        var (ex, ey) = (mxd / m, myd / m);
        var reach = 0.0;
        for (var i = 0; i < points.Count; i++)
        {
            var (p, q) = (points[i], points[(i + 1) % points.Count]);
            var (sx, sy) = (q.Mx - p.Mx, q.My - p.My);
            var det = ex * -sy + sx * ey;
            if (Math.Abs(det) < 1e-15) continue;
            var t = (p.Mx * -sy + sx * p.My) / det;
            var s = (ex * p.My - ey * p.Mx) / det;
            if (t > 0 && s >= -1e-9 && s <= 1 + 1e-9) reach = Math.Max(reach, t);
        }

        return reach > 0 ? m / reach : double.PositiveInfinity;
    }

    // Fatias da envoltória em 64 normais fixas, com os vértices guardados: entre duas delas a superfície fica por fora da reta.
    private const int Slices = 64;
    private readonly Ring?[] _slices = new Ring?[Slices + 1];
    private double[]? _range; // tração máxima e passo entre as fatias

    /// <summary>
    /// A solicitação com certeza aproveita a seção menos que <paramref name="utilization"/>: entre milhares de combinações, só as
    /// que podem ser a pior pagam a conta inteira. A resistência interpolada entre duas normais vizinhas fica por dentro da
    /// superfície (convexa), e ainda se desconta 2 %. Falso quando não dá para garantir.
    /// </summary>
    public bool Below(double nd, double mxd, double myd, double utilization)
    {
        var m = Math.Sqrt(mxd * mxd + myd * myd);
        if (m < 1e-9 || !(utilization > 0)) return false;
        _range ??= [MaxTension, (MaxCompression - MaxTension) / Slices];
        var (low, step) = (_range[0], _range[1]);
        var at = (nd - low) / step;
        // Perto da tração e da compressão máximas a envoltória fecha: vale a conta inteira.
        if (!(at >= 1 && at < Slices - 1)) return false;
        double? Reach(int i) => EdgeAcross(_slices[i] ??= new Ring(low + i * step, new Corner?[72]), mxd / m, myd / m, 72);
        // Primeiro entre fatias espaçadas, que servem a muitas combinações e bastam para as folgadas; depois entre as vizinhas.
        bool Inside(int wide) => (int)at / wide * wide is var k && Reach(k) is { } p && Reach(k + wide) is { } q && m < 0.98 * utilization * (p + (at - k) / wide * (q - p));
        return Inside(8) || Inside(1);
    }

    // Vértices da envoltória sob a última normal: os casos de momento de uma combinação, nos dois sentidos, usam os mesmos.
    private sealed record Corner((double Mx, double My)? Moments);
    private sealed record Ring(double Nd, Corner?[] Corners);
    private Ring? _ring;

    private Ring RingAt(double nd) => _ring is { } ring && ring.Nd == nd ? ring : _ring = new Ring(nd, new Corner?[72]);

    private (double Mx, double My)? Vertex(Ring ring, int i, int directions)
    {
        var nd = ring.Nd;
        if (72 % directions != 0) return Resistance(nd, 2 * Math.PI * i / directions);
        var k = (i * (72 / directions) % 72 + 72) % 72;
        return (ring.Corners[k] ??= new Corner(Resistance(nd, 2 * Math.PI * k / 72))).Moments;
    }

    // Momento resistente na direção (ex, ey), só com os vértices em volta dela: o ponto da envoltória com a face
    // comprimida em θ anda no mesmo sentido de θ e fica a menos de 90° dele, então a aresta sai por bissecção (umas 8
    // direções em vez de 72). Nulo quando os vértices não cercam a direção (perto da capacidade axial): vale a varredura.
    private double? EdgeAcross(Ring ring, double ex, double ey, int directions)
    {
        (double Mx, double My)? At(int i) => Vertex(ring, i, directions);
        double Side((double Mx, double My) p) => ey * p.Mx - ex * p.My;  // < 0 antes da direção, > 0 depois
        var middle = Math.Atan2(ex, ey) * directions / (2 * Math.PI);
        var (lo, hi) = ((int)Math.Ceiling(middle - directions / 4.0), (int)Math.Floor(middle + directions / 4.0));
        if (At(lo) is not { } p || At(hi) is not { } q || Side(p) >= 0 || Side(q) < 0) return null;
        for (var step = 0; hi - lo > 1; step++)
        {
            // Interpolação pelos lados, e bissecção a cada três: a aresta é a mesma, com menos direções calculadas.
            var mid = step % 3 == 2 ? (lo + hi) / 2 : Math.Clamp((int)Math.Round(lo + (hi - lo) * Side(p) / (Side(p) - Side(q))), lo + 1, hi - 1);
            if (At(mid) is not { } r) return null;
            if (Side(r) < 0) (lo, p) = (mid, r); else (hi, q) = (mid, r);
        }

        var t = Side(q) / (Side(q) - Side(p));
        var reach = ex * (t * p.Mx + (1 - t) * q.Mx) + ey * (t * p.My + (1 - t) * q.My);
        return reach > 0 ? reach : null;
    }
}
