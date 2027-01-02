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

    /// <summary>Ponta em que a barra segue reta: nada a fura nem a solda.</summary>
    internal bool Plain => Chains.Count == 0 && !Welded;

    /// <summary>Diâmetro nominal do parafuso (m), para o C_t do perfil formado a frio (NBR 14762, 9.6.2); nulo = furo − 1,5 mm.</summary>
    public double? BoltDiameter { get; init; }

    /// <summary>
    /// Espaçamento g entre os furos de uma mesma seção, perpendicular à força (m), quando todos os parafusos ficam numa
    /// seção transversal (ligação sem ℓ_c); nulo com um furo só.
    /// </summary>
    public double? Gauge { get; init; }

    /// <summary>
    /// A_n e C_t do perfil formado a frio (NBR 14762:2010, 9.6.2). Furada: A_n = 0,9·(A − Σ d_f·t + Σ t·s²/(4g)) na pior
    /// linha, com d_f = <see cref="HoleDimension"/> (Tabela 15, ou o furo da NBR 8800, que não é menor). C_t: todos
    /// os parafusos numa seção (sem ℓ_c), o perfil vira chapa equivalente, 2,5·d/g até 1, com g não menor que a largura
    /// desenvolvida (A/t) menos os espaçamentos (e_1 + e_2) e igual a ela com um furo; dois ou mais parafusos na direção da
    /// força, 1 com todos os elementos ligados e 1 − 1,2·x/ℓ_c, até 0,9, na cantoneira e no U ligados por parte da seção.
    /// Soldada, A_n = A e C_t = 1 − 1,2·x/ℓ_c (só soldas transversais, sem ℓ_c e com A_c: A_n = A_c e C_t = 1) na cantoneira e 1 − 0,36·x/ℓ_c no U, até 0,9. No tubo, os valores da NBR 8800.
    /// </summary>
    public (double An, double Ct) ColdFormed(double area, double thickness, bool angle)
    {
        if (Tube)
            return (NetArea(area), Ct(area));
        double Reduced(double k) => Eccentricity is { } x && ConnectionLength is { } lc && lc > 0 ? Math.Clamp(1 - k * x / lc, 0, 0.9) : 1.0;
        // Só soldas transversais (sem ℓ_c): A_n = área das partes ligadas e C_t = 1 (9.6.2, An e caso 4).
        if (Welded && !(ConnectionLength > 0) && ConnectedArea is { } ac)
            return (Math.Min(area, ac), 1.0);
        if (Welded || Chains.Count == 0)
            return (area, Welded ? Reduced(angle ? 1.2 : 0.36) : 1.0);
        var worst = Chains.MinBy(c => area - c.HoleThicknesses.Sum(t => HoleDimension * t) + c.Diagonals.Sum(d => d.S * d.S / (4 * d.G) * d.T))!;
        var an = Math.Min(area, 0.9 * (area - worst.HoleThicknesses.Sum(t => HoleDimension * t) + worst.Diagonals.Sum(d => d.S * d.S / (4 * d.G) * d.T)));
        if (ConnectionLength is not > 0)
        {
            var n = worst.HoleThicknesses.Count;
            var g = Gauge ?? 0;
            var width = Math.Max(g, area / thickness - (n - 1) * g);
            return (an, Math.Min(1, 2.5 * (BoltDiameter ?? HoleDimension - 0.0015) / width));
        }

        return (an, Reduced(1.2));
    }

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

    /// <summary>Posições x locais (m) da barra em que a mesa superior é travada pelas correntes (pontas com corrente).</summary>
    IReadOnlyList<double> TopBraces(int member) => [];
}

/// <summary>
/// Furos das ligações nas mesas do perfil, para a ruptura por flexão na mesa tracionada (NBR 8800:2024, 5.4.2.6).
/// </summary>
public interface IFlangeHoles
{
    /// <summary>
    /// Seções com furos nas mesas: posição x local (m), mesa do lado positivo do eixo da alma e a soma das larguras dos
    /// furos nela (m, com os 2,0 mm de 5.2.4.1-a).
    /// </summary>
    IReadOnlyList<(double X, bool Positive, double Holes)> FlangeHoles(int member);
}

/// <summary>Fonte dos furos nas pontas das barras (frente Ligações); nulo = ponta sem ligação conhecida.</summary>
public interface INetSections
{
    /// <summary>Dados da ligação na ponta inicial (<paramref name="atStart"/>) ou final da barra.</summary>
    NetSectionData? At(int member, bool atStart);
}
