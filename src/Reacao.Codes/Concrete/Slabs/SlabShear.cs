namespace Reacao.Codes.Concrete.Slabs;

/// <summary>
/// Força cortante em lajes e elementos com bw ≥ 5d sem armadura transversal (ABNT NBR 6118:2023, 19.4.1):
/// VRd1 = [τRd·k·(1,2 + 40·ρ1) + 0,15·σcp]·bw·d, com τRd = 0,25·fctd, fctd = fctk,inf/γc = 0,7·fct,m/γc (8.2.5) e fck
/// limitado a 60 MPa no τRd. Unidades kN e m.
/// </summary>
public static class SlabShear
{
    /// <param name="bw">Largura (1 m para laje maciça por metro; a nervura nas nervuradas e treliçadas).</param>
    /// <param name="d">Altura útil.</param>
    /// <param name="as1">Armadura de tração ancorada além de d + ℓb,nec da seção (Figura 19.1), m².</param>
    /// <param name="sigmaCp">σcp = NSd/Ac, compressão positiva (protensão ou carga), kN/m².</param>
    /// <param name="halfBottomSteelReachesSupport">Falso quando 50 % da armadura inferior não chega ao apoio: k = 1.</param>
    public static double VRd1(double bw, double d, double as1, ConcreteDesignParameters concrete, double sigmaCp = 0,
        bool halfBottomSteelReachesSupport = true)
    {
        if (!(bw > 0 && d > 0 && as1 >= 0)) throw new ArgumentException("Exige bw e d maiores que zero e As1 não negativa.");
        var fctm = Math.Min(concrete.FckMPa, 60) is var f && f <= 50 ? 300 * Math.Pow(f, 2.0 / 3) : 2120 * Math.Log(1 + 0.1 * (Math.Min(concrete.FckMPa, 60) + 8));
        var tauRd = 0.25 * 0.7 * fctm / concrete.GammaC; // fct,m de 8.2.5 em kN/m², com fck ≤ 60 MPa
        var k = halfBottomSteelReachesSupport ? Math.Max(Math.Abs(1.6 - d), 1) : 1;
        var rho1 = Math.Min(as1 / (bw * d), 0.02);
        return (tauRd * k * (1.2 + 40 * rho1) + 0.15 * sigmaCp) * bw * d;
    }
}
