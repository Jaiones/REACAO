using Reacao.Codes.Trail;
using Reacao.Core.Model;

namespace Reacao.Codes.Nbr;

/// <summary>Aço estrutural para o dimensionamento (kN e m). Padrões da NBR 8800:2024, 4.6.2.9.</summary>
/// <param name="Fy">Resistência ao escoamento (kN/m²).</param>
/// <param name="Fu">Resistência à ruptura (kN/m²); 0 quando não usada.</param>
/// <param name="E">Módulo de elasticidade (kN/m²).</param>
/// <param name="G">Módulo de elasticidade transversal (kN/m²).</param>
public sealed record SteelGrade(double Fy, double Fu = 0, double E = 200e6, double G = 77e6)
{
    /// <summary>√(E/fy), presente em quase todos os limites de esbeltez.</summary>
    public double RootEOverFy => Math.Sqrt(E / Fy);
}

/// <summary>Resultado do limite de esbeltez de uma barra (NBR 8800:2024, 5.2.8.1 e 5.3.7.1).</summary>
/// <param name="Member">Número da barra.</param>
/// <param name="Compression">Verdadeiro para o limite de compressão (L/r ≤ 200), falso para o de tração (L/r ≤ 300).</param>
/// <param name="Ratio">Índice de esbeltez da barra.</param>
/// <param name="Limit">Limite recomendado pela norma.</param>
/// <param name="Exempt">Verdadeiro quando a norma dispensa o limite (barra tracionada montada com pré-tensão).</param>
/// <param name="Reference">Item da norma.</param>
public sealed record SlendernessCheck(int Member, bool Compression, double Ratio, double Limit, bool Exempt, NormReference Reference)
{
    /// <summary>Verdadeiro quando atende ao limite ou está dispensada.</summary>
    public bool Ok => Exempt || Ratio <= Limit;
}

/// <summary>Força resistente (kN) e rigidez (kN/m) mínimas de cálculo de uma contenção lateral (NBR 8800:2024, 4.12).</summary>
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
/// NBR 8800:2024 (edição de 02/10/2024, com a errata 1 de 25/02/2025): constantes, limites de esbeltez e contenções
/// laterais. O dimensionamento das barras está em <see cref="Nbr8800Compression"/>, <see cref="Nbr8800Flexure"/> e
/// <see cref="Nbr8800CompositeBeam"/>. Unidades: kN e m.
/// </summary>
public static class Nbr8800
{
    /// <summary>Nome da norma nas referências.</summary>
    public const string Code = "ABNT NBR 8800";

    /// <summary>Edição usada.</summary>
    public const string Edition = "2024";

    /// <summary>γa1, escoamento e instabilidade, combinações normais (4.9.2.1, Tabela 3).</summary>
    public const double GammaA1 = 1.10;

    /// <summary>γa2, ruptura, combinações normais (4.9.2.1, Tabela 3).</summary>
    public const double GammaA2 = 1.35;

    /// <summary>γc do concreto, combinações normais (4.9.2.1, Tabela 3).</summary>
    public const double GammaC = 1.40;

    /// <summary>γs do aço das armaduras, combinações normais (4.9.2.1, Tabela 3).</summary>
    public const double GammaS = 1.15;

    /// <summary>Coeficiente de ponderação da rigidez das contenções, γr (4.12.2.2 e 4.12.3.3).</summary>
    public const double GammaR = 1.35;

    /// <summary>Limite recomendado de esbeltez das barras tracionadas, L/r (5.2.8.1 e 5.2.8.2).</summary>
    public const double TensionLimit = 300;

    /// <summary>Limite recomendado de esbeltez das barras comprimidas, L/r (5.3.7.1).</summary>
    public const double CompressionLimit = 200;

    /// <summary>Referência a um item da edição usada.</summary>
    public static NormReference Ref(string item, string? table = null) => new(Code, Edition, item, table);

