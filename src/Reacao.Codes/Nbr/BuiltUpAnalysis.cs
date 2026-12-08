using Reacao.Codes.Trail;
using static Reacao.Codes.Nbr.Nbr8800Compression;

namespace Reacao.Codes.Nbr;

/// <summary>
/// Barras compostas fora de 5.3.6.2 (5.3.6.4): a força de flambagem vem de procedimento aceito, aqui o de coluna com
/// deformação por cisalhamento de Timoshenko e Gere (1961, seção 2.18): N_e = N_e0/(1 + N_e0·γ1), com γ1 a rotação
/// por unidade de força cortante do painel de presilhas ou do treliçado. Unidades: kN e m.
/// </summary>
public static class BuiltUpAnalysis
{
    /// <summary>
    /// Flexibilidade ao cisalhamento de coluna com presilhas (chapas) no plano: γ1 = a²/(24·E·I1) + a·b/(12·E·I_b), com a
    /// o espaçamento entre presilhas, b a distância entre os eixos dos perfis, I1 a inércia de um perfil em relação ao
    /// próprio eixo paralelo às presilhas e I_b a soma das inércias das presilhas de um nível no plano.
    /// </summary>
    public static double BattenFlexibility(double spacing, double chordDistance, double chordInertia, double battenInertia, double e = 200e6)
    {
        Nbr8800.Positive(spacing, chordDistance, chordInertia, battenInertia, e);
        return spacing * spacing / (24 * e * chordInertia) + spacing * chordDistance / (12 * e * battenInertia);
    }

    /// <summary>
    /// Flexibilidade ao cisalhamento de coluna treliçada com diagonais simples: γ1 = 1/(n·E·A_d·sin²φ·cos φ), com φ o
    /// ângulo entre a diagonal e o eixo da barra e n os planos de treliçado; com montantes, soma-se b/(a·n·E·A_m).
    /// </summary>
    /// <param name="diagonalArea">A_d de uma diagonal.</param>
    /// <param name="angle">φ entre a diagonal e o eixo da barra (rad).</param>
    /// <param name="planes">Planos de treliçado (2 nas colunas usuais).</param>
    /// <param name="e">E.</param>
    /// <param name="postArea">A_m dos montantes (0 sem montantes).</param>
    /// <param name="panel">a, comprimento do painel (só com montantes).</param>
    /// <param name="chordDistance">b, distância entre os eixos dos perfis (só com montantes).</param>
    public static double LacingFlexibility(double diagonalArea, double angle, int planes = 2, double e = 200e6, double postArea = 0, double panel = 0, double chordDistance = 0)
    {
        Nbr8800.Positive(diagonalArea, angle, planes, e);
        var sin = Math.Sin(angle);
        var value = 1 / (planes * e * diagonalArea * sin * sin * Math.Cos(angle));
        if (postArea > 0)
        {
            Nbr8800.Positive(panel, chordDistance);
            value += chordDistance / (panel * planes * e * postArea);
        }

        return value;
    }

    /// <summary>N_e = N_e0/(1 + N_e0·γ1): flambagem por flexão com a deformação por cisalhamento do enlace (5.3.6.4).</summary>
    /// <param name="rigidForce">N_e0 da barra como seção cheia em relação ao eixo livre (kN).</param>
    /// <param name="flexibility">γ1 (1/kN).</param>
    public static CalcStep ShearFlexible(double rigidForce, double flexibility)
    {
        Nbr8800.Positive(rigidForce);
        if (flexibility < 0)
            throw new ArgumentOutOfRangeException(nameof(flexibility));
        var ne = rigidForce / (1 + rigidForce * flexibility);
        return new CalcStep
        {
            Id = "nbr8800.compressao.composta.analise",
            Title = "Barra composta: flambagem com a deformação por cisalhamento das ligações",
            Formula = "N_e = N_e0 / (1 + N_e0 · γ1)",
            Symbols = new[] { S("N_e0", rigidForce, "kN", "seção cheia"), S("γ1", flexibility, "1/kN", "rotação por unidade de cortante do painel") },
            Value = ne,
            Unit = "kN",
            Norm = Nbr8800.Ref("5.3.6.4"),
            Books = new[] { new BookReference("timoshenko-gere-1961", "seção 2.18, barras compostas") },
        };
    }
}
