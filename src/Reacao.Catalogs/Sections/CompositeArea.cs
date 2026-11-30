namespace Reacao.Catalogs.Sections;

/// <summary>
/// Área composta por retângulos alinhados aos eixos e por parcelas pequenas concentradas (raios de concordância).
/// Calcula área, centroide, inércias pelo teorema dos eixos paralelos e módulos plásticos pela linha
/// que divide a área ao meio. Exato para retângulos.
/// </summary>
internal sealed class CompositeArea
{
    private readonly List<Rect> _rects = new();
    private readonly List<Lump> _lumps = new();

    private readonly record struct Rect(double X0, double Y0, double X1, double Y1)
    {
        public double B => X1 - X0;
        public double H => Y1 - Y0;
        public double Area => B * H;
        public double Cx => (X0 + X1) / 2;
        public double Cy => (Y0 + Y1) / 2;
    }

    /// <summary>Parcela tratada como área concentrada no módulo plástico; não pode cruzar a linha neutra plástica.</summary>
    private readonly record struct Lump(double Area, double Cx, double Cy, double IxOwn, double IyOwn);

    public CompositeArea AddRectangle(double x0, double y0, double x1, double y1)
    {
        if (!(x1 > x0) || !(y1 > y0))
            throw new ArgumentException("Retângulo com dimensão nula ou negativa.");
        _rects.Add(new Rect(x0, y0, x1, y1));
        return this;
    }

    /// <summary>
    /// Acrescenta a área entre um canto reto e o arco de raio <paramref name="r"/> tangente aos dois lados
    /// (concordância entre alma e mesa). O canto fica em (<paramref name="cornerX"/>, <paramref name="cornerY"/>)
    /// e a área se estende no sentido de <paramref name="signX"/> e <paramref name="signY"/>.
    /// </summary>
    public CompositeArea AddFillet(double cornerX, double cornerY, int signX, int signY, double r)
    {
        if (r <= 0) return this;
        // Quadrado r x r menos um quarto de círculo.
        var area = r * r * (1 - Math.PI / 4);
        var offset = r * (5.0 / 6 - Math.PI / 4) / (1 - Math.PI / 4);          // centroide a partir dos lados tangentes
        var own = Math.Pow(r, 4) * (1 - 5 * Math.PI / 16) - area * offset * offset; // inércia em torno do próprio centroide
        _lumps.Add(new Lump(area, cornerX + signX * offset, cornerY + signY * offset, own, own));
        return this;
    }

    /// <summary>
    /// Monta as propriedades. <paramref name="j"/> e <paramref name="cw"/> dependem da forma e vêm de fora.
    /// As parcelas concentradas não entram no produto de inércia próprio; use-as só em seções com eixo de simetria.
    /// </summary>
    public SectionProperties Build(double j, double? cw = null)
    {
        if (_rects.Count == 0) throw new InvalidOperationException("Seção sem área.");

        var minX = _rects.Min(r => r.X0);
        var maxX = _rects.Max(r => r.X1);
        var minY = _rects.Min(r => r.Y0);
        var maxY = _rects.Max(r => r.Y1);

        double a = 0, sx = 0, sy = 0;
        foreach (var r in _rects) { a += r.Area; sx += r.Area * r.Cx; sy += r.Area * r.Cy; }
        foreach (var l in _lumps) { a += l.Area; sx += l.Area * l.Cx; sy += l.Area * l.Cy; }
        var cx = sx / a;
        var cy = sy / a;

        double ix = 0, iy = 0, ixy = 0;
        foreach (var r in _rects)
        {
            var dx = r.Cx - cx;
            var dy = r.Cy - cy;
            ix += r.B * r.H * r.H * r.H / 12 + r.Area * dy * dy;
            iy += r.H * r.B * r.B * r.B / 12 + r.Area * dx * dx;
            ixy += r.Area * dx * dy;
        }
        foreach (var l in _lumps)
        {
            var dx = l.Cx - cx;
            var dy = l.Cy - cy;
            ix += l.IxOwn + l.Area * dy * dy;
            iy += l.IyOwn + l.Area * dx * dx;
            ixy += l.Area * dx * dy;
        }

        // Limpa o resíduo numérico do produto de inércia em seções simétricas.
        if (Math.Abs(ixy) < 1e-12 * (ix + iy)) ixy = 0;

        return new SectionProperties
        {
            Area = a,
            Width = maxX - minX,
            Height = maxY - minY,
            CentroidX = cx - minX,
            CentroidY = cy - minY,
            Ix = ix,
            Iy = iy,
            Ixy = ixy,
            Wx = ix / Math.Max(maxY - cy, cy - minY),
            Wy = iy / Math.Max(maxX - cx, cx - minX),
            Zx = PlasticModulus(vertical: true, minY, maxY, a),
            Zy = PlasticModulus(vertical: false, minX, maxX, a),
            J = j,
            Cw = cw,
        };
    }

    /// <summary>
    /// Módulo plástico: acha por bisseção a linha que deixa metade da área de cada lado e soma os
    /// momentos estáticos (em módulo) das duas metades em relação a ela.
    /// </summary>
    private double PlasticModulus(bool vertical, double min, double max, double area)
    {
        double lo = min, hi = max;
        for (var i = 0; i < 200; i++)
        {
            var mid = (lo + hi) / 2;
            if (AreaBelow(mid, vertical) < area / 2) lo = mid; else hi = mid;
        }
        var axis = (lo + hi) / 2;

        double z = 0;
        foreach (var r in _rects)
        {
            var (start, end, width) = vertical ? (r.Y0, r.Y1, r.B) : (r.X0, r.X1, r.H);
            // Distâncias (em módulo) das bordas do retângulo até a linha, de cada lado dela.
            var aboveFar = Math.Max(end - axis, 0);
            var aboveNear = Math.Max(start - axis, 0);
            var belowFar = Math.Max(axis - start, 0);
            var belowNear = Math.Max(axis - end, 0);
            z += width * (aboveFar * aboveFar - aboveNear * aboveNear + belowFar * belowFar - belowNear * belowNear) / 2;
        }
        foreach (var l in _lumps)
            z += l.Area * Math.Abs((vertical ? l.Cy : l.Cx) - axis);
        return z;
    }

    private double AreaBelow(double axis, bool vertical)
    {
        double a = 0;
        foreach (var r in _rects)
        {
            var (start, end, width) = vertical ? (r.Y0, r.Y1, r.B) : (r.X0, r.X1, r.H);
            a += width * Math.Clamp(axis - start, 0, end - start);
        }
        foreach (var l in _lumps)
            if ((vertical ? l.Cy : l.Cx) < axis) a += l.Area;
        return a;
    }
}