    /// <summary>
    /// Limite de esbeltez da barra, como recomendação da norma (5.2.8.3 e 5.3.7.2 deixam ao responsável técnico outro
    /// limite). O índice é o comprimento destravado sobre o raio de giração correspondente; o comprimento destravado de
    /// cada eixo vem de <see cref="MemberDesign.BucklingY"/> e <see cref="MemberDesign.BucklingZ"/> (comprimento
    /// informado, ou K vezes o comprimento da barra, com K = 1 quando nada é informado). Qual limite vale:
    /// <list type="bullet">
    /// <item><paramref name="compressed"/>, quando informado (pelo sinal do esforço normal);</item>
    /// <item>senão, pela barra: só tração (tirante ou <see cref="AxialLimit.TensionOnly"/>) → tração; pilar,
    /// contraventamento ou só compressão → compressão; viga, terça e genérica sem o esforço → nenhum (nulo).</item>
    /// </list>
    /// Barra fora do dimensionamento fica sem verificação; "não verificar flambagem" dispensa o limite de compressão.
    /// </summary>
    /// <param name="member">Barra (comprimento, seção, comprimentos destravados e pré-tensão vêm dela).</param>
    /// <param name="compressed">Verdadeiro se a barra está comprimida, falso se tracionada; nulo = pelo tipo.</param>
    /// <param name="minRadius">
    /// Raio de giração mínimo (m), para seções cujo eixo principal de menor inércia não é um eixo local, como a
    /// cantoneira; nulo = o menor entre √(Iy/A) e √(Iz/A).
    /// </param>
    /// <param name="design">Propriedades de projeto já resolvidas (<c>StructuralModel.EffectiveDesign</c>); nulo = as da própria barra.</param>
    /// <param name="length">Comprimento de referência (m), como o da peça (ADR 00197); nulo = o da barra.</param>
    /// <param name="tensionLimit">Limite de tração do responsável técnico (5.2.8.3); nulo = 300.</param>
    /// <param name="compressionLimit">Limite de compressão do responsável técnico (5.3.7.2); nulo = 200.</param>
    public static SlendernessCheck? Slenderness(Member member, bool? compressed = null, double? minRadius = null, MemberDesign? design = null, double? length = null,
        double? tensionLimit = null, double? compressionLimit = null)
    {
        ArgumentNullException.ThrowIfNull(member);
        design ??= member.Design ?? MemberDesign.Default;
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
        var l = length ?? member.Length;
        if (!compression.Value)
        {
            var (ty, tz) = Design.BucklingLengths.Unbraced(design, l);
            var slender = minRadius is { } r ? Math.Max(ty, tz) / r : Math.Max(ty / ry, tz / rz);
            return new SlendernessCheck(member.Id, false, slender, tensionLimit ?? TensionLimit, design.Pretensioned, Ref(tensionLimit is null ? "5.2.8.1" : "5.2.8.3"));
        }

        var ly = (design.BucklingY ?? new BucklingAxis()).EffectiveLength(l);
        var lz = Design.BucklingLengths.WeakAxis(design, l);
        var ratio = minRadius is { } rmin ? Math.Max(ly, lz) / rmin : Math.Max(ly / ry, lz / rz);
        return new SlendernessCheck(member.Id, true, ratio, compressionLimit ?? CompressionLimit, false, Ref(compressionLimit is null ? "5.3.7.1" : "5.3.7.2"));
    }

    /// <summary>
    /// Contenção lateral nodal de pilar (4.12.2.2): F = 0,01·NSd e S = 2·(4 − 2/n)·γr·NSd/Lbc, com n contenções.
    /// A edição de 2024 não tem mais o caso de contenção relativa.
    /// </summary>
    /// <param name="axialForce">Força axial de compressão solicitante de cálculo no pilar, NSd (kN).</param>
    /// <param name="spacing">Distância entre contenções, Lbc (m); pode ser trocada por Lqc (4.12.2.3).</param>
    /// <param name="count">Número de contenções, n.</param>
    public static BracingDemand ColumnBracing(double axialForce, double spacing, int count = 1)
    {
        Positive(axialForce, spacing, count);
        return new(0.01 * axialForce, 2 * (4 - 2.0 / count) * GammaR * axialForce / spacing, Ref("4.12.2.2"));
    }

