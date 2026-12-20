namespace Reacao.Codes.Concrete.Foundations;

/// <summary>Sapata de divisa com viga alavanca: dimensões e esforços (kN, m).</summary>
/// <param name="Width">Largura b da sapata, perpendicular à viga alavanca.</param>
/// <param name="Eccentricity">e, do eixo do pilar de divisa ao centro da sapata.</param>
/// <param name="EdgeReaction">R1 = N1·ℓ/(ℓ − e), reação do solo na sapata de divisa.</param>
/// <param name="Relief">ΔN = R1 − N1, que a viga alavanca tira do pilar interno (e a cortante da viga).</param>
/// <param name="BeamMoment">Maior momento da viga alavanca, N1·e, no centro da sapata (tração em cima).</param>
public sealed record EdgeFootingResult(double Width, double Eccentricity, double EdgeReaction, double Relief, double BeamMoment);

/// <summary>Sapata associada de dois pilares com pressão uniforme, como viga invertida (kN, m).</summary>
/// <param name="Start">Início da sapata no eixo que liga os pilares.</param>
/// <param name="Width">Largura B para a pressão admissível.</param>
/// <param name="LineLoad">Pressão do solo por metro de sapata, q = (N1 + N2)/L.</param>
/// <param name="MaxPositive">Maior momento com tração embaixo (balanços), kN·m.</param>
/// <param name="MaxNegative">Maior momento com tração em cima (entre os pilares), kN·m, negativo.</param>
/// <param name="MaxShear">Maior cortante, kN.</param>
public sealed record CombinedFootingResult(double Start, double Width, double LineLoad, double MaxPositive, double MaxNegative, double MaxShear);

/// <summary>
/// Sapatas que não ficam centradas no pilar (22.6, com o equilíbrio usual da viga alavanca e da viga invertida):
/// sapata de divisa com viga alavanca e sapata associada de dois pilares com o centro na resultante. A armadura sai
/// das funções de viga e de sapata rígida.
/// </summary>
public static class AssociatedFootings
{
    /// <summary>
    /// Sapata de divisa: o pilar de divisa (carga <paramref name="n1"/>) fica fora do centro da sapata e a viga alavanca,
    /// apoiada no pilar interno a <paramref name="span"/> do eixo do de divisa, equilibra a excentricidade.
    /// </summary>
    /// <param name="length">Dimensão a da sapata ao longo da viga, escolhida por quem projeta.</param>
    /// <param name="columnSide">Lado do pilar de divisa ao longo da viga.</param>
    /// <param name="gap">Folga entre a face do pilar e a divisa (pode ser zero).</param>
    /// <param name="soilPressure">Tensão admissível do solo, kN/m².</param>
    public static EdgeFootingResult Edge(double n1, double span, double length, double columnSide, double gap, double soilPressure)
    {
        if (!(n1 > 0 && span > 0 && columnSide > 0 && gap >= 0 && soilPressure > 0 && length >= columnSide + gap))
            throw new ArgumentException("Exige N1, ℓ, lado do pilar e σadm maiores que zero e a ≥ lado + folga.");
        var e = length / 2 - gap - columnSide / 2;
        if (e >= span) throw new ArgumentException("A excentricidade passa do vão da viga alavanca.");
        var r1 = n1 * span / (span - e);
        return new EdgeFootingResult(r1 / (soilPressure * length), e, r1, r1 - n1, n1 * e);
    }

    /// <summary>
    /// Sapata associada: pilares nas posições <paramref name="x1"/> e <paramref name="x2"/> do eixo, sapata de comprimento
    /// <paramref name="length"/> centrada na resultante para a pressão ficar uniforme; momentos e cortantes da sapata
    /// como viga com a pressão para cima e os pilares como cargas concentradas.
    /// </summary>
    public static CombinedFootingResult Combined(double n1, double x1, double n2, double x2, double length, double soilPressure)
    {
        if (!(n1 > 0 && n2 > 0 && x2 > x1 && length > x2 - x1 && soilPressure > 0))
            throw new ArgumentException("Exige N1 e N2 maiores que zero, x2 > x1, L maior que a distância entre pilares e σadm > 0.");
        var n = n1 + n2;
        var start = (n1 * x1 + n2 * x2) / n - length / 2;
        if (start > x1 || start + length < x2) throw new ArgumentException("Com esse comprimento a sapata não alcança os dois pilares.");
        var q = n / length;
        double Moment(double x) => q * (x - start) * (x - start) / 2 - (x > x1 ? n1 * (x - x1) : 0) - (x > x2 ? n2 * (x - x2) : 0);
        // Cortante logo antes (sem a carga do ponto) e logo depois de x.
        double Before(double x) => q * (x - start) - (x > x1 ? n1 : 0) - (x > x2 ? n2 : 0);
        double After(double x) => q * (x - start) - (x >= x1 ? n1 : 0) - (x >= x2 ? n2 : 0);
        // Extremos: nos pilares e onde a cortante zera entre eles.
        var zero = start + n1 / q;
        var points = new[] { x1, x2, Math.Clamp(zero, x1, x2) };
        var moments = points.Select(Moment).ToArray();
        var shears = new[] { Before(x1), After(x1), Before(x2), After(x2) }.Select(Math.Abs);
        return new CombinedFootingResult(start, n / (soilPressure * length), q, Math.Max(moments.Max(), 0), Math.Min(moments.Min(), 0), shears.Max());
    }
}
