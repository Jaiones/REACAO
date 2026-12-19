namespace Reacao.Codes.Concrete.Foundations;

/// <summary>Bloco rígido sobre estacas por bielas e tirantes. Forças em kN, áreas em m², tensões em kN/m².</summary>
/// <param name="TanTheta">Tangente da biela, d/(r − c).</param>
/// <param name="TieForce">Força em cada tirante sobre as estacas (lado do polígono; com duas estacas, o tirante único).</param>
/// <param name="TieSteel">As de cada tirante, FSd/fyd (22.3.3).</param>
/// <param name="StressAtColumn">Tensão na biela junto ao pilar, Nd/(Ap·sen²θ).</param>
/// <param name="StressAtPile">Tensão na biela junto à estaca, Nd/(n·Ae·sen²θ).</param>
/// <param name="LimitAtColumn">fcd1 (nó CCC, 22.3.2).</param>
/// <param name="LimitAtPile">fcd3 com duas estacas (um tirante, nó CCT) ou fcd2 com três ou mais (dois tirantes, nó CTT).</param>
public sealed record PileCapResult(double TanTheta, double TieForce, double TieSteel, double StressAtColumn, double StressAtPile,
    double LimitAtColumn, double LimitAtPile)
{
    public bool AngleOk => StrutAndTie.StrutAngleOk(TanTheta);

    public bool StrutsOk => StressAtColumn <= LimitAtColumn && StressAtPile <= LimitAtPile;
}

/// <summary>
/// Bloco rígido sobre n estacas iguais em polígono regular de raio r, pilar centrado, pela ABNT NBR 6118:2023 (22.7 com
/// 22.3): bielas do ponto a c do centro do pilar até o topo de cada estaca, na altura útil d. Componente radial por
/// estaca H = (Nd/n)·(r − c)/d; tirantes nos lados do polígono, T = H/(2·sen(π/n)) (com duas estacas, T = H). É o
/// modelo de J. Blévot e R. Frémy (Annales de l'ITBTP, n. 230, 1967), com os limites de biela e nó da NBR.
/// </summary>
public static class PileCap
{
    /// <param name="piles">Número de estacas, 2 ou mais, em polígono regular.</param>
    /// <param name="radius">Distância do centro do bloco ao eixo de cada estaca, m (duas estacas: metade do espaçamento).</param>
    /// <param name="columnOffset">
    /// Distância do centro ao início da biela no pilar, m. Blévot adota ap/4 com duas estacas e o pilar quadrado de lado ap;
    /// com quatro estacas na diagonal, ap·√2/4.
    /// </param>
    /// <param name="nd">Força normal de cálculo do pilar, kN (o peso do bloco pode entrar aqui).</param>
    /// <param name="d">Altura útil do bloco, m.</param>
    /// <param name="columnArea">Área do pilar, m².</param>
    /// <param name="pileArea">Área da seção de uma estaca, m².</param>
    public static PileCapResult Design(int piles, double radius, double columnOffset, double nd, double d, double columnArea,
        double pileArea, ConcreteDesignParameters concrete, double fyk = 500_000)
    {
        if (piles < 2) throw new ArgumentOutOfRangeException(nameof(piles), piles, "O modelo exige duas estacas ou mais.");
        if (!(radius > columnOffset && columnOffset >= 0 && d > 0 && columnArea > 0 && pileArea > 0))
            throw new ArgumentException("Exige r > c ≥ 0 e d, áreas do pilar e da estaca maiores que zero.");
        nd = Math.Abs(nd);
        var tan = d / (radius - columnOffset);
        var sin2 = tan * tan / (1 + tan * tan);
        var h = nd / piles / tan;
        var tie = piles == 2 ? h : h / (2 * Math.Sin(Math.PI / piles));
        return new PileCapResult(tan, tie, StrutAndTie.TieSteel(tie, fyk),
            nd / (columnArea * sin2), nd / (piles * pileArea * sin2),
            StrutAndTie.StrutStrength(StrutNode.Ccc, concrete),
            StrutAndTie.StrutStrength(piles == 2 ? StrutNode.Cct : StrutNode.Ctt, concrete));
    }
}
