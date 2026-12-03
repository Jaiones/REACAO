namespace Reacao.Catalogs.Sections;

/// <summary>
/// Contorno da seção: um ou mais polígonos fechados (cheios ou furos). Arcos entram discretizados.
/// Calcula área, centroide e inércias pelas fórmulas de polígono (teorema de Green), exatas para
/// lados retos, e os módulos plásticos pela linha que divide a área ao meio.
/// </summary>
internal sealed class Outline
{
    /// <summary>Segmentos por quarto de círculo na discretização dos arcos.</summary>
    private const int SegmentsPerQuarter = 32;

    private readonly List<(double X, double Y)[]> _loops = new();

    // Envolvente exata do contorno (cantos e arcos verdadeiros, não os pontos da discretização).
    private double _minX = double.MaxValue, _maxX = double.MinValue, _minY = double.MaxValue, _maxY = double.MinValue;

    /// <summary>Ponto do contorno com raio de concordância opcional no canto.</summary>
    public readonly record struct Corner(double X, double Y, double Radius = 0);

    /// <summary>Acrescenta um polígono. Furos entram com <paramref name="hole"/> verdadeiro.</summary>
    public Outline Add(IReadOnlyList<Corner> corners, bool hole = false)
    {
        var points = Round(corners, Extend);
        if (points.Count < 3) throw new ArgumentException("Contorno com menos de três pontos.");
        var area = SignedArea(points);
        if (Math.Abs(area) <= 0) throw new ArgumentException("Contorno de área nula.");
        // Cheios no sentido anti-horário (área positiva) e furos no horário (área negativa).
        if (area > 0 == hole) points.Reverse();
        _loops.Add(points.ToArray());
        return this;
    }

    private void Extend(double x, double y)
    {
        _minX = Math.Min(_minX, x); _maxX = Math.Max(_maxX, x);
        _minY = Math.Min(_minY, y); _maxY = Math.Max(_maxY, y);
    }

