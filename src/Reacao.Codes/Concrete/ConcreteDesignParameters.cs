namespace Reacao.Codes.Concrete;

/// <summary>
/// Parâmetros de cálculo do concreto no ELU pela ABNT NBR 6118:2023, para fck de 20 a 90 MPa. Tensões em kN/m²
/// (1 MPa = 1000 kN/m²), como no resto do núcleo; deformações adimensionais (0,0035 = 3,5 ‰).
/// <para>
/// Diagrama parábola-retângulo (item 8.2.10.1): σc = 0,85·ηc·fcd·[1 − (1 − εc/εc2)ⁿ] até εc2 e constante até εcu.
/// ηc = 1 até C40 e (40/fck)^(1/3) acima (novo em 2023). Retângulo equivalente (item 17.2.2): altura λ·x e tensão
/// αc·fcd, com αc = 0,85·ηc. Ver ADR 0130 sobre o que falta conferir no texto.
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

    /// <summary>γc da combinação (Tabela 12.1).</summary>
    public double GammaC { get; }

    /// <summary>fck em kN/m².</summary>
    public double Fck => FckMPa * MPa;

    /// <summary>fcd = fck/γc (item 12.3.3).</summary>
    public double Fcd => Fck / GammaC;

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

    /// <summary>Fator da tensão do retângulo αc = 0,85·ηc (item 17.2.2, com o ηc de 2023).</summary>
    public double AlphaC => 0.85 * EtaC;

    /// <summary>Tensão de compressão de cálculo no diagrama parábola-retângulo para a deformação <paramref name="strain"/> (encurtamento positivo).</summary>
    public double Stress(double strain)
    {
        if (strain <= 0) return 0;
        if (strain > EpsCu + 1e-12)
            throw new ArgumentOutOfRangeException(nameof(strain), strain, "Encurtamento acima de εcu: ruptura do concreto.");
        var peak = 0.85 * EtaC * Fcd;
        return strain >= EpsC2 ? peak : peak * (1 - Math.Pow(1 - strain / EpsC2, N));
    }
}
