namespace Reacao.Codes.Concrete;

/// <summary>
/// Parâmetros de cálculo do concreto no ELU pela ABNT NBR 6118:2023, para fck de 20 a 90 MPa. Tensões em kN/m²
/// (1 MPa = 1000 kN/m²), como no resto do núcleo; deformações adimensionais (0,0035 = 3,5 ‰).
/// <para>
/// Diagrama parábola-retângulo (item 8.2.10.1): σc = 0,85·ηc·fcd·[1 − (1 − εc/εc2)ⁿ] até εc2 e constante até εcu.
/// ηc = 1 até C40 e (40/fck)^(1/3) acima (novo em 2023). Retângulo equivalente (item 17.2.2, alínea e): altura λ·x e
/// tensão αc·ηc·fcd, ou 0,9·αc·ηc·fcd quando a largura diminui em direção à borda comprimida. Conferido no texto de 2023.
/// </para>
/// </summary>
public sealed record ConcreteDesignParameters
{
    private const double MPa = 1000.0;

    public ConcreteDesignParameters(double fckMPa, DesignSituation situation = DesignSituation.Normal)
    {
        if (!(fckMPa >= 20 && fckMPa <= 90))
            throw new ArgumentOutOfRangeException(nameof(fckMPa), fckMPa, "A NBR 6118 cobre concretos de C20 a C90.");
        FckMPa = fckMPa;
        GammaC = Nbr6118.GammaC(situation);
    }

    public double FckMPa { get; }

    /// <summary>γc da combinação (Tabela 12.1); na estaca moldada no local, o da NBR 6122:2019, Tabela 4.</summary>
    public double GammaC { get; init; }

    /// <summary>fck em kN/m².</summary>
    public double Fck => FckMPa * MPa;

    /// <summary>fcd = fck/γc (item 12.3.3).</summary>
    public double Fcd => Fck / GammaC;

    /// <summary>fct,m em kN/m²: 0,3·fck^(2/3) até C50 e 2,12·ln[1 + 0,1·(fck + 8)] acima, fck em MPa (item 8.2.5).</summary>
    public double Fctm => MPa * (FckMPa <= 50 ? 0.3 * Math.Pow(FckMPa, 2.0 / 3) : 2.12 * Math.Log(1 + 0.1 * (FckMPa + 8)));

    /// <summary>ηc = 1 até 40 MPa e (40/fck)^(1/3) acima (item 8.2.10.1, edição 2023).</summary>
    public double EtaC => FckMPa <= 40 ? 1.0 : Math.Cbrt(40 / FckMPa);

    /// <summary>Deformação de início do patamar εc2: 2,0 ‰ até C50; 2,0 ‰ + 0,085 ‰·(fck − 50)^0,53 acima (item 8.2.10.1).</summary>
    public double EpsC2 => FckMPa <= 50 ? 0.002 : 0.002 + 0.000085 * Math.Pow(FckMPa - 50, 0.53);

    /// <summary>Deformação última εcu: 3,5 ‰ até C50; 2,6 ‰ + 35 ‰·[(90 − fck)/100]⁴ acima (item 8.2.10.1).</summary>
    public double EpsCu => FckMPa <= 50 ? 0.0035 : 0.0026 + 0.035 * Math.Pow((90 - FckMPa) / 100, 4);

    /// <summary>Expoente da parábola n: 2 até C50; 1,4 + 23,4·[(90 − fck)/100]⁴ acima (item 8.2.10.1).</summary>
    public double N => FckMPa <= 50 ? 2.0 : 1.4 + 23.4 * Math.Pow((90 - FckMPa) / 100, 4);

    /// <summary>Altura relativa do retângulo λ: 0,8 até C50; 0,8 − (fck − 50)/400 acima (item 17.2.2).</summary>
    public double Lambda => FckMPa <= 50 ? 0.8 : 0.8 - (FckMPa - 50) / 400;

    /// <summary>αc do retângulo: 0,85 até C50; 0,85·[1 − (fck − 50)/200] acima (item 17.2.2, alínea e). Não inclui ηc.</summary>
    public double AlphaC => FckMPa <= 50 ? 0.85 : 0.85 * (1 - (FckMPa - 50) / 200);

    /// <summary>
    /// Tensão constante do retângulo equivalente: αc·ηc·fcd, ou 0,9 disso quando a largura da seção, medida paralela à
    /// linha neutra, diminui da linha neutra para a borda comprimida (item 17.2.2, alínea e).
    /// </summary>
    public double RectangleStress(bool widthDecreasesTowardCompressedEdge = false) =>
        (widthDecreasesTowardCompressedEdge ? 0.9 : 1.0) * AlphaC * EtaC * Fcd;

    /// <summary>Tensão de compressão de cálculo no diagrama parábola-retângulo para a deformação <paramref name="strain"/> (encurtamento positivo).</summary>
    public double Stress(double strain)
    {
        if (strain <= 0) return 0;
        if (strain > EpsCu + 1e-12)
            throw new ArgumentOutOfRangeException(nameof(strain), strain, "Encurtamento acima de εcu: ruptura do concreto.");
        var peak = 0.85 * EtaC * Fcd;
        if (strain >= EpsC2) return peak;
        var r = 1 - strain / EpsC2;
        return peak * (1 - (FckMPa <= 50 ? r * r : Math.Pow(r, N))); // expoente 2 até C50: sem Pow, que pesava nas fibras
    }
}
