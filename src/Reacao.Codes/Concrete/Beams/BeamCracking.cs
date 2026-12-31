using Reacao.Catalogs.Materials;

namespace Reacao.Codes.Concrete.Beams;

/// <summary>Abertura característica de fissuras, em m: wk é a menor das duas expressões de 17.3.3.2.</summary>
/// <param name="Wk">Valor característico, min(W1, W2).</param>
/// <param name="W1">φ/(12,5·η1)·(σs/Es)·(3·σs/fctm).</param>
/// <param name="W2">φ/(12,5·η1)·(σs/Es)·(4/ρr + 45).</param>
public sealed record CrackWidth(double Wk, double W1, double W2);

/// <summary>
/// Fissuração de vigas de concreto armado pela ABNT NBR 6118:2023: abertura característica wk (17.3.3.2), tensão na
/// armadura no estádio II com αe = 15, limites do ELS-W da Tabela 13.4 e controle sem cálculo de wk pela Tabela 17.2
/// (17.3.3.3). η1 da Tabela 8.2 (CA-50 = 2,25; CA-25 e CA-60 = 1,00, edição 2023). Unidades kN e m; Es = 210 GPa.
/// shortcut: só concreto armado (sem armadura ativa) e seção retangular no estádio II; a área de envolvimento Acr
/// (7,5·φ em volta da barra, Figura 17.4) e a combinação frequente vêm de quem chama.
/// </summary>
public static class BeamCracking
{
    private const double Es = 210e6;
    private const double AlphaE = 15;

    /// <summary>η1 da Tabela 8.2 pelo fyk em kN/m²: 2,25 para CA-50 e 1,00 para CA-25 e CA-60.</summary>
    public static double Eta1(double fyk) => fyk == 500_000 ? 2.25 : 1.0;

    /// <param name="diameter">φi da barra, m.</param>
    /// <param name="steelStress">σsi no estádio II, kN/m² (ver <see cref="SteelStress"/>).</param>
    /// <param name="rhoR">ρri = As,i/Acri, com Acri o retângulo até 7,5·φi do eixo da barra (Figura 17.4).</param>
    /// <param name="eta1">η1 da Tabela 8.2; sem ele, o do aço da bitola (φ 5 = CA-60 = 1,00).</param>
    public static CrackWidth Width(double diameter, double steelStress, double rhoR, ConcreteDesignParameters concrete,
        double? eta1 = null)
    {
        if (!(diameter > 0 && rhoR > 0 && !(eta1 <= 0)))
            throw new ArgumentException("Exige φ, ρr e η1 maiores que zero.");
        var s = Math.Max(steelStress, 0);
        var k = diameter / (12.5 * (eta1 ?? Eta1(ReinforcingSteels.Of(diameter).Fyk))) * s / Es;
        var w1 = k * 3 * s / concrete.Fctm;
        var w2 = k * (4 / rhoR + 45);
        return new CrackWidth(Math.Min(w1, w2), w1, w2);
    }

    /// <summary>
    /// σs no estádio II de seção retangular com αe = 15 (17.3.3.2): linha neutra de b·x²/2 + αe·As'·(x − d') =
    /// αe·As·(d − x) e σs = αe·M·(d − x)/III. M é o momento da combinação frequente, kN·m.
    /// </summary>
    public static double SteelStress(double bw, double d, double As, double m, double asCompression = 0, double dCompression = 0)
    {
        if (!(bw > 0 && d > 0 && As > 0))
            throw new ArgumentException("Exige bw, d e As maiores que zero.");
        var b1 = AlphaE * (As + asCompression);
        var c0 = -AlphaE * (As * d + asCompression * dCompression);
        var x = (-b1 + Math.Sqrt(b1 * b1 - 2 * bw * c0)) / bw;
        var iII = bw * x * x * x / 3 + AlphaE * As * (d - x) * (d - x)
            + AlphaE * asCompression * (x - dCompression) * (x - dCompression);
        return AlphaE * Math.Abs(m) * (d - x) / iII;
    }

    /// <summary>Limite de wk do ELS-W para concreto armado (Tabela 13.4), m: CAA I 0,4 mm; II e III 0,3 mm; IV 0,2 mm.</summary>
    public static double Limit(ExposureClass exposure) => exposure switch
    {
        ExposureClass.I => 0.4e-3,
        ExposureClass.IV => 0.2e-3,
        _ => 0.3e-3,
    };

    private static readonly (double StressMPa, double DiameterMm, double SpacingCm)[] Table172 =
    [
        (160, 32, 30), (200, 25, 25), (240, 20, 20), (280, 16, 15), (320, 12.5, 10), (360, 10, 5), (400, 8, double.NaN),
    ];

    /// <summary>
    /// Diâmetro e espaçamento máximos que dispensam o cálculo de wk em concreto armado (Tabela 17.2), em m, pela linha
    /// de tensão igual ou imediatamente acima de σs (a favor da segurança, sem interpolar). Espaçamento NaN quando a
    /// tabela não dá valor; null acima de 400 MPa, quando é preciso calcular wk.
    /// </summary>
    public static (double MaxDiameter, double MaxSpacing)? WithoutWidthCheck(double steelStress)
    {
        foreach (var (s, phi, sp) in Table172)
            if (steelStress <= s * 1000)
                return (phi / 1000, sp / 100);
        return null;
    }
}
