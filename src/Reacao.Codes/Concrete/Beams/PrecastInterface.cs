namespace Reacao.Codes.Concrete.Beams;

/// <summary>
/// Cisalhamento na superfície entre a peça pré-moldada e a capa, pela ABNT NBR 9062:2017, 6.3.3 e 6.3.4 (Tabela 10), para
/// superfície intencionalmente áspera (rugosidade de 0,5 cm em 3,0 cm). Unidades kN e m.
/// </summary>
public static class PrecastInterface
{
    /// <summary>fctd = fctk,inf/γc do concreto mais fraco do contato (NBR 6118:2023, 8.2.5).</summary>
    public static double Fctd(ConcreteDesignParameters concrete) => 0.7 * concrete.Fctm / concrete.GammaC;

    /// <summary>Limite de τSd: 0,25·fcd.</summary>
    public static double Limit(ConcreteDesignParameters concrete) => 0.25 * concrete.Fcd;

    /// <summary>βs e βc da Tabela 10 para a taxa de costura As/(b·s), interpolados entre 0,2 % e 0,5 %.</summary>
    public static (double Steel, double Concrete) Factors(double ratio)
    {
        var t = Math.Clamp((ratio - 0.002) / 0.003, 0, 1);
        return (0.9 * t, 0.3 + 0.3 * t);
    }

    /// <summary>τ resistente com a taxa de costura, sem o limite de 0,25·fcd.</summary>
    public static double Resistance(double ratio, ConcreteDesignParameters concrete, double fyk = 500_000) =>
        Factors(ratio) is var (s, c) ? s * Nbr6118.Fyd(fyk) * ratio + c * Fctd(concrete) : 0;

    /// <summary>Menor taxa de costura As/(b·s) para τSd; zero quando só o concreto basta (βc = 0,3).</summary>
    public static double Ratio(double tau, ConcreteDesignParameters concrete, double fyk = 500_000)
    {
        if (tau <= Resistance(0, concrete, fyk))
            return 0;
        var (low, high) = (0.002, 0.005);
        if (tau >= Resistance(high, concrete, fyk))
            return (tau - 0.6 * Fctd(concrete)) / (0.9 * Nbr6118.Fyd(fyk));
        for (var i = 0; i < 40; i++)
            (low, high) = (low + high) / 2 is var mid && Resistance(mid, concrete, fyk) < tau ? (mid, high) : (low, mid);
        return high;
    }
}
