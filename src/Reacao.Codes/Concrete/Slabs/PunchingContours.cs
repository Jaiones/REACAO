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
    public static PunchingResult Edge(double c1, double c2, double dx, double dy, double rhoX, double rhoY, double fsd,
        ConcreteDesignParameters concrete, double msd1 = 0, double msd2 = 0, double slabThickness = 0, bool studs = true,
        double sigmaCp = 0, PunchingSettings? settings = null)
    {
        if (!(c1 > 0 && c2 > 0 && dx > 0 && dy > 0)) throw new ArgumentException("Exige c1, c2, dx e dy maiores que zero.");
        var d = (dx + dy) / 2;
        fsd = Math.Abs(fsd);
        var usual = msd1 >= -0.01 * fsd * c1; // excentricidade até 1 % do pilar é zero
        var a = Math.Min(1.5 * d, 0.5 * c1);
        var center = (X: c1 / 2, Y: 0.0);

        var reduced = EdgeContour(c1, c2, 2 * d, a);
        var faces = EdgeContour(c1, c2, 0, 0);
        double M1(List<(double X, double Y)> shear) => Math.Max(msd1 - fsd * (Centroid(shear).X - center.X), 0);
        // Momento invertido: a excentricidade não entra na laje, e o contorno reduzido não vale sozinho (EN 1992-1-1, 6.4.3(4)). Vale o
        // inteiro, com o momento em torno do centroide dele, que soma FSd vezes a distância ao centro do pilar.
        double Reversed(List<(double X, double Y)> full) => fsd * Math.Max(Centroid(full).X - center.X, 0) - msd1;
        var m1 = usual ? M1(reduced) : Reversed(faces);
        var (k1, k2) = (K(c1 / c2), K(c2 / (2 * c1)));

        double Tau(List<(double X, double Y)> shear, List<(double X, double Y)> bending, double m1) => fsd / (Length(shear) * d)
            + k1 * m1 / (Wp(bending, center, aboutY: true) * d) + k2 * Math.Abs(msd2) / (Wp(bending, center, aboutY: false) * d);

        double At(double r)
        {
            var (shear, full) = (EdgeContour(c1, c2, r, a), EdgeContour(c1, c2, r, 0));
            return usual ? Tau(shear, full, M1(shear)) : Math.Max(Tau(shear, full, 0), Tau(full, full, Reversed(full)));
        }

        return Reinforce(new PunchingResult(Tau(faces, faces, m1), TauRd2(concrete), At(2 * d), TauRd1(d, rhoX, rhoY, concrete, sigmaCp), 0),
            Length(usual ? reduced : EdgeContour(c1, c2, 2 * d, 0)), fsd, d, rhoX, rhoY, concrete, slabThickness, studs, sigmaCp, settings, At, r => Length(EdgeContour(c1, c2, r, 0)));
    }

    /// <summary>
    /// Pilar de canto, verificado para a borda livre adotada (19.5.2.4): como o de borda sem momento paralelo, com K de
    /// C1/C2 (C1 perpendicular à borda adotada). Chame de novo trocando C1 e C2 para a outra borda.
    /// </summary>
    public static PunchingResult Corner(double c1, double c2, double dx, double dy, double rhoX, double rhoY, double fsd,
        ConcreteDesignParameters concrete, double msd1 = 0, double slabThickness = 0, bool studs = true, double sigmaCp = 0,
        PunchingSettings? settings = null)
    {
        if (!(c1 > 0 && c2 > 0 && dx > 0 && dy > 0)) throw new ArgumentException("Exige c1, c2, dx e dy maiores que zero.");
        var d = (dx + dy) / 2;
        fsd = Math.Abs(fsd);
        var usual = msd1 >= -0.01 * fsd * c1; // excentricidade até 1 % do pilar é zero
        var (a1, a2) = (Math.Min(1.5 * d, 0.5 * c1), Math.Min(1.5 * d, 0.5 * c2));
        var center = (X: c1 / 2, Y: c2 / 2);

        var reduced = CornerContour(c1, c2, 2 * d, a1, a2);
        var faces = CornerContour(c1, c2, 0, 0, 0);
        double M1(List<(double X, double Y)> shear) => Math.Max(msd1 - fsd * (Centroid(shear).X - center.X), 0);
        // Momento invertido: a excentricidade não entra na laje, e o contorno reduzido não vale sozinho (EN 1992-1-1, 6.4.3(4)). Vale o
        // inteiro, com o momento em torno do centroide dele, que soma FSd vezes a distância ao centro do pilar.
        double Reversed(List<(double X, double Y)> full) => fsd * Math.Max(Centroid(full).X - center.X, 0) - msd1;
        var m1 = usual ? M1(reduced) : Reversed(faces);
        var k = K(c1 / c2);

        double Tau(List<(double X, double Y)> shear, List<(double X, double Y)> bending, double m1) =>
            fsd / (Length(shear) * d) + k * m1 / (Wp(bending, center, aboutY: true) * d);

        double At(double r)
        {
            var (shear, full) = (CornerContour(c1, c2, r, a1, a2), CornerContour(c1, c2, r, 0, 0));
            return usual ? Tau(shear, full, M1(shear)) : Math.Max(Tau(shear, full, 0), Tau(full, full, Reversed(full)));
        }

        return Reinforce(new PunchingResult(Tau(faces, faces, m1), TauRd2(concrete), At(2 * d), TauRd1(d, rhoX, rhoY, concrete, sigmaCp), 0),
            Length(usual ? reduced : CornerContour(c1, c2, 2 * d, 0, 0)), fsd, d, rhoX, rhoY, concrete, slabThickness, studs, sigmaCp, settings, At, r => Length(CornerContour(c1, c2, r, 0, 0)));
    }

    /// <summary>Perímetros u, u* e excentricidade e* de pilar de borda (para conferência e memorial), m.</summary>
    public static (double U, double UReduced, double EStar) EdgeGeometry(double c1, double c2, double d)
    {
        var a = Math.Min(1.5 * d, 0.5 * c1);
        var reduced = EdgeContour(c1, c2, 2 * d, a);
        return (Length(EdgeContour(c1, c2, 2 * d, 0)), Length(reduced), Centroid(reduced).X - c1 / 2);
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

    // Borda livre em x = 0, pilar em 0 ≤ x ≤ c1 e −c2/2 ≤ y ≤ c2/2; contorno a r da face, pernas a partir de x = c1 − a.
    private static List<(double X, double Y)> EdgeContour(double c1, double c2, double r, double a)
    {
        var pts = new List<(double X, double Y)>();
        var start = a > 0 ? c1 - a : 0;
        Line(pts, (start, c2 / 2 + r), (c1, c2 / 2 + r));
        Arc(pts, (c1, c2 / 2), r, 90, 0);
        Line(pts, (c1 + r, c2 / 2), (c1 + r, -c2 / 2));
        Arc(pts, (c1, -c2 / 2), r, 0, -90);
        Line(pts, (c1, -c2 / 2 - r), (start, -c2 / 2 - r));
        return pts;
    }

    // Bordas livres em x = 0 e y = 0, pilar em 0 ≤ x ≤ c1 e 0 ≤ y ≤ c2.
    private static List<(double X, double Y)> CornerContour(double c1, double c2, double r, double a1, double a2)
    {
        var pts = new List<(double X, double Y)>();
        Line(pts, (a1 > 0 ? c1 - a1 : 0, c2 + r), (c1, c2 + r));
        Arc(pts, (c1, c2), r, 90, 0);
        Line(pts, (c1 + r, c2), (c1 + r, a2 > 0 ? c2 - a2 : 0));
        return pts;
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
