namespace Reacao.Codes.Concrete.Slabs;

/// <summary>Abertura retangular na laje, em coordenadas com origem no centro do pilar (x paralelo a c1).</summary>
public readonly record struct SlabOpening(double MinX, double MinY, double MaxX, double MaxY);

public static partial class Punching
{
    /// <summary>
    /// Trecho do contorno C' (a 2d de pilar interno c1 × c2 centrado na origem) que não conta por causa de aberturas a
    /// menos de 8d do contorno C: o que fica entre as retas que passam pelo centro do pilar e tangenciam a abertura
    /// (19.5.2.6, Figura 19.7).
    /// shortcut: setores de aberturas diferentes que se cruzam são somados; separe-as ou junte-as antes.
    /// </summary>
    public static double PerimeterLostToOpenings(double c1, double c2, double d, params SlabOpening[] openings) =>
        LostToOpenings(c1, c2, d, 2 * d, openings);

    // O mesmo num contorno a r da face.
    private static double LostToOpenings(double c1, double c2, double d, double r, SlabOpening[] openings)
    {
        var contour = InteriorContour(c1, c2, r);
        var lost = 0.0;
        foreach (var o in openings)
        {
            var gapX = Math.Max(0, Math.Max(o.MinX - c1 / 2, -c1 / 2 - o.MaxX));
            var gapY = Math.Max(0, Math.Max(o.MinY - c2 / 2, -c2 / 2 - o.MaxY));
            if (Math.Sqrt(gapX * gapX + gapY * gapY) >= 8 * d) continue;
            if (o.MinX <= 0 && o.MaxX >= 0 && o.MinY <= 0 && o.MaxY >= 0) throw new ArgumentException("O centro do pilar cai dentro da abertura.");

            var reference = Math.Atan2((o.MinY + o.MaxY) / 2, (o.MinX + o.MaxX) / 2);
            double Dev((double X, double Y) p) => Math.IEEERemainder(Math.Atan2(p.Y, p.X) - reference, 2 * Math.PI);
            var corners = new[] { (o.MinX, o.MinY), (o.MaxX, o.MinY), (o.MaxX, o.MaxY), (o.MinX, o.MaxY) }.Select(Dev).ToArray();
            var (lo, hi) = (corners.Min(), corners.Max());

            for (var i = 1; i < contour.Count; i++)
            {
                var (p, q) = (contour[i - 1], contour[i]);
                var (a, b) = (Dev(p), Dev(q));
                if (Math.Abs(a - b) > Math.PI || Math.Abs(a - b) < 1e-12) continue;
                var (from, to) = (Math.Max(lo, Math.Min(a, b)), Math.Min(hi, Math.Max(a, b)));
                if (to <= from) continue;
                // Parâmetro t ao longo de p→q onde o raio de ângulo reference + dev corta o trecho.
                double T(double dev)
                {
                    var (ux, uy) = (Math.Cos(reference + dev), Math.Sin(reference + dev));
                    return -(ux * p.Y - uy * p.X) / (ux * (q.Y - p.Y) - uy * (q.X - p.X));
                }

                var len = Math.Sqrt((q.X - p.X) * (q.X - p.X) + (q.Y - p.Y) * (q.Y - p.Y));
                lost += len * Math.Abs(T(to) - T(from));
            }
        }

        return lost;
    }

    // Perímetro que sobra num contorno de comprimento length a r da face. No contorno C (r = 0) só contam as aberturas encostadas no
    // pilar; quase tudo perdido deixa 1 %, e a tensão reprova em vez de mudar de sinal.
    private static double Left(double length, double c1, double c2, double d, double r, SlabOpening[]? openings)
    {
        if (openings is not { Length: > 0 })
            return length;
        var near = r > 0 ? openings : [.. openings.Where(o => o.MinX < c1 / 2 + 0.01 && o.MaxX > -c1 / 2 - 0.01 && o.MinY < c2 / 2 + 0.01 && o.MaxY > -c2 / 2 - 0.01)];
        return Math.Max(length - LostToOpenings(c1, c2, d, r, near), 0.01 * length);
    }

    /// <summary>
    /// Pilar interno com aberturas próximas (19.5.2.6): como <see cref="Interior"/>, com τSd em C' pelo perímetro reduzido.
    /// shortcut: o Wp do momento fica o do contorno inteiro.
    /// </summary>
    public static PunchingResult InteriorWithOpenings(double c1, double c2, double dx, double dy, double rhoX, double rhoY,
        double fsd, ConcreteDesignParameters concrete, SlabOpening[] openings, double msd1 = 0, double msd2 = 0,
        double slabThickness = 0, bool studs = true, double sigmaCp = 0, PunchingSettings? settings = null)
    {
        // Com abertura próxima não vale o acréscimo de 20 % do τRd2 (19.5.3.1).
        var full = Interior(c1, c2, dx, dy, rhoX, rhoY, fsd, concrete, msd1, msd2, slabThickness, studs, false, sigmaCp);
        var d = (dx + dy) / 2;
        double Reduced(double r) => Left(Perimeter(c1, c2, r), c1, c2, d, r, openings);
        // A parcela dos momentos é a do contorno inteiro: (FSd = 0) + a da força no perímetro reduzido.
        double At(double r) => InteriorTau(c1, c2, d, 0, msd1, msd2, r) + Math.Abs(fsd) / (Reduced(r) * d);
        return Reinforce(full with { TauSdC = At(0), TauSdC1 = At(2 * d), AswRequired = 0, Steel = null }, Reduced(2 * d), fsd, d, rhoX, rhoY, concrete,
            slabThickness, studs, sigmaCp, settings, At, r => Perimeter(c1, c2, r));
    }

    // Contorno fechado a r da face de pilar c1 × c2 centrado na origem.
    private static List<(double X, double Y)> InteriorContour(double c1, double c2, double r)
    {
        var (a, b) = (c1 / 2, c2 / 2);
        var pts = new List<(double X, double Y)>();
        Line(pts, (-a, b + r), (a, b + r));
        Arc(pts, (a, b), r, 90, 0);
        Line(pts, (a + r, b), (a + r, -b));
        Arc(pts, (a, -b), r, 0, -90);
        Line(pts, (a, -b - r), (-a, -b - r));
        Arc(pts, (-a, -b), r, -90, -180);
        Line(pts, (-a - r, -b), (-a - r, b));
        Arc(pts, (-a, b), r, 180, 90);
        return pts;
    }
}
