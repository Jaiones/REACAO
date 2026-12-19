namespace Reacao.Codes.Concrete.Columns;

/// <summary>Método aproximado dos efeitos locais de 2ª ordem (15.8.3.3).</summary>
public enum SecondOrderMethod
{
    /// <summary>Pilar-padrão com curvatura aproximada (15.8.3.3.2).</summary>
    Curvature,

    /// <summary>Pilar-padrão com rigidez κ aproximada, fórmula direta de dimensionamento (15.8.3.3.3).</summary>
    Kappa,
}

/// <summary>Momento total de cálculo numa direção do pilar. Momentos em kN·m.</summary>
/// <param name="Lambda">Índice de esbeltez λ = ℓe/i.</param>
/// <param name="Lambda1">Esbeltez-limite λ1 (15.8.2), entre 35 e 90.</param>
/// <param name="AlphaB">αb usado (15.8.2).</param>
/// <param name="M1dMin">Momento mínimo de 1ª ordem Nd·(0,015 + 0,03·h) (11.3.3.4.3).</param>
/// <param name="M1dA">Momento de 1ª ordem de cálculo adotado: o maior das extremidades, nunca menor que M1d,mín.</param>
/// <param name="MdTotal">Momento total máximo (1ª + 2ª ordem local), já ≥ M1d,A.</param>
/// <param name="SecondOrderConsidered">λ &gt; λ1: o efeito local de 2ª ordem entrou no cálculo.</param>
public sealed record ColumnMoment(double Lambda, double Lambda1, double AlphaB, double M1dMin, double M1dA, double MdTotal,
    bool SecondOrderConsidered);

/// <summary>
/// Efeitos locais de 2ª ordem em pilar de seção retangular, numa direção, pela ABNT NBR 6118:2023: momento mínimo
/// (11.3.3.4.3), dispensa por λ1 com αb (15.8.2) e pilar-padrão com curvatura ou rigidez κ aproximadas (15.8.3.3.2 e
/// 15.8.3.3.3), válidos até λ = 90. Para flexão composta oblíqua, chame nas duas direções (15.8.3.3.5).
/// Coeficiente γn de pilares finos (Tabela 13.1) à parte, em <see cref="GammaN"/>. Unidades kN e m.
/// shortcut: λ &gt; 90 (fluência, 15.8.4) e λ &gt; 140 (método geral) recusados; entram com o pilar-padrão com M, N, 1/r.
/// </summary>
public static class ColumnSecondOrder
{
    /// <summary>γn da Tabela 13.1: 1,95 − 0,05·b (b em cm) para 14 ≤ b &lt; 19 cm; 1 a partir de 19 cm.</summary>
    /// <param name="b">Menor dimensão da seção, m.</param>
    public static double GammaN(double b)
    {
        if (b < 0.14 - 1e-9) throw new ArgumentOutOfRangeException(nameof(b), b, "Pilar com menor dimensão abaixo de 14 cm (13.2.3).");
        return b >= 0.19 ? 1.0 : 1.95 - 5 * b;
    }

    /// <summary>M1d,mín = Nd·(0,015 + 0,03·h), h em m (11.3.3.4.3).</summary>
    public static double MinimumMoment(double nd, double h) => Math.Abs(nd) * (0.015 + 0.03 * h);

    /// <summary>
    /// αb de pilar biapoiado sem cargas transversais: 0,60 + 0,40·MB/MA entre 0,40 e 1,0 (15.8.2 a). MA é o momento de
    /// extremidade de maior valor absoluto; os dois com o mesmo sinal quando tracionam a mesma face.
    /// </summary>
    public static double AlphaB(double m1, double m2)
    {
        var (ma, mb) = Math.Abs(m1) >= Math.Abs(m2) ? (m1, m2) : (m2, m1);
        return ma == 0 ? 1.0 : Math.Clamp(0.6 + 0.4 * mb / ma, 0.4, 1.0);
    }

    /// <summary>λ1 = (25 + 12,5·e1/h)/αb, entre 35 e 90 (15.8.2).</summary>
    public static double Lambda1(double e1OverH, double alphaB) => Math.Clamp((25 + 12.5 * e1OverH) / alphaB, 35, 90);

