using Reacao.Core.Model;

namespace Reacao.Codes.Nbr;

/// <summary>Resultado do limite de esbeltez de uma barra (NBR 8800:2008, 5.2.8.1 e 5.3.4.1).</summary>
/// <param name="Member">Número da barra.</param>
/// <param name="Compression">Verdadeiro para o limite de compressão (K·L/r ≤ 200), falso para o de tração (L/r ≤ 300).</param>
/// <param name="Ratio">Índice de esbeltez da barra.</param>
/// <param name="Limit">Limite da norma.</param>
/// <param name="Exempt">Verdadeiro quando a norma dispensa o limite (barra tracionada montada com pré-tensão).</param>
/// <param name="Reference">Item da norma.</param>
public sealed record SlendernessCheck(int Member, bool Compression, double Ratio, double Limit, bool Exempt, NormReference Reference)
{
    /// <summary>Verdadeiro quando atende ao limite ou está dispensada.</summary>
    public bool Ok => Exempt || Ratio <= Limit;
}

/// <summary>Contenção relativa (trava o ponto em relação aos vizinhos) ou nodal (trava o ponto contra um apoio).</summary>
public enum BracingKind
{
    Relative,
    Nodal,
}

/// <summary>Força resistente (kN) e rigidez (kN/m) mínimas de cálculo de uma contenção lateral (NBR 8800:2008, 4.11).</summary>
public sealed record BracingDemand(double Force, double Stiffness, NormReference Reference);

/// <summary>Contenção pedida e o que a diagonal dá na direção travada.</summary>
/// <param name="Demand">Mínimos da norma.</param>
/// <param name="Force">Força resistente da diagonal na direção travada (kN).</param>
/// <param name="Stiffness">Rigidez axial da diagonal na direção travada (kN/m).</param>
public sealed record BracingCheck(BracingDemand Demand, double Force, double Stiffness)
{
    /// <summary>Verdadeiro quando a diagonal atende à força e à rigidez.</summary>
    public bool Ok => Force >= Demand.Force && Stiffness >= Demand.Stiffness;
}

/// <summary>
/// Verificações da NBR 8800:2008 pedidas para tirantes e contraventamentos (issue #100): limites de esbeltez e
/// resistência e rigidez das contenções laterais. As constantes são as da norma vigente; o projeto de revisão de 2023
/// mantém os mesmos valores nos itens 5.2.8.1, 5.3.7.1, 4.12.2.2 e 4.12.3.3 (lá só com contenção nodal).
/// </summary>
public static class Nbr8800
{
    private const string Code = "ABNT NBR 8800";
    private const string Edition = "2008";

    /// <summary>Coeficiente de ponderação da rigidez das contenções, γr (4.11.2.2 e 4.11.3.3).</summary>
    public const double GammaR = 1.35;

    /// <summary>Limite de esbeltez das barras tracionadas, L/r (5.2.8.1).</summary>
    public const double TensionLimit = 300;

    /// <summary>Limite de esbeltez das barras comprimidas, K·L/r (5.3.4.1).</summary>
    public const double CompressionLimit = 200;

    private static NormReference Ref(string item) => new(Code, Edition, item);

    /// <summary>
    /// Limite de esbeltez da barra. Qual limite vale:
    /// <list type="bullet">
    /// <item><paramref name="compressed"/>, quando informado (pelo sinal do esforço normal);</item>
    /// <item>senão, pela barra: só tração (tirante ou <see cref="AxialLimit.TensionOnly"/>) → tração; pilar,
    /// contraventamento ou só compressão → compressão; viga, terça e genérica sem o esforço → nenhum (nulo).</item>
    /// </list>
    /// Barra fora do dimensionamento fica sem verificação; "não verificar flambagem" dispensa o limite de compressão.
    /// </summary>
    /// <param name="member">Barra (comprimento, seção, K e pré-tensão vêm dela).</param>
    /// <param name="compressed">Verdadeiro se a barra está comprimida, falso se tracionada; nulo = pelo tipo.</param>
    /// <param name="minRadius">
    /// Raio de giração mínimo (m), para seções cujo eixo principal de menor inércia não é um eixo local, como a
    /// cantoneira; nulo = o menor entre √(Iy/A) e √(Iz/A).
    /// </param>
    public static SlendernessCheck? Slenderness(Member member, bool? compressed = null, double? minRadius = null)
    {
        ArgumentNullException.ThrowIfNull(member);
        var design = member.Design ?? MemberDesign.Default;
        if (design.ExcludeFromDesign)
            return null;

        var tensionOnly = member.AxialLimit == AxialLimit.TensionOnly || design.Role == MemberRole.Tie;
        var compression = compressed ?? (tensionOnly ? false
            : member.AxialLimit == AxialLimit.CompressionOnly || design.Role is MemberRole.Column or MemberRole.Brace ? true
            : (bool?)null);
        if (compression is null || (compression.Value && (tensionOnly || design.SkipBuckling)))
            return null;

        var s = member.Section;
        var ry = Math.Sqrt(s.InertiaY / s.Area);
        var rz = Math.Sqrt(s.InertiaZ / s.Area);
        var length = member.Length;
        if (!compression.Value)
        {
            var r = minRadius ?? Math.Min(ry, rz);
            return new SlendernessCheck(member.Id, false, length / r, TensionLimit, design.Pretensioned, Ref("5.2.8.1"));
        }

        var ky = (design.BucklingY ?? new BucklingAxis()).EffectiveLength(length);
        var kz = (design.BucklingZ ?? new BucklingAxis()).EffectiveLength(length);
        var ratio = minRadius is { } rmin ? Math.Max(ky, kz) / rmin : Math.Max(ky / ry, kz / rz);
        return new SlendernessCheck(member.Id, true, ratio, CompressionLimit, false, Ref("5.3.4.1"));
    }

