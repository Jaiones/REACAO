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
}