    /// <summary>
    /// Contenção de translação de viga (4.12.3.3): F = 0,02·MSd·Cd/ho e S = 10·γr·MSd·Cd/(Lbb·ho).
    /// </summary>
    /// <param name="moment">Momento fletor solicitante de cálculo, MSd (kN·m).</param>
    /// <param name="flangeDistance">Distância entre os centros geométricos das mesas, ho (m).</param>
    /// <param name="spacing">Distância entre contenções, Lbb (m); pode ser trocada por Lqb (4.12.3.4).</param>
    /// <param name="cd">1,0; 2,0 para a contenção perto do ponto de inflexão em curvatura reversa.</param>
    public static BracingDemand BeamBracing(double moment, double flangeDistance, double spacing, double cd = 1.0)
    {
        Positive(moment, flangeDistance, spacing, cd);
        var m = moment * cd;
        return new(0.02 * m / flangeDistance, 10 * GammaR * m / (spacing * flangeDistance), Ref("4.12.3.3"));
    }

    /// <summary>
    /// Contenção de torção de viga (4.12.3.6 e 4.12.3.7): momento M_br = 0,024·M_Sd·L/(n·C_b·L_bb) e rigidez
    /// S_Tb = S_T/(1 − S_T/S_sec), com S_T = 2,4·γ_r·L·M_Sd²/(n·E·I_y·C_b²) e a rigidez à distorção da alma
    /// S_sec = 3,3·E/h_o·(1,5·h_o·t_w³/12 + t_st·b_st³/12). Contínua: L/n = 1 e S_sec = 3,3·E·t_w³/(12·h_o), por metro.
    /// <see cref="BracingDemand.Force"/> leva M_br (kN·m) e <see cref="BracingDemand.Stiffness"/>, S_Tb (kN·m/rad);
    /// S_Tb infinito quando S_sec ≤ S_T: a contenção não é efetiva sem enrijecer a alma.
    /// </summary>
    /// <param name="moment">M_Sd (kN·m).</param>
    /// <param name="span">L, vão da viga (m); ignorado na contínua.</param>
    /// <param name="count">n, contenções nodais no vão; ignorado na contínua.</param>
    /// <param name="cb">C_b.</param>
    /// <param name="spacing">L_bb (m); pode ser trocado por L_qb.</param>
    /// <param name="iy">I_y da viga (m⁴).</param>
    /// <param name="flangeDistance">h_o (m).</param>
    /// <param name="webThickness">t_w (m).</param>
    /// <param name="e">E (kN/m²).</param>
    /// <param name="stiffenerThickness">t_st (m), 0 sem enrijecedor.</param>
    /// <param name="stiffenerWidth">b_st, de um lado (duas vezes para par de enrijecedores) (m).</param>
    /// <param name="continuous">Verdadeiro para contenção contínua (4.12.3.7).</param>
    public static BracingDemand TorsionalBracing(double moment, double span, int count, double cb, double spacing, double iy, double flangeDistance, double webThickness,
        double e = 200e6, double stiffenerThickness = 0, double stiffenerWidth = 0, bool continuous = false)
    {
        Positive(moment, cb, spacing, iy, flangeDistance, webThickness, e);
        var lOverN = continuous ? 1.0 : span / count;
        if (!continuous)
            Positive(span, count);
        var mbr = 0.024 * moment * lOverN / (cb * spacing);
        var st = 2.4 * GammaR * lOverN * moment * moment / (e * iy * cb * cb);
        var sec = continuous
            ? 3.3 * e * Math.Pow(webThickness, 3) / (12 * flangeDistance)
            : 3.3 * e / flangeDistance * (1.5 * flangeDistance * Math.Pow(webThickness, 3) / 12 + stiffenerThickness * Math.Pow(stiffenerWidth, 3) / 12);
        var stb = sec > st ? st / (1 - st / sec) : double.PositiveInfinity;
        return new(mbr, stb, Ref(continuous ? "4.12.3.7" : "4.12.3.6"));
    }

    /// <summary>
    /// Diagonal como contenção: força e rigidez levadas à direção travada pelo ângulo, como pede 4.12.1.1 —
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

    /// <summary>Recusa valores que precisam ser maiores que zero.</summary>
    internal static void Positive(params double[] values)
    {
        if (values.Any(v => !(v > 0)))
            throw new ArgumentOutOfRangeException(nameof(values), "Os valores precisam ser maiores que zero.");
    }

    /// <summary>Verificação: solicitante ≤ resistente, com o aproveitamento.</summary>
    internal static TrailVerdict Verdict(double demand, double resistance) =>
        new(Math.Abs(demand) <= resistance, resistance > 0 ? Math.Abs(demand) / resistance : double.PositiveInfinity);
}