    public Outline AddRectangle(double x0, double y0, double x1, double y1, bool hole = false) =>
        Add(new Corner[] { new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1) }, hole);

    /// <summary>Retângulo com os quatro cantos arredondados.</summary>
    public Outline AddRoundedRectangle(double x0, double y0, double x1, double y1, double radius, bool hole = false) =>
        Add(new Corner[] { new(x0, y0, radius), new(x1, y0, radius), new(x1, y1, radius), new(x0, y1, radius) }, hole);

    /// <summary>
    /// Chapa de espessura <paramref name="t"/> dobrada ao longo de uma linha média, com raio interno
    /// de dobra <paramref name="innerRadius"/> (perfis formados a frio).
    /// </summary>
    public Outline AddBentPlate(IReadOnlyList<(double X, double Y)> centerline, double t, double innerRadius)
    {
        var n = centerline.Count;
        if (n < 2) throw new ArgumentException("Linha média com menos de dois pontos.");
        var left = new Corner[n];
        var right = new Corner[n];
        for (var i = 0; i < n; i++)
        {
            var p = centerline[i];
            if (i == 0 || i == n - 1)
            {
                var (dx, dy) = i == 0 ? Unit(centerline[0], centerline[1]) : Unit(centerline[n - 2], centerline[n - 1]);
                left[i] = new Corner(p.X - dy * t / 2, p.Y + dx * t / 2);
                right[i] = new Corner(p.X + dy * t / 2, p.Y - dx * t / 2);
                continue;
            }

            var (ax, ay) = Unit(centerline[i - 1], p);
            var (bx, by) = Unit(p, centerline[i + 1]);
            var cross = ax * by - ay * bx;      // > 0: dobra para a esquerda
            var dot = ax * bx + ay * by;
            if (Math.Abs(cross) < 1e-12) throw new ArgumentException("Dobra de ângulo nulo ou de 180° na linha média.");
            // Vértice das paralelas deslocadas: P ± (nA + nB)·(t/2)/(1 + cos φ), com n = normal à esquerda.
            var k = t / 2 / (1 + dot);
            var mx = (-ay - by) * k;
            var my = (ax + bx) * k;
            var inner = innerRadius;
            var outer = innerRadius + t;
            left[i] = new Corner(p.X + mx, p.Y + my, cross > 0 ? inner : outer);
            right[i] = new Corner(p.X - mx, p.Y - my, cross > 0 ? outer : inner);
        }

        var loop = new List<Corner>(2 * n);
        loop.AddRange(right);
        for (var i = n - 1; i >= 0; i--) loop.Add(left[i]);
        return Add(loop);
    }

    /// <summary>Comprimento desenvolvido da linha média de uma chapa dobrada (com os arcos das dobras).</summary>
    public static double DevelopedLength(IReadOnlyList<(double X, double Y)> centerline, double t, double innerRadius)
    {
        var rm = innerRadius + t / 2;
        double length = 0;
        for (var i = 0; i + 1 < centerline.Count; i++)
            length += double.Hypot(centerline[i + 1].X - centerline[i].X, centerline[i + 1].Y - centerline[i].Y);
        for (var i = 1; i + 1 < centerline.Count; i++)
        {
            var (ax, ay) = Unit(centerline[i - 1], centerline[i]);
            var (bx, by) = Unit(centerline[i], centerline[i + 1]);
            var phi = Math.Abs(Math.Atan2(ax * by - ay * bx, ax * bx + ay * by));
            length -= 2 * rm * Math.Tan(phi / 2) - rm * phi;
        }
        return length;
    }

    /// <summary>Monta as propriedades. J, Cw e centro de cisalhamento dependem da forma e vêm de fora.</summary>
    public SectionProperties Build(double j, double? cw = null, (double X, double Y)? shearCenter = null)
    {
        if (_loops.Count == 0) throw new InvalidOperationException("Seção sem contorno.");

        double minX = _minX, maxX = _maxX, minY = _minY, maxY = _maxY;
        double a = 0, sx = 0, sy = 0, ixx = 0, iyy = 0, ixy = 0;
        foreach (var loop in _loops)
        {
            for (var i = 0; i < loop.Length; i++)
            {
                var (x0, y0) = loop[i];
                var (x1, y1) = loop[(i + 1) % loop.Length];
                var c = x0 * y1 - x1 * y0;
                a += c / 2;
                sx += (y0 + y1) * c / 6;
                sy += (x0 + x1) * c / 6;
                ixx += (y0 * y0 + y0 * y1 + y1 * y1) * c / 12;
                iyy += (x0 * x0 + x0 * x1 + x1 * x1) * c / 12;
                ixy += (x0 * y1 + 2 * x0 * y0 + 2 * x1 * y1 + x1 * y0) * c / 24;
            }
        }
        if (!(a > 0)) throw new InvalidOperationException("Seção de área nula ou negativa.");

        var cx = sy / a;
        var cy = sx / a;
        var ix = ixx - a * cy * cy;
        var iy = iyy - a * cx * cx;
        var pxy = ixy - a * cx * cy;
        if (Math.Abs(pxy) < 1e-9 * (ix + iy)) pxy = 0; // resíduo numérico em seções simétricas

        return new SectionProperties
        {
            Area = a,
            Width = maxX - minX,
            Height = maxY - minY,
            CentroidX = cx - minX,
            CentroidY = cy - minY,
            Ix = ix,
            Iy = iy,
            Ixy = pxy,
            Wx = ix / Math.Max(maxY - cy, cy - minY),
            Wy = iy / Math.Max(maxX - cx, cx - minX),
            Zx = PlasticModulus(alongY: true, minY, maxY, a, sx),
            Zy = PlasticModulus(alongY: false, minX, maxX, a, sy),
            J = j,
            Cw = cw,
            ShearCenterX = shearCenter?.X - minX,
            ShearCenterY = shearCenter?.Y - minY,
            Contour = SectionContour.FromLoops(_loops, cx, cy),
        };
    }

    /// <summary>
    /// Módulo plástico: acha por bisseção a linha que deixa metade da área de cada lado e soma os
    /// momentos estáticos (em módulo) das duas metades em relação a ela.
    /// </summary>
    private double PlasticModulus(bool alongY, double min, double max, double area, double firstMoment)
    {
        double lo = min, hi = max;
        for (var i = 0; i < 100; i++)
        {
            var mid = (lo + hi) / 2;
            if (Below(mid, alongY).Area < area / 2) lo = mid; else hi = mid;
        }
        var axis = (lo + hi) / 2;
        var (areaBelow, momentBelow) = Below(axis, alongY);
        var below = axis * areaBelow - momentBelow;
        var above = firstMoment - momentBelow - axis * (area - areaBelow);
        return below + above;
    }

    /// <summary>Área e momento estático (em relação à origem) da parte da seção abaixo de uma linha.</summary>
    private (double Area, double Moment) Below(double axis, bool alongY)
    {
        double a = 0, s = 0;
        var clipped = new List<(double U, double V)>();
        foreach (var loop in _loops)
        {
            // Recorte do polígono pelo semiplano v ≤ axis (Sutherland-Hodgman).
            clipped.Clear();
            var n = loop.Length;
            for (var i = 0; i < n; i++)
            {
                var (pu, pv) = Uv(loop[i], alongY);
                var (qu, qv) = Uv(loop[(i + 1) % n], alongY);
                var pin = pv <= axis;
                if (pin) clipped.Add((pu, pv));
                if (pin != (qv <= axis))
                {
                    var f = (axis - pv) / (qv - pv);
                    clipped.Add((pu + f * (qu - pu), axis));
                }
            }

            for (var i = 0; i < clipped.Count; i++)
            {
                var (u0, v0) = clipped[i];
                var (u1, v1) = clipped[(i + 1) % clipped.Count];
                var c = u0 * v1 - u1 * v0;
                a += c / 2;
                s += (v0 + v1) * c / 6;
            }
        }
        return (a, s);
    }

    private static (double U, double V) Uv((double X, double Y) p, bool alongY) => alongY ? (p.X, p.Y) : (-p.Y, p.X);

    private static double SignedArea(List<(double X, double Y)> p)
    {
        double a = 0;
        for (var i = 0; i < p.Count; i++)
        {
            var (x0, y0) = p[i];
            var (x1, y1) = p[(i + 1) % p.Count];
            a += x0 * y1 - x1 * y0;
        }
        return a / 2;
    }

    private static (double X, double Y) Unit((double X, double Y) from, (double X, double Y) to)
    {
        var dx = to.X - from.X;
        var dy = to.Y - from.Y;
        var l = double.Hypot(dx, dy);
        if (!(l > 0)) throw new ArgumentException("Pontos coincidentes no contorno.");
        return (dx / l, dy / l);
    }

    /// <summary>Troca cada canto com raio por um arco tangente aos dois lados.</summary>
    private static List<(double X, double Y)> Round(IReadOnlyList<Corner> corners, Action<double, double> extend)
    {
        var n = corners.Count;
        var points = new List<(double X, double Y)>();
        for (var i = 0; i < n; i++)
        {
            var p = corners[i];
            if (p.Radius <= 0)
            {
                points.Add((p.X, p.Y));
                extend(p.X, p.Y);
                continue;
            }

            var prev = corners[(i + n - 1) % n];
            var next = corners[(i + 1) % n];
            var (ux, uy) = Unit((p.X, p.Y), (prev.X, prev.Y));
            var (vx, vy) = Unit((p.X, p.Y), (next.X, next.Y));
            var theta = Math.Acos(Math.Clamp(ux * vx + uy * vy, -1, 1)); // ângulo interno entre os lados
            var d = p.Radius / Math.Tan(theta / 2);
            var dPrev = double.Hypot(prev.X - p.X, prev.Y - p.Y);
            var dNext = double.Hypot(next.X - p.X, next.Y - p.Y);
            if (d > dPrev * (1 + 1e-9) || d > dNext * (1 + 1e-9))
                throw new ArgumentException("O raio de concordância não cabe no lado do contorno.");

            var (bx, by) = (ux + vx, uy + vy);
            var bl = double.Hypot(bx, by);
            var dist = p.Radius / Math.Sin(theta / 2);
            var cx = p.X + bx / bl * dist;
            var cy = p.Y + by / bl * dist;
            var a0 = Math.Atan2(p.Y + uy * d - cy, p.X + ux * d - cx);
            var a1 = Math.Atan2(p.Y + vy * d - cy, p.X + vx * d - cx);
            var sweep = a1 - a0;
            while (sweep > Math.PI) sweep -= 2 * Math.PI;
            while (sweep < -Math.PI) sweep += 2 * Math.PI;
            var steps = Math.Max(4, (int)Math.Ceiling(Math.Abs(sweep) / (Math.PI / 2) * SegmentsPerQuarter - 1e-9));
            // Os pontos extremos ficam nos pontos de tangência; os intermediários vão num raio corrigido
            // para o setor discretizado ter exatamente a área do setor circular.
            var delta = Math.Abs(sweep) / steps;
            var sin = Math.Sin(delta);
            var rp = p.Radius * (-sin + Math.Sqrt(sin * sin + (steps - 2) * steps * delta * sin)) / ((steps - 2) * sin);
            // Envolvente: pontos de tangência e os extremos do arco nas direções dos eixos.
            extend(cx + p.Radius * Math.Cos(a0), cy + p.Radius * Math.Sin(a0));
            extend(cx + p.Radius * Math.Cos(a1), cy + p.Radius * Math.Sin(a1));
            for (var q = -4; q <= 4; q++)
            {
                var ang = q * Math.PI / 2;
                var rel = (ang - a0) / sweep;
                if (rel > 0 && rel < 1) extend(cx + p.Radius * Math.Cos(ang), cy + p.Radius * Math.Sin(ang));
            }

            for (var s = 0; s <= steps; s++)
            {
                var ang = a0 + sweep * s / steps;
                var r = s == 0 || s == steps ? p.Radius : rp;
                points.Add((cx + r * Math.Cos(ang), cy + r * Math.Sin(ang)));
            }
        }
        return points;
    }
}
