namespace Reacao.Codes.Concrete.Slabs;

/// <summary>
/// Pilares de borda e de canto (ABNT NBR 6118:2023, 19.5.2.3 e 19.5.2.4). Eixos: X perpendicular à borda livre adotada
/// (x = 0 na borda), Y ao longo dela; C1 é o lado do pilar perpendicular à borda e C2 o paralelo (Figuras 19.3 e 19.4).
/// Os contornos são integrados como polilinhas finas: Wp = ∫|e|·dℓ em torno do eixo pelo centro do pilar (19.5.2.2) e a
/// excentricidade e* do perímetro reduzido u* (trechos retos a partir de a = min(1,5·d; 0,5·C1) antes da face interna),
/// que dá MSd* = FSd·e*.
/// </summary>
public static partial class Punching
{
    private const int ArcSteps = 64;

    /// <summary>
    /// Pilar de borda: τSd = FSd/(u*·d) + K1·MSd1/(Wp1·d) + K2·MSd2/(Wp2·d), MSd1 = MSd − MSd* ≥ 0 (19.5.2.3).
    /// K1 da Tabela 19.2 com C1/C2 e K2 com C2/(2·C1); Wp1 e Wp2 pelo perímetro u completo.
    /// </summary>
    /// <param name="msd1">Momento no plano perpendicular à borda livre: positivo no sentido usual, o da carga da laje para dentro do pilar;
    /// negativo invertido, como o vento pode deixar.</param>
    /// <param name="msd2">Momento no plano paralelo à borda livre.</param>
    /// <param name="openings">Aberturas a menos de 8d, com a origem no centro do pilar e x ao longo de C1. Sai do perímetro o trecho que elas
    /// tirariam do pilar interno, também o que cai além da borda livre (a favor da segurança); Wp e e* ficam os do contorno inteiro.</param>
    public static PunchingResult Edge(double c1, double c2, double dx, double dy, double rhoX, double rhoY, double fsd,
        ConcreteDesignParameters concrete, double msd1 = 0, double msd2 = 0, double slabThickness = 0, bool studs = true,
        double sigmaCp = 0, PunchingSettings? settings = null, SlabOpening[]? openings = null)
    {
        if (!(c1 > 0 && c2 > 0 && dx > 0 && dy > 0)) throw new ArgumentException("Exige c1, c2, dx e dy maiores que zero.");
        return EdgeOutline([(0, -c2 / 2), (c1, -c2 / 2), (c1, c2 / 2), (0, c2 / 2)], (c1 / 2, 0), dx, dy, rhoX, rhoY, fsd, concrete, msd1, msd2,
            slabThickness, studs, sigmaCp, settings, openings);
    }

