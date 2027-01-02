using Reacao.Codes.Concrete.Beams;

namespace Reacao.Codes.Concrete;

/// <summary>
/// Peça pré-moldada solta, no saque, no transporte e na montagem (ABNT NBR 9062:2017, 5.3.2): peso próprio com γf = 1,3 e βa = 1,3, suspensa ou
/// apoiada em dois pontos à mesma distância das pontas; o pilar também é levantado por um ponto só, com o pé no chão. Unidades kN e m.
/// </summary>
public static class LoosePiece
{
    /// <summary>γf da análise estática equivalente (5.3.2.1).</summary>
    public const double LoadFactor = 1.3;

    /// <summary>βa do saque, do transporte desfavorável e da montagem (5.3.2.2). O 1,4 da fôrma difícil e o valor menor da peça acima de 300 kN não são usados.</summary>
    public const double Amplification = 1.3;

    /// <summary>βa do transporte com o peso a favor (5.3.2.2): aqui, o dos balanços, que aliviam o vão, ou o do vão, que alivia os balanços.</summary>
    public const double Favorable = 0.8;

    /// <summary>βa do dispositivo de içamento (5.3.2.2).</summary>
    public const double Device = 3;

    /// <summary>Menor f_ck da peça de concreto armado no saque, MPa (8.2.2.2).</summary>
    public const double LeastEarlyFck = 15;

    /// <summary>Momentos de cálculo (positivo e negativo, os dois ≥ 0) em x, com os pontos a <paramref name="a"/> das pontas.</summary>
    /// <param name="g">Peso próprio característico, kN/m.</param>
    /// <param name="tilted">Também com um ponto só, a <paramref name="a"/> do topo (x = L), e o pé apoiado (x = 0).</param>
    public static (double Positive, double Negative) Moments(double length, double g, double a, double x, bool tilted)
    {
        if (!(length > 0) || !(a >= 0) || a >= length / 2)
            throw new ArgumentOutOfRangeException(nameof(a), "Os pontos de içamento ficam entre a ponta e o meio da peça.");
        var (heavy, light) = (LoadFactor * Amplification * g, LoadFactor * Favorable * g);
        double positive, negative;
        if (x <= a || x >= length - a)
        {
            var arm = Math.Min(x, length - x);
            (positive, negative) = (0, heavy * arm * arm / 2);
        }
        else
        {
            var span = (x - a) * (length - a - x) / 2;
            (positive, negative) = (Math.Max(0, heavy * span - light * a * a / 2), Math.Max(0, heavy * a * a / 2 - light * span));
        }

        if (tilted)
        {
            var foot = heavy * length * (length / 2 - a) / (length - a);
            var m = x <= length - a ? foot * x - heavy * x * x / 2 : -heavy * (length - x) * (length - x) / 2;
            (positive, negative) = (Math.Max(positive, m), Math.Max(negative, -m));
        }

        return (positive, negative);
    }

    /// <summary>Força vertical de cálculo no ponto mais carregado, com o βa dos dispositivos, kN.</summary>
    public static double DeviceForce(double length, double g, double a, bool tilted) =>
        LoadFactor * Device * g * length * (tilted ? Math.Max(0.5, length / 2 / (length - a)) : 0.5);

    /// <summary>
    /// Momento resistente de seção retangular só com a armadura tracionada, na tensão <paramref name="stress"/> (kN/m²) e com o concreto do
    /// saque (f_ck em MPa); a linha neutra para em 0,45·d.
    /// </summary>
    public static double Resistance(double steel, double b, double d, double earlyFck, double stress)
    {
        var block = 0.85 * 0.8 * b * earlyFck * 1000 / 1.4;
        var x = Math.Min(steel * stress / block, 0.45 * d);
        return block * x * (d - 0.4 * x);
    }

    /// <summary>Momento resistente da seção sem armadura na face tracionada, a 0,85·fctk,inf/γc com γc = 1,2·1,4 (NBR 6118:2023, 24.5.2.1 e 24.5.2.2).</summary>
    public static double PlainResistance(double b, double h, double earlyFck) => b * h * h / 6 * 0.85 * 0.7 * 0.3 * Math.Pow(earlyFck, 2.0 / 3) * 1000 / 1.68;

    /// <summary>
    /// Distância das pontas que menos aproveita a peça, entre 5 % e 35 % do comprimento, em múltiplos de 5 cm; <paramref name="use"/> dá o
    /// aproveitamento para cada uma.
    /// </summary>
    public static double Best(double length, Func<double, double> use)
    {
        ArgumentNullException.ThrowIfNull(use);
        var (first, last) = ((int)Math.Ceiling(length / 20 / 0.05), (int)Math.Floor(0.35 * length / 0.05));
        return last < first ? 0.2 * length : 0.05 * Enumerable.Range(first, last - first + 1).MinBy(i => use(0.05 * i));
    }

