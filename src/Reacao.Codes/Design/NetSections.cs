using Reacao.Codes.Nbr;

namespace Reacao.Codes.Design;

/// <summary>
/// Furos de uma linha de ruptura da ponta da barra (NBR 8800:2024, 5.2.4.1): a espessura de cada furo cortado e os
/// trechos diagonais (s, g, t) entre furos da linha, com t a espessura do elemento onde o trecho está.
/// </summary>
public sealed record NetChain(IReadOnlyList<double> HoleThicknesses, IReadOnlyList<(double S, double G, double T)> Diagonals);

/// <summary>
/// Ligação numa ponta da barra para a área líquida efetiva da tração (5.2.3 a 5.2.5). Dado da ligação, preenchido
/// por quem conhece o modelo das ligações (<see cref="INetSections"/>); em m e m².
/// </summary>
/// <param name="HoleDimension">Dimensão do furo na direção perpendicular à força (m), sem os 2,0 mm de 5.2.4.1-a.</param>
/// <param name="Chains">Linhas de ruptura possíveis; vale a de menor área líquida. Vazio = sem furos.</param>
/// <param name="ConnectionLength">ℓ_c: comprimento da ligação na direção da força (m), para o C_t.</param>
/// <param name="Eccentricity">e_c (m) quando só parte dos elementos da seção é ligada; nulo = todos ligados, C_t = 1.</param>
/// <param name="ConnectedArea">A_c dos elementos ligados (m²), piso do C_t em 5.2.5-c.</param>
/// <param name="Welded">Ligação soldada (sem furos na seção).</param>
/// <param name="Drilled">Furos broqueados (sem os 2,0 mm de 5.2.4.1-a).</param>
/// <param name="Tube">Perfil tubular ligado por chapa no rasgo: C_t pela 5.2.5-d (e_c do tubo e ℓ_c do rasgo).</param>
public sealed record NetSectionData(
    double HoleDimension,
    IReadOnlyList<NetChain> Chains,
    double? ConnectionLength = null,
    double? Eccentricity = null,
    double? ConnectedArea = null,
    bool Welded = false,
    bool Drilled = false,
    bool Tube = false)
{
    /// <summary>
    /// Nó de treliça espacial (torre): as barras do nó não ficam num plano só. A cantoneira simples comprimida usa o
    /// comprimento equivalente de 5.3.5.4.3 em vez do de 5.3.5.4.2.
    /// </summary>
    public bool SpaceTruss { get; init; }

    /// <summary>A_n (5.2.4.1): A_g menos os furos da linha mais s²/(4g)·t de cada diagonal, na pior linha; até A_g.</summary>
    public double NetArea(double grossArea)
    {
        if (Welded || Chains.Count == 0)
            return grossArea;
        var dh = Nbr8800Tension.HoleWidth(HoleDimension, Drilled);
        var net = Chains.Min(c => grossArea - c.HoleThicknesses.Sum(t => dh * t) + c.Diagonals.Sum(d => d.S * d.S / (4 * d.G) * d.T));
        return Math.Min(grossArea, net);
    }

    /// <summary>
    /// C_t (5.2.5): 1 com todos os elementos ligados; no tubo, a expressão de 5.2.5-d; senão 1 − e_c/ℓ_c, não menor que
    /// A_c/A_g, até 1.
    /// </summary>
    public double Ct(double grossArea) =>
        Eccentricity is not { } ec || ConnectionLength is not { } lc || lc <= 0
            ? 1.0
            : Tube ? Nbr8800Tension.CtTube(ec, lc)
            : Math.Clamp(Math.Max(1 - ec / lc, (ConnectedArea ?? 0) / grossArea), 0, 1);
}

/// <summary>
/// Travamentos da mesa inferior dados pelas ligações (mão-francesa da terça na tesoura), para a flambagem lateral com
/// torção: entram como posições de travamento da mesa inferior na peça.
/// </summary>
public interface IFlangeBraces
{
    /// <summary>Posições x locais (m) da barra em que a mesa inferior é travada (pontas com mão-francesa).</summary>
    IReadOnlyList<double> BottomBraces(int member);
}

/// <summary>Fonte dos furos nas pontas das barras (frente Ligações); nulo = ponta sem ligação conhecida.</summary>
public interface INetSections
{
    /// <summary>Dados da ligação na ponta inicial (<paramref name="atStart"/>) ou final da barra.</summary>
    NetSectionData? At(int member, bool atStart);
}