    /// <summary>
    /// Pilar de borda de seção qualquer (L, T): o de cima com o contorno em volta do polígono circunscrito à seção (19.5.2.6), que encosta
    /// na borda livre em x = 0. O lado voltado para a borda não conta.
    /// </summary>
    /// <param name="corners">Vértices da seção.</param>
    /// <param name="center">Centroide do pilar, por onde passam a força e os momentos.</param>
    /// <param name="msd2">Momento no plano paralelo à borda, positivo quando a carga da laje cai para +y.</param>
    public static PunchingResult EdgeOutline(IReadOnlyList<(double X, double Y)> corners, (double X, double Y) center, double dx, double dy, double rhoX, double rhoY,
        double fsd, ConcreteDesignParameters concrete, double msd1, double msd2, double slabThickness = 0, bool studs = true, double sigmaCp = 0,
        PunchingSettings? settings = null, SlabOpening[]? openings = null)
    {
        var hull = Hull(corners);
        var (c1, c2) = (hull.Max(p => p.X), hull.Max(p => p.Y) - hull.Min(p => p.Y));
        var d = (dx + dy) / 2;
        fsd = Math.Abs(fsd);
        var usual = msd1 >= -0.01 * fsd * c1; // excentricidade até 1 % do pilar é zero
        var a = Math.Min(1.5 * d, 0.5 * c1);
        List<(double X, double Y)> EdgeContour(double r, double a) => Contour(hull, r, a > 0 ? c1 - a : 0, null);

        var reduced = EdgeContour(2 * d, a);
        var faces = EdgeContour(0, 0);
        double M1(List<(double X, double Y)> shear) => Math.Max(msd1 - fsd * (Centroid(shear).X - center.X), 0);
        // Momento invertido: a excentricidade não entra na laje, e o contorno reduzido não vale sozinho (EN 1992-1-1, 6.4.3(4)). Vale o
        // inteiro, com o momento em torno do centroide dele, que soma FSd vezes a distância ao centro do pilar.
        double Reversed(List<(double X, double Y)> full) => fsd * Math.Max(Centroid(full).X - center.X, 0) - msd1;
        var m1 = usual ? M1(reduced) : Reversed(faces);
        var (k1, k2) = (K(c1 / c2), K(c2 / (2 * c1)));

        double U(List<(double X, double Y)> contour, double r) => Left(Length(contour), c1, c2, d, r, openings);
        double Tau(List<(double X, double Y)> shear, List<(double X, double Y)> bending, double m1, double r) => fsd / (U(shear, r) * d)
            + k1 * m1 / (Wp(bending, center, aboutY: true) * d) + k2 * Math.Abs(msd2 - fsd * (Centroid(shear).Y - center.Y)) / (Wp(bending, center, aboutY: false) * d);

        double At(double r)
        {
            var (shear, full) = (EdgeContour(r, a), EdgeContour(r, 0));
            return usual ? Tau(shear, full, M1(shear), r) : Math.Max(Tau(shear, full, 0, r), Tau(full, full, Reversed(full), r));
        }

        return Reinforce(new PunchingResult(Tau(faces, faces, m1, 0), TauRd2(concrete), At(2 * d), TauRd1(d, rhoX, rhoY, concrete, sigmaCp), 0),
            U(usual ? reduced : EdgeContour(2 * d, 0), 2 * d), fsd, d, rhoX, rhoY, concrete, slabThickness, studs, sigmaCp, settings, At, r => Length(EdgeContour(r, 0)));
    }

    /// <summary>
    /// Pilar de canto, verificado para a borda livre adotada (19.5.2.4): como o de borda sem momento paralelo, com K de
    /// C1/C2 (C1 perpendicular à borda adotada). Chame de novo trocando C1 e C2 para a outra borda.
    /// </summary>
    public static PunchingResult Corner(double c1, double c2, double dx, double dy, double rhoX, double rhoY, double fsd,
        ConcreteDesignParameters concrete, double msd1 = 0, double slabThickness = 0, bool studs = true, double sigmaCp = 0,
        PunchingSettings? settings = null, SlabOpening[]? openings = null)
    {
        if (!(c1 > 0 && c2 > 0 && dx > 0 && dy > 0)) throw new ArgumentException("Exige c1, c2, dx e dy maiores que zero.");
        return CornerOutline([(0, 0), (c1, 0), (c1, c2), (0, c2)], (c1 / 2, c2 / 2), dx, dy, rhoX, rhoY, fsd, concrete, msd1, slabThickness, studs, sigmaCp, settings, openings);
    }