    /// <summary>fct,m no saque, kN/m² (NBR 6118:2023, 8.2.5).</summary>
    public static double EarlyFctm(double earlyFck) => 1000 * (earlyFck <= 50 ? 0.3 * Math.Pow(earlyFck, 2.0 / 3) : 2.12 * Math.Log(1 + 0.1 * (earlyFck + 8)));

    /// <summary>Maior cortante de cálculo da peça nas mesmas posições de <see cref="Moments"/>, kN.</summary>
    public static double Shear(double length, double g, double a, bool tilted)
    {
        var heavy = LoadFactor * Amplification * g;
        var v = heavy * Math.Max(a, length / 2 - a);
        if (!tilted)
            return v;
        // Um ponto só: no pé, e dos dois lados do ponto.
        var point = heavy * length * (length / 2) / (length - a);
        return new[] { v, heavy * length - point, point - heavy * a }.Max();
    }

    /// <summary>
    /// Cortante resistente no modelo I com o concreto do saque e os estribos da peça (NBR 6118:2023, 17.4.2.2): a menor entre VRd2 e
    /// Vc0 + Vsw, com fywd até 435 MPa, kN.
    /// </summary>
    /// <param name="hoops">Asw/s dos estribos, m²/m.</param>
    public static double ShearStrength(double b, double d, double hoops, double earlyFck) => Math.Min(
        0.27 * (1 - earlyFck / 250) * earlyFck * 1000 / 1.4 * b * d,
        0.6 * 0.7 * EarlyFctm(earlyFck) / 1.4 * b * d + 0.9 * d * hoops * 435_000);

    /// <summary>
    /// Fissuração no saque: o momento que fissura a seção retangular, 1,5·fctk,inf·b·h²/6 (17.3.1), e a abertura característica com o
    /// fct,m do saque (17.3.3.2), m; infinita sem barras na face tracionada.
    /// </summary>
    /// <param name="ms">Momento de serviço com βa, sem γf, kN·m.</param>
    public static (double Cracking, double Width) Cracks(double ms, double steel, double diameter, double b, double h, double d, double earlyFck)
    {
        var fctm = EarlyFctm(earlyFck);
        var cracking = 1.5 * 0.7 * fctm * b * h * h / 6;
        if (!(steel > 0))
            return (cracking, double.PositiveInfinity);
        var c20 = new ConcreteDesignParameters(20);
        var w = BeamCracking.Width(diameter, BeamCracking.SteelStress(b, d, steel, ms), steel / (b * Math.Min(h - d + 7.5 * diameter, h / 2)), c20);
        return (cracking, Math.Min(w.W1 * c20.Fctm / fctm, w.W2));
    }

    /// <summary>
    /// Alça em U de barra lisa de aço ASTM A36 (fy = 250 MPa), φ 10 a 25 (NBR 9062:2017, 5.3.3.6), uma por ponto: cada perna leva metade da
    /// força do cabo e ancora com gancho (NBR 6118:2023, 9.4.2.1 e 9.4.2.5). A dobra reduz a resistência: 1,0 até φ 12,5, 0,95 no φ 16
    /// e 0,9 no φ 20 (El Debs, Concreto pré-moldado, 2000, Tabela 3.9); o 0,83 do φ 25 prolonga a tabela. Nulo se nem o φ 25 basta.
    /// </summary>
    /// <param name="vertical">Força vertical de cálculo no ponto, com βa = 3, kN (<see cref="DeviceForce"/>).</param>
    /// <param name="angle">Ângulo do cabo com a peça, graus, no mínimo 45 (5.3.3.2).</param>
    public static LiftingLoop? Loop(double vertical, double angle, double earlyFck)
    {
        if (!(angle >= 45 && angle <= 90))
            throw new ArgumentOutOfRangeException(nameof(angle), "O cabo forma com a peça um ângulo de 45° a 90° (NBR 9062, 5.3.3.2).");
        const double fyd = 250_000 / 1.15;
        var leg = vertical / Math.Sin(angle * Math.PI / 180) / 2;
        var fbd = 0.7 * EarlyFctm(earlyFck) / 1.4; // barra lisa: η1 = 1
        foreach (var (phi, bend) in new[] { (0.010, 1.0), (0.0125, 1.0), (0.016, 0.95), (0.020, 0.90), (0.025, 0.83) })
        {
            var strength = bend * fyd * Math.PI * phi * phi / 4;
            if (leg > strength)
                continue;
            var basic = Math.Max(phi / 4 * fyd / fbd, 25 * phi);
            return new(phi, leg, strength, new[] { 0.7 * basic * leg * bend / strength, 0.3 * basic, 10 * phi, 0.10 }.Max());
        }

        return null;
    }
}

/// <summary>Alça de içamento escolhida.</summary>
/// <param name="Diameter">φ, m.</param>
/// <param name="Leg">Força de cálculo em cada perna, kN.</param>
/// <param name="Strength">Força que a perna resiste, com a redução da dobra, kN.</param>
/// <param name="Anchorage">Comprimento de cada perna dentro do concreto, com gancho, m.</param>
public sealed record LiftingLoop(double Diameter, double Leg, double Strength, double Anchorage);