    /// <summary>
    /// Contenção lateral de pilar (4.11.2): relativa, F = 0,004·NSd e S = 2·γr·NSd/Lbc (4.11.2.2); nodal, F = 0,01·NSd
    /// e S = 2·(4 − 2/n)·γr·NSd/Lbc, com n contenções (4.11.2.3).
    /// </summary>
    /// <param name="kind">Relativa ou nodal.</param>
    /// <param name="axialForce">Força axial de compressão solicitante de cálculo no pilar, NSd (kN).</param>
    /// <param name="spacing">Distância entre contenções, Lbc (m); pode ser trocada por Lqc (4.11.2.4).</param>
    /// <param name="count">Número de contenções nodais, n.</param>
    public static BracingDemand ColumnBracing(BracingKind kind, double axialForce, double spacing, int count = 1)
    {
        Positive(axialForce, spacing, count);
        return kind == BracingKind.Relative
            ? new(0.004 * axialForce, 2 * GammaR * axialForce / spacing, Ref("4.11.2.2"))
            : new(0.01 * axialForce, 2 * (4 - 2.0 / count) * GammaR * axialForce / spacing, Ref("4.11.2.3"));
    }

    /// <summary>
    /// Contenção de translação de viga (4.11.3): relativa, F = 0,008·MSd·Cd/ho e S = 4·γr·MSd·Cd/(Lbb·ho) (4.11.3.3);
    /// nodal, F = 0,02·MSd·Cd/ho e S = 10·γr·MSd·Cd/(Lbb·ho) (4.11.3.4).
    /// </summary>
    /// <param name="kind">Relativa ou nodal.</param>
    /// <param name="moment">Momento fletor solicitante de cálculo, MSd (kN·m).</param>
    /// <param name="flangeDistance">Distância entre os centros das mesas, ho (m).</param>
    /// <param name="spacing">Distância entre contenções, Lbb (m); pode ser trocada por Lqb (4.11.3.5).</param>
    /// <param name="cd">1,0; 2,0 para a contenção perto do ponto de inflexão em curvatura reversa.</param>
    public static BracingDemand BeamBracing(BracingKind kind, double moment, double flangeDistance, double spacing, double cd = 1.0)
    {
        Positive(moment, flangeDistance, spacing);
        var m = moment * cd;
        return kind == BracingKind.Relative
            ? new(0.008 * m / flangeDistance, 4 * GammaR * m / (spacing * flangeDistance), Ref("4.11.3.3"))
            : new(0.02 * m / flangeDistance, 10 * GammaR * m / (spacing * flangeDistance), Ref("4.11.3.4"));
    }

    /// <summary>
    /// Diagonal como contenção: força e rigidez levadas à direção travada pelo ângulo, como pede 4.11.1 —
    /// força NRd·cos θ e rigidez E·A·cos²θ/L.
    /// </summary>
    /// <param name="demand">Mínimos da contenção.</param>
    /// <param name="resistance">Força axial resistente de cálculo da diagonal, NRd (kN).</param>
    /// <param name="elasticModulus">E (kN/m²).</param>
    /// <param name="area">Área da diagonal (m²).</param>
    /// <param name="length">Comprimento da diagonal (m).</param>
    /// <param name="angle">Ângulo entre a diagonal e a direção travada (rad).</param>
    public static BracingCheck Diagonal(BracingDemand demand, double resistance, double elasticModulus, double area, double length, double angle)
    {
        ArgumentNullException.ThrowIfNull(demand);
        Positive(elasticModulus, area, length);
        var cos = Math.Cos(angle);
        return new BracingCheck(demand, resistance * Math.Abs(cos), elasticModulus * area * cos * cos / length);
    }

    private static void Positive(params double[] values)
    {
        if (values.Any(v => !(v > 0)))
            throw new ArgumentOutOfRangeException(nameof(values), "Os valores precisam ser maiores que zero.");
    }
}