    /// <summary>Pilar de canto de seção qualquer (L, T): como o de borda, com as bordas livres em x = 0 e y = 0.</summary>
    public static PunchingResult CornerOutline(IReadOnlyList<(double X, double Y)> corners, (double X, double Y) center, double dx, double dy, double rhoX, double rhoY,
        double fsd, ConcreteDesignParameters concrete, double msd1, double slabThickness = 0, bool studs = true, double sigmaCp = 0, PunchingSettings? settings = null,
        SlabOpening[]? openings = null)
    {
        var hull = Hull(corners);
        var (c1, c2) = (hull.Max(p => p.X), hull.Max(p => p.Y));
        var d = (dx + dy) / 2;
        fsd = Math.Abs(fsd);
        var usual = msd1 >= -0.01 * fsd * c1; // excentricidade até 1 % do pilar é zero
        var (a1, a2) = (Math.Min(1.5 * d, 0.5 * c1), Math.Min(1.5 * d, 0.5 * c2));
        List<(double X, double Y)> CornerContour(double r, double a1, double a2) => Contour(hull, r, a1 > 0 ? c1 - a1 : 0, a2 > 0 ? c2 - a2 : 0);

        var reduced = CornerContour(2 * d, a1, a2);
        var faces = CornerContour(0, 0, 0);
        double M1(List<(double X, double Y)> shear) => Math.Max(msd1 - fsd * (Centroid(shear).X - center.X), 0);
        // Momento invertido: a excentricidade não entra na laje, e o contorno reduzido não vale sozinho (EN 1992-1-1, 6.4.3(4)). Vale o
        // inteiro, com o momento em torno do centroide dele, que soma FSd vezes a distância ao centro do pilar.
        double Reversed(List<(double X, double Y)> full) => fsd * Math.Max(Centroid(full).X - center.X, 0) - msd1;
        var m1 = usual ? M1(reduced) : Reversed(faces);
        var k = K(c1 / c2);

        double U(List<(double X, double Y)> contour, double r) => Left(Length(contour), c1, c2, d, r, openings);
        double Tau(List<(double X, double Y)> shear, List<(double X, double Y)> bending, double m1, double r) =>
            fsd / (U(shear, r) * d) + k * m1 / (Wp(bending, center, aboutY: true) * d);

        double At(double r)
        {
            var (shear, full) = (CornerContour(r, a1, a2), CornerContour(r, 0, 0));
            return usual ? Tau(shear, full, M1(shear), r) : Math.Max(Tau(shear, full, 0, r), Tau(full, full, Reversed(full), r));
        }

        return Reinforce(new PunchingResult(Tau(faces, faces, m1, 0), TauRd2(concrete), At(2 * d), TauRd1(d, rhoX, rhoY, concrete, sigmaCp), 0),
            U(usual ? reduced : CornerContour(2 * d, 0, 0), 2 * d), fsd, d, rhoX, rhoY, concrete, slabThickness, studs, sigmaCp, settings, At, r => Length(CornerContour(r, 0, 0)));
    }

    /// <summary>Perímetros u, u* e excentricidade e* de pilar de borda (para conferência e memorial), m.</summary>
    public static (double U, double UReduced, double EStar) EdgeGeometry(double c1, double c2, double d)
    {
        var a = Math.Min(1.5 * d, 0.5 * c1);
        IReadOnlyList<(double X, double Y)> column = [(0, -c2 / 2), (c1, -c2 / 2), (c1, c2 / 2), (0, c2 / 2)];
        var reduced = Contour(column, 2 * d, c1 - a, null);
        return (Length(Contour(column, 2 * d, 0, null)), Length(reduced), Centroid(reduced).X - c1 / 2);
    }

    /// <summary>Wp numérico do contorno a 2d de pilar interno retangular, pela integral de 19.5.2.2 (confere a fórmula fechada).</summary>
    internal static double WpNumeric(double c1, double c2, double d)
    {
        var pts = new List<(double X, double Y)>();
        var r = 2 * d;
        Line(pts, (-c1 / 2, c2 / 2 + r), (c1 / 2, c2 / 2 + r));
        Arc(pts, (c1 / 2, c2 / 2), r, 90, 0);
        Line(pts, (c1 / 2 + r, c2 / 2), (c1 / 2 + r, -c2 / 2));
        Arc(pts, (c1 / 2, -c2 / 2), r, 0, -90);
        Line(pts, (c1 / 2, -c2 / 2 - r), (-c1 / 2, -c2 / 2 - r));
        Arc(pts, (-c1 / 2, -c2 / 2), r, -90, -180);
        Line(pts, (-c1 / 2 - r, -c2 / 2), (-c1 / 2 - r, c2 / 2));
        Arc(pts, (-c1 / 2, c2 / 2), r, 180, 90);
        return Wp(pts, (0, 0), aboutY: true);
    }