    /// <summary>
    /// Excentricidade adicional de fluência (15.8.4): ecc = (Msg/Nsg + ea)·(e^(φ·Nsg/(Ne − Nsg)) − 1), com
    /// Ne = 10·Eci·Ic/ℓe². Msg e Nsg da combinação quase permanente; soma-se a e1 como efeito imediato. Obrigatória com
    /// λ &gt; 90, onde o momento total exige o pilar-padrão com diagramas M, N, 1/r (15.8.3.3.4).
    /// </summary>
    /// <param name="eci">Módulo tangente inicial Eci, kN/m² (8.2.8).</param>
    /// <param name="ic">Inércia da seção bruta, m⁴.</param>
    /// <param name="ea">Excentricidade das imperfeições locais (11.3.3.4.2), m.</param>
    /// <param name="phi">Coeficiente de fluência φ.</param>
    public static double CreepEccentricity(double msg, double nsg, double ea, double phi, double eci, double ic, double le)
    {
        nsg = Math.Abs(nsg);
        var ne = 10 * eci * ic / (le * le);
        if (!(nsg > 0 && nsg < ne)) throw new ArgumentException("Exige 0 < Nsg < Ne = 10·Eci·Ic/ℓe².");
        return (Math.Abs(msg) / nsg + ea) * (Math.Exp(phi * nsg / (ne - nsg)) - 1);
    }

    /// <param name="b">Largura da seção, perpendicular à direção estudada, m.</param>
    /// <param name="h">Altura da seção na direção estudada, m.</param>
    /// <param name="le">Comprimento equivalente ℓe (15.6); pilar em balanço: 2·ℓ.</param>
    /// <param name="nd">Força normal de compressão de cálculo, kN (valor absoluto).</param>
    /// <param name="m1dTop">Momento de 1ª ordem de cálculo numa extremidade, com sinal (mesma face = mesmo sinal).</param>
    /// <param name="m1dBottom">Momento na outra extremidade.</param>
    /// <param name="alphaBIsOne">
    /// Pilar em balanço ou com cargas transversais significativas ao longo da altura: αb = 1 (15.8.2 b e c).
    /// </param>
    public static ColumnMoment Design(double b, double h, double le, double nd, double m1dTop, double m1dBottom,
        ConcreteDesignParameters concrete, SecondOrderMethod method = SecondOrderMethod.Curvature, bool alphaBIsOne = false)
    {
        if (!(b > 0 && h > 0 && le > 0)) throw new ArgumentException("Exige b, h e ℓe maiores que zero.");
        nd = Math.Abs(nd);
        if (nd == 0) throw new ArgumentException("Exige força normal de compressão.", nameof(nd));
        var lambda = le * Math.Sqrt(12) / h;
        if (lambda > 90)
            throw new ArgumentOutOfRangeException(nameof(le), lambda, "λ > 90: os métodos aproximados exigem a fluência (15.8.4), ainda fora.");

        var mMin = MinimumMoment(nd, h);
        var mA = Math.Max(Math.Abs(m1dTop), Math.Abs(m1dBottom));
        double alphaB, m1dA;
        if (mA < mMin)
        {
            (alphaB, m1dA) = (1.0, mMin);  // 15.8.2 d
        }
        else
        {
            alphaB = alphaBIsOne ? 1.0 : AlphaB(m1dTop, m1dBottom);
            m1dA = mA;
        }

        var lambda1 = Lambda1(m1dA / nd / h, alphaB);
        if (lambda <= lambda1)
            return new ColumnMoment(lambda, lambda1, alphaB, mMin, m1dA, m1dA, false);

        double mTot;
        if (method == SecondOrderMethod.Curvature)
        {
            var nu = nd / (b * h * concrete.Fcd);
            var curvature = Math.Min(0.005 / (h * (nu + 0.5)), 0.005 / h);
            mTot = alphaB * m1dA + nd * le * le / 10 * curvature;
        }
        else
        {
            var qa = 5 * h;
            var qb = h * h * nd - nd * le * le / 320 - 5 * h * alphaB * m1dA;
            var qc = -nd * h * h * alphaB * m1dA;
            mTot = (-qb + Math.Sqrt(qb * qb - 4 * qa * qc)) / (2 * qa);
        }

        return new ColumnMoment(lambda, lambda1, alphaB, mMin, m1dA, Math.Max(mTot, m1dA), true);
    }
}
