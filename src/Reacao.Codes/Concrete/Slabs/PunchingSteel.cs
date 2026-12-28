namespace Reacao.Codes.Concrete.Slabs;

/// <summary>Escolhas do projeto para a armadura de punção; o padrão é o limite da norma (NBR 6118:2023, 20.4).</summary>
/// <param name="FirstRatio">s0/d: do contorno do pilar à primeira linha de conectores, até 0,5.</param>
/// <param name="SpacingRatio">sr/d: entre linhas de conectores, até 0,75.</param>
/// <param name="Diameter">Bitola do conector, m.</param>
/// <param name="GlobalStability">A estabilidade global depende da laje: armadura para pelo menos 50 % de FSd, mesmo com τSd ≤ τRd1 (19.5.3.5).</param>
public sealed record PunchingSettings(double FirstRatio = 0.5, double SpacingRatio = 0.75, double Diameter = 0.010, bool GlobalStability = false)
{
    public static readonly PunchingSettings Default = new();
}

/// <summary>Conectores em linhas radiais, iguais em todos os contornos. Medidas em m.</summary>
/// <param name="Lines">Linhas radiais, isto é, conectores em cada contorno.</param>
/// <param name="Contours">Conectores em cada linha: três ou mais (20.4), até o contorno C'' dispensar a armadura (19.5.3.4).</param>
/// <param name="S0">Da face do pilar ao primeiro conector.</param>
/// <param name="Sr">Entre conectores da mesma linha.</param>
/// <param name="TauOuter">τSd em C'', a 2d do último contorno de conectores, kN/m².</param>
public sealed record PunchingSteel(int Lines, int Contours, double Diameter, double S0, double Sr, double TauOuter);

public static partial class Punching
{
    private const int MaxContours = 40;

    // Asw por contorno para τRd3 = τSd e o mínimo de 19.5.3.5, com armadura vertical e sr = SpacingRatio·d, e a disposição
    // dela. Sem espessura informada, usa d em fywd (a favor da segurança).
    // tau e perimeter: τSd e o perímetro inteiro do contorno a uma distância da face.
    private static PunchingResult Reinforce(PunchingResult bare, double u, double fsd, double d, double rhoX, double rhoY,
        ConcreteDesignParameters concrete, double slabThickness, bool studs, double sigmaCp, PunchingSettings? settings,
        Func<double, double> tau, Func<double, double> perimeter)
    {
        var s = settings ?? PunchingSettings.Default;
        if (s.SpacingRatio is not (> 0 and <= 0.75) || s.FirstRatio is not (> 0 and <= 0.5) || !(s.Diameter > 0))
            throw new ArgumentException("Exige s0 ≤ 0,5·d, sr ≤ 0,75·d e bitola maior que zero (20.4).");
        var capacity = 1.5 / s.SpacingRatio * Fywd(slabThickness > 0 ? slabThickness : d, studs); // força por área de um contorno
        var concretePart = 1000 * 0.10 * Ke(d) * Concrete(rhoX, rhoY, concrete) + 0.10 * sigmaCp;
        var asw = Math.Max(bare.TauSdC1 > bare.TauRd1 ? (bare.TauSdC1 - concretePart) * u * d / capacity : 0,
            s.GlobalStability ? 0.5 * Math.Abs(fsd) / capacity : 0);
        if (asw <= 0)
            return bare;

        // Medidas de obra: para baixo, de meio em meio centímetro.
        static double Down(double v) => Math.Max(Math.Floor(v / 0.005 + 1e-6) * 0.005, 0.005);
        var (s0, sr) = (Down(s.FirstRatio * d), Down(s.SpacingRatio * d));
        var contours = 3;
        double Last() => s0 + (contours - 1) * sr;
        while (contours < MaxContours && tau(Last() + 2 * d) > bare.TauRd1)
            contours++;
        // No último contorno os conectores ficam a no máximo 2d uns dos outros (20.4), e C'' conta inteiro.
        var lines = Math.Max((int)Math.Ceiling(asw / (Math.PI * s.Diameter * s.Diameter / 4) - 1e-9),
            (int)Math.Ceiling(perimeter(Last()) / (2 * d) - 1e-9));
        var outer = tau(Last() + 2 * d);
        return bare with { AswRequired = asw, Steel = outer <= bare.TauRd1 ? new PunchingSteel(lines, contours, s.Diameter, s0, sr, outer) : null };
    }
}