    // Contorno a r de um polígono convexo (anti-horário), aberto nas bordas livres x = minX e y = minY quando houver: sem o que passa delas
    // e sem os lados voltados para elas.
    private static List<(double X, double Y)> Contour(IReadOnlyList<(double X, double Y)> hull, double r, double? minX, double? minY)
    {
        var parts = new List<((double X, double Y) P, (double X, double Y) Q)>();
        void Add((double X, double Y) p, (double X, double Y) q, double angle)
        {
            if ((minX is not null && Math.Cos(angle) < -1e-9) || (minY is not null && Math.Sin(angle) < -1e-9))
                return;
            foreach (var (limit, along) in new[] { (minX, true), (minY, false) })
            {
                if (limit is not { } min)
                    continue;
                var (u, v) = along ? (p.X - min, q.X - min) : (p.Y - min, q.Y - min);
                if (u <= 0 && v <= 0)
                    return;
                if (u * v < 0)
                {
                    var cut = (p.X + (q.X - p.X) * u / (u - v), p.Y + (q.Y - p.Y) * u / (u - v));
                    (p, q) = u < 0 ? (cut, q) : (p, cut);
                }
            }

            parts.Add((p, q));
        }

        for (var i = 0; i < hull.Count; i++)
        {
            var (p, q, next) = (hull[i], hull[(i + 1) % hull.Count], hull[(i + 2) % hull.Count]);
            var from = Math.Atan2(p.X - q.X, q.Y - p.Y); // normal para fora do lado p → q
            var turn = Math.Atan2(q.X - next.X, next.Y - q.Y) - from;
            turn -= 2 * Math.PI * Math.Floor(turn / (2 * Math.PI));
            (double, double) At((double X, double Y) v, double angle) => (v.X + r * Math.Cos(angle), v.Y + r * Math.Sin(angle));
            Add(At(p, from), At(q, from), from);
            var steps = r > 0 ? (int)Math.Ceiling(turn / (Math.PI / 2) * ArcSteps - 1e-9) : 0;
            for (var k = 0; k < steps; k++)
                Add(At(q, from + turn * k / steps), At(q, from + turn * (k + 1) / steps), from + turn * (k + 0.5) / steps);
        }

        // Uma linha só: começa depois da borda livre.
        static double Gap((double X, double Y) a, (double X, double Y) b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y);
        var first = Enumerable.Range(0, parts.Count).FirstOrDefault(i => Gap(parts[(i + parts.Count - 1) % parts.Count].Q, parts[i].P) > 1e-9);
        var chain = parts.Skip(first).Concat(parts.Take(first)).ToList();
        return [chain[0].P, .. chain.Select(c => c.Q)];
    }

    // Polígono circunscrito (19.5.2.6), anti-horário.
    internal static List<(double X, double Y)> Hull(IReadOnlyList<(double X, double Y)> points)
    {
        var sorted = points.OrderBy(p => p.X).ThenBy(p => p.Y).ToList();
        List<(double X, double Y)> Half(IEnumerable<(double X, double Y)> order)
        {
            var half = new List<(double X, double Y)>();
            foreach (var p in order)
            {
                while (half.Count > 1 && (half[^1].X - half[^2].X) * (p.Y - half[^2].Y) - (half[^1].Y - half[^2].Y) * (p.X - half[^2].X) <= 1e-12)
                    half.RemoveAt(half.Count - 1);
                half.Add(p);
            }

            return half[..^1];
        }

        return [.. Half(sorted), .. Half(sorted.AsEnumerable().Reverse())];
    }

