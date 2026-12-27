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
/// Com momentos no pilar, <see cref="DesignWithMoments"/>; reações de qualquer arranjo em <see cref="Reactions"/>.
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
    /// <param name="spread">Distância d' da armadura à base do bloco para <see cref="StressAtPile"/>, m; 0 = sem alargar a biela.</param>
    public static PileCapResult Design(int piles, double radius, double columnOffset, double nd, double d, double columnArea,
        double pileArea, ConcreteDesignParameters concrete, double fyk = 500_000, double spread = 0)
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
            nd / (columnArea * sin2), StressAtPile(nd / piles, radius - columnOffset, d, pileArea, spread),
            StrutAndTie.StrutStrength(StrutNode.Ccc, concrete),
            StrutAndTie.StrutStrength(piles == 2 ? StrutNode.Cct : StrutNode.Ctt, concrete));
    }

    /// <summary>
    /// Tensão na biela junto à estaca. Sem d', R/(Ae·sen²θ) na cabeça da estaca, com tg θ = d/projeção. Com d', no nível da
    /// armadura: a reação se espalha a 45° em volta da estaca, Ae·k com k = (1 + 2·d'/φ)² ≤ 4, e tg θ = 0,85·d/projeção (J. M.
    /// Araújo, Projeto Estrutural de Edifícios de Concreto Armado, 4ª ed., 2021, item 9.4). A NBR 6118 dá o limite da tensão
    /// (22.3.2), mas não diz em que nível medir a área.
    /// </summary>
    internal static double StressAtPile(double reaction, double projection, double d, double pileArea, double spread)
    {
        var z = spread > 0 ? 0.85 * d : d;
        var k = spread > 0 ? Math.Min(4, Math.Pow(1 + 2 * spread / Math.Sqrt(4 * pileArea / Math.PI), 2)) : 1;
        return reaction * (z * z + projection * projection) / (z * z * k * pileArea);
    }

    /// <summary>Excentricidade da carga para fora da linha das estacas que se despreza, m.</summary>
    private const double InLineTolerance = 1e-3;

    /// <summary>
    /// Reações das estacas de bloco rígido (estacas iguais e verticais), com a origem no centroide: o bloco gira como um
    /// plano, Ri = N/n + α·xi + β·yi, com α e β do equilíbrio α·Σx² + β·Σxy = My e α·Σxy + β·Σy² = Mx. Com Σxy = 0 (arranjo
    /// simétrico) fica Mx·yi/Σy² + My·xi/Σx². Mx gira em torno de x e comprime o lado +y; My gira em torno de y e
    /// comprime o lado +x. Reação negativa é estaca tracionada.
    /// </summary>
    public static double[] Reactions(IReadOnlyList<(double X, double Y)> piles, double n, double mx = 0, double my = 0)
    {
        if (piles.Count < 1) throw new ArgumentException("Informe as estacas.");
        var (cx, cy) = (piles.Average(p => p.X), piles.Average(p => p.Y));
        var sxx = piles.Sum(p => (p.X - cx) * (p.X - cx));
        var syy = piles.Sum(p => (p.Y - cy) * (p.Y - cy));
        var sxy = piles.Sum(p => (p.X - cx) * (p.Y - cy));
        var (det, trace) = (sxx * syy - sxy * sxy, sxx + syy);
        double alpha = 0, beta = 0;
        if (det > 1e-9 * trace * trace)
            (alpha, beta) = ((my * syy - mx * sxy) / det, (mx * sxx - my * sxy) / det);
        else
        {
            // Estacas em linha: só o momento no plano da linha tem braço; o resto dele é resíduo de conta ou não tem quem resista.
            var (ux, uy) = sxx >= syy ? (sxx, sxy) : (sxy, syy);
            var size = Math.Sqrt(ux * ux + uy * uy);
            (ux, uy) = size > 0 ? (ux / size, uy / size) : (1, 0);
            var (along, across) = (my * ux + mx * uy, mx * ux - my * uy);
            if (Math.Abs(across) > InLineTolerance * Math.Abs(n) || (size == 0 && Math.Abs(along) > InLineTolerance * Math.Abs(n)))
                throw new ArgumentException("As estacas em linha não resistem a momento nessa direção.");
            if (size > 0)
                (alpha, beta) = (along * ux / trace, along * uy / trace);
        }

        return piles.Select(p => n / piles.Count + alpha * (p.X - cx) + beta * (p.Y - cy)).ToArray();
    }

    /// <summary>
    /// Bloco em polígono regular com momentos no pilar: reações por <see cref="Reactions"/> e bielas e tirantes de
    /// <see cref="Design"/> com Nd = n·Rmáx, isto é, todas as estacas tomadas como a mais carregada (prática usual com
    /// Blévot, a favor da segurança).
    /// </summary>
    /// <param name="startAngle">Ângulo da primeira estaca a partir de +x, rad; as demais seguem a cada 2π/n. Quatro estacas com lados paralelos aos eixos: π/4.</param>
    public static (PileCapResult Cap, double[] Reactions) DesignWithMoments(int piles, double radius, double columnOffset,
        double nd, double mxd, double myd, double d, double columnArea, double pileArea, ConcreteDesignParameters concrete,
        double startAngle = 0, double fyk = 500_000, double spread = 0)
    {
        if (piles < 2) throw new ArgumentOutOfRangeException(nameof(piles), piles, "O modelo exige duas estacas ou mais.");
        var positions = Enumerable.Range(0, piles).Select(i => startAngle + 2 * Math.PI * i / piles)
            .Select(t => (radius * Math.Cos(t), radius * Math.Sin(t))).ToArray();
        var reactions = Reactions(positions, Math.Abs(nd), mxd, myd);
        return (Design(piles, radius, columnOffset, piles * reactions.Max(), d, columnArea, pileArea, concrete, fyk, spread), reactions);
    }
}
