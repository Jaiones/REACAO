using Reacao.Codes.Trail;

namespace Reacao.Codes.Design;

/// <summary>
/// Vibração lateral de passarela pelos pedestres. A NBR 8800 não trata: o critério é a faixa de frequência das guias de
/// passarela. O caminhar empurra de lado na metade da frequência do passo, de 0,5 a 1,2 Hz (Sétra, "Footbridges: assessment of
/// vibrational behaviour of footbridges under pedestrian loading", 2006, 4.2, faixa de risco máximo); acima disso o risco
/// vem só do 2º harmônico até 2,5 Hz, que também é o limite abaixo do qual a EN 1990 (anexo A2, A2.4.3.2) pede a verificação
/// de conforto lateral. Abaixo de 1,2 Hz a passarela pode travar a marcha da multidão (lock-in): o número crítico de
/// pedestres N_L = 8·π·f·M·ζ/k, com k = 300 N·s/m (Dallard et al., "The London Millennium Footbridge", The Structural
/// Engineer 79(22), 2001), é informativo.
/// </summary>
public static class FootbridgeVibration
{
    /// <summary>Fim da faixa de risco máximo da vibração lateral (Hz).</summary>
    public const double LateralRiskTop = 1.2;

    /// <summary>Frequência lateral abaixo da qual a EN 1990 (A2.4.3.2) pede a verificação de conforto (Hz).</summary>
    public const double LateralCheckTop = 2.5;

    /// <summary>Coeficiente k da força lateral dos pedestres em função da velocidade (N·s/m), de Dallard et al. (2001).</summary>
    public const double LockInCoefficient = 300;

    /// <summary>
    /// Modo lateral de frequência <paramref name="frequency"/> (Hz) e massa modal <paramref name="modalMass"/> (kg, maior
    /// deslocamento lateral 1), com amortecimento <paramref name="damping"/>: atende com f ≥ 1,2 Hz.
    /// </summary>
    public static CalcStep Lateral(double frequency, double modalMass, double damping)
    {
        if (!(frequency > 0) || !(modalMass > 0) || !(damping > 0))
            throw new ArgumentOutOfRangeException(nameof(frequency), "Frequência, massa modal e amortecimento devem ser positivos.");
        var lockIn = 8 * Math.PI * frequency * modalMass * damping / LockInCoefficient;
        var u = LateralRiskTop / frequency;
        return new CalcStep
        {
            Id = "passarela.vibracao.lateral",
            Title = "Vibração lateral da passarela (fora da faixa de 0,5 a 1,2 Hz do caminhar)",
            Formula = "f_h ≥ 1,2 Hz; N_L = 8·π·f_h·M·ζ/k",
            Symbols = new[]
            {
                new TrailSymbol("f_h", frequency, "Hz", "frequência do modo lateral"),
                new TrailSymbol("M", modalMass, "kg", "massa modal, deslocamento lateral máximo 1"),
                new TrailSymbol("ζ", damping, "", "amortecimento crítico"),
                new TrailSymbol("N_L", lockIn, "", "pedestres para travar a marcha (informativo, k = 300 N·s/m)"),
            },
            Value = frequency,
            Unit = "Hz",
            Norm = new NormReference("Sétra, Footbridges", "2006", "4.2"),
            Comment = frequency < LateralRiskTop
                ? $"Na faixa do caminhar: com mais de {lockIn:0} pedestres a passarela pode travar a marcha da multidão. Enrijeça de lado ou faça a análise dinâmica."
                : frequency < LateralCheckTop
                    ? "Acima da faixa de risco máximo, mas abaixo de 2,5 Hz: o 2º harmônico ainda pode excitar; a EN 1990 (A2.4.3.2) pede a verificação de conforto lateral."
                    : null,
            Verdict = new TrailVerdict(u <= 1, u),
        };
    }
}
