namespace Reacao.Codes.Concrete.Slabs;

public static partial class Punching
{
    /// <summary>
    /// Quanto a reação do solo sob um radier alivia a punção do pilar interno em C' (kN): a pressão líquida <paramref name="pressure"/> (solo
    /// menos o peso e as cargas da laje, kN/m²) sobre a área dentro do contorno sobe direto para o pilar. Perto do pilar o solo alivia menos,
    /// e a resistência cresce só com 2d/a: o contorno crítico pode ficar antes de C'. Por isso o alívio é o que deixa τSd em C' igual à maior
    /// (a/2d)·τSd(a) dos contornos a uma distância a de até 2d (EN 1992-1-1:2004, 6.4.4(2), citada de memória; a NBR 6118 só dá C e C').
    /// </summary>
    public static double SoilRelief(double c1, double c2, double d, double fsd, double msd1, double msd2, double pressure)
    {
        if (!(pressure > 0)) return 0;
        const int steps = 20;
        double Tau(double force, double a) => InteriorTau(c1, c2, d, force, msd1, msd2, a);
        var worst = Enumerable.Range(1, steps).Max(i =>
        {
            var a = 2 * d * i / steps;
            return (double)i / steps * Tau(Math.Max(fsd - pressure * (c1 * c2 + 2 * (c1 + c2) * a + Math.PI * a * a), 0), a);
        });
        return Math.Clamp((Tau(fsd, 2 * d) - worst) * Perimeter(c1, c2, 2 * d) * d, 0, fsd);
    }
}
