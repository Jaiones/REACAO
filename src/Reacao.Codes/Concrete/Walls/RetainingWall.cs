using Reacao.Codes.Concrete.Beams;

namespace Reacao.Codes.Concrete.Walls;

/// <summary>Muro de arrimo em balanço (perfil em L invertido ou T), por metro de muro, kN e m.</summary>
/// <param name="Height">Altura do fuste acima da base (= altura de terra contida acima da base), m.</param>
/// <param name="Stem">Espessura do fuste, m (constante).</param>
/// <param name="Toe">Ponta: base à frente do fuste, m.</param>
/// <param name="Heel">Talão: base atrás do fuste, sob a terra, m.</param>
/// <param name="BaseThickness">Espessura da base, m.</param>
public sealed record RetainingWallGeometry(double Height, double Stem, double Toe, double Heel, double BaseThickness)
{
    public double Width => Toe + Stem + Heel;

    public double TotalHeight => Height + BaseThickness;
}

/// <summary>Solo contido e de apoio. Atrito em graus; pesos em kN/m³; sobrecarga em kN/m²; tensão admissível em kPa.</summary>
public sealed record RetainingSoil(double UnitWeight, double FrictionAngle, double BaseFriction, double AllowablePressure, double Surcharge = 0);

/// <summary>Resultado do muro: fatores de segurança, pressões na base e armadura do fuste.</summary>
/// <param name="Ka">Coeficiente de empuxo ativo de Rankine.</param>
/// <param name="Overturning">Fator de segurança ao tombamento em torno da ponta.</param>
/// <param name="Sliding">Fator de segurança ao deslizamento (atrito da base, sem empuxo passivo).</param>
/// <param name="MaxPressure">Maior pressão na base, kPa (∞ se a resultante sai da base).</param>
/// <param name="StemMd">Momento de cálculo no pé do fuste, kN·m/m.</param>
/// <param name="StemSteel">Armadura vertical do fuste na face da terra, m²/m.</param>
public sealed record RetainingWallResult(double Ka, double Overturning, double Sliding, double MaxPressure, double StemMd, double StemSteel)
{
    /// <summary>Tombamento ≥ 2,0 e deslizamento ≥ 1,5 (prática da NBR 11682); a pressão fica com quem chama.</summary>
    public bool StabilityOk => Overturning >= 2.0 && Sliding >= 1.5;
}

/// <summary>
/// Muro de arrimo de concreto em balanço com empuxo ativo de Rankine (Ka = tg²(45° − φ/2), terrapleno horizontal,
/// parede lisa) e sobrecarga uniforme: empuxos ½·Ka·γ·H² a H/3 e Ka·q·H a H/2 na altura total. Estabilidade com os pesos
/// do fuste, da base e da terra sobre o talão (a sobrecarga sobre o talão não ajuda, a favor da segurança): tombamento
/// pelos momentos em torno da ponta, deslizamento pelo atrito μ·ΣV/ΣH e pressão na base com a resultante (trapézio
/// ou triângulo, como na sapata). Fuste como balanço engastado na base, γf = 1,4, flexão pelo 17.2.2.
/// Fatores mínimos de prática (ABNT NBR 11682, muros): 2,0 ao tombamento e 1,5 ao deslizamento; ficam no critério.
/// shortcut: ponta e talão não são dimensionados nem a terra à frente (empuxo passivo) entra; fazer com a tela de muros.
/// </summary>
public static class RetainingWall
{
    public const double ConcreteUnitWeight = 25;

    public static RetainingWallResult Check(RetainingWallGeometry g, RetainingSoil soil, ConcreteDesignParameters concrete,
        double cover = 0.04, double gammaF = 1.4)
    {
        if (!(g.Height > 0 && g.Stem > cover && g.Toe >= 0 && g.Heel >= 0 && g.BaseThickness > 0 && soil.UnitWeight > 0
              && soil.FrictionAngle is > 0 and < 90 && soil.BaseFriction > 0 && soil.AllowablePressure > 0 && soil.Surcharge >= 0))
            throw new ArgumentException("Exige medidas e propriedades do solo maiores que zero (φ entre 0 e 90°).");
        var ka = Math.Pow(Math.Tan((45 - soil.FrictionAngle / 2) * Math.PI / 180), 2);
        var (ht, gs, q) = (g.TotalHeight, soil.UnitWeight, soil.Surcharge);
        var (pa, pq) = (ka * gs * ht * ht / 2, ka * q * ht);
        var mo = pa * ht / 3 + pq * ht / 2;

        var stem = ConcreteUnitWeight * g.Stem * g.Height;
        var slab = ConcreteUnitWeight * g.Width * g.BaseThickness;
        var earth = gs * g.Height * g.Heel;
        var v = stem + slab + earth;
        var mr = stem * (g.Toe + g.Stem / 2) + slab * g.Width / 2 + earth * (g.Toe + g.Stem + g.Heel / 2);

        var e = g.Width / 2 - (mr - mo) / v;
        var pressure = Math.Abs(e) <= g.Width / 6
            ? v / g.Width * (1 + 6 * Math.Abs(e) / g.Width)
            : Math.Abs(e) < g.Width / 2 ? 2 * v / (3 * (g.Width / 2 - Math.Abs(e))) : double.PositiveInfinity;

        var md = gammaF * (ka * gs * Math.Pow(g.Height, 3) / 6 + ka * q * g.Height * g.Height / 2);
        var d = g.Stem - cover - 0.005;
        var steel = RectangularBeamFlexure.Design(1, g.Stem, d, g.Stem - d, md, concrete).As;
        return new RetainingWallResult(ka, mr / mo, soil.BaseFriction * v / (pa + pq), pressure, md, steel);
    }
}