    /// <summary>
    /// Pilar interno de seção qualquer (L, T, U): contornos paralelos ao polígono circunscrito à seção (19.5.2.6), com Wp pela integral de
    /// 19.5.2.2 em torno do centroide de cada contorno. A força entra no centroide do pilar, e a distância entre os dois centroides vira
    /// momento. K pelos lados da caixa da seção.
    /// </summary>
    /// <param name="corners">Vértices da seção, com a origem no centroide do pilar.</param>
    /// <param name="msdX">Momento no plano de x, positivo quando a carga da laje cai para +x; <paramref name="msdY"/>, idem em y.</param>
    public static PunchingResult InteriorOutline(IReadOnlyList<(double X, double Y)> corners, double dx, double dy, double rhoX, double rhoY, double fsd,
        ConcreteDesignParameters concrete, double msdX, double msdY, double slabThickness = 0, bool studs = true, double sigmaCp = 0, PunchingSettings? settings = null)
    {
        var hull = Hull(corners);
        var (cx, cy) = (hull.Max(p => p.X) - hull.Min(p => p.X), hull.Max(p => p.Y) - hull.Min(p => p.Y));
        var d = (dx + dy) / 2;
        fsd = Math.Abs(fsd);
        double At(double r)
        {
            var contour = Contour(hull, r, null, null);
            var g = Centroid(contour);
            return fsd / (Length(contour) * d) + K(cx / cy) * Math.Abs(msdX - fsd * g.X) / (Wp(contour, g, aboutY: true) * d)
                + K(cy / cx) * Math.Abs(msdY - fsd * g.Y) / (Wp(contour, g, aboutY: false) * d);
        }

        double U(double r) => Length(Contour(hull, r, null, null));
        return Reinforce(new PunchingResult(At(0), TauRd2(concrete), At(2 * d), TauRd1(d, rhoX, rhoY, concrete, sigmaCp), 0),
            U(2 * d), fsd, d, rhoX, rhoY, concrete, slabThickness, studs, sigmaCp, settings, At, U);
    }

    private static void Line(List<(double X, double Y)> pts, (double X, double Y) p, (double X, double Y) q)
    {
        if (pts.Count == 0 || pts[^1] != p) pts.Add(p);
        pts.Add(q);
    }

    private static void Arc(List<(double X, double Y)> pts, (double X, double Y) c, double r, double fromDeg, double toDeg)
    {
        if (r <= 0) return;
        for (var i = 1; i <= ArcSteps; i++)
        {
            var t = (fromDeg + (toDeg - fromDeg) * i / ArcSteps) * Math.PI / 180;
            pts.Add((c.X + r * Math.Cos(t), c.Y + r * Math.Sin(t)));
        }
    }

    private static IEnumerable<(double Length, double X, double Y)> Pieces(List<(double X, double Y)> pts)
    {
        for (var i = 1; i < pts.Count; i++)
        {
            var (p, q) = (pts[i - 1], pts[i]);
            yield return (Math.Sqrt((q.X - p.X) * (q.X - p.X) + (q.Y - p.Y) * (q.Y - p.Y)), (p.X + q.X) / 2, (p.Y + q.Y) / 2);
        }
    }

    private static double Length(List<(double X, double Y)> pts) => Pieces(pts).Sum(s => s.Length);

    private static (double X, double Y) Centroid(List<(double X, double Y)> pts)
    {
        var l = Length(pts);
        return (Pieces(pts).Sum(s => s.Length * s.X) / l, Pieces(pts).Sum(s => s.Length * s.Y) / l);
    }

    // aboutY: momento no plano XZ (eixo paralelo a Y, e = |x − xc|); senão eixo paralelo a X (e = |y − yc|).
    private static double Wp(List<(double X, double Y)> pts, (double X, double Y) c, bool aboutY)
    {
        var sum = 0.0;
        for (var i = 1; i < pts.Count; i++)
        {
            var (p, q) = (pts[i - 1], pts[i]);
            var (e0, e1) = aboutY ? (p.X - c.X, q.X - c.X) : (p.Y - c.Y, q.Y - c.Y);
            var len = Math.Sqrt((q.X - p.X) * (q.X - p.X) + (q.Y - p.Y) * (q.Y - p.Y));
            // ∫|e| exato num trecho reto em que e varia linear de e0 a e1.
            sum += e0 * e1 >= 0 ? len * Math.Abs(e0 + e1) / 2 : len * (e0 * e0 + e1 * e1) / (2 * Math.Abs(e1 - e0));
        }

        return sum;
    }
}
