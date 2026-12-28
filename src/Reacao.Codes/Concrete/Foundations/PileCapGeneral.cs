namespace Reacao.Codes.Concrete.Foundations;

/// <summary>Bloco com estacas em qualquer arranjo (kN, m, kN/m²).</summary>
/// <param name="TanTheta">Tangente da biela de cada estaca, d/(distância em planta do início da biela ao eixo da estaca).</param>
/// <param name="StressAtPile">Tensão na biela junto a cada estaca, Ri/(Ae·sen²θi).</param>
/// <param name="StressAtColumn">Tensão junto ao pilar, Nd/(Ap·sen²θmín).</param>
/// <param name="TieX">Tração total na direção x, a dividir por igual entre as filas de estacas: o número de filas vezes a
/// da fila mais carregada (cada fila, o maior dos dois lados do plano x = 0).</param>
/// <param name="TieY">Tração total na direção y, pelo mesmo critério.</param>
/// <param name="LimitAtColumn">fcd1 (nó CCC).</param>
/// <param name="LimitAtPile">fcd3 com duas estacas (nó CCT), fcd2 com três ou mais (CTT).</param>
public sealed record PileCapGeneralResult(double[] TanTheta, double[] StressAtPile, double StressAtColumn, double TieX, double TieY,
    double LimitAtColumn, double LimitAtPile)
{
    // A estaca sob o pilar (tg θ infinita, biela vertical) não entra no limite de 22.3.1.
    public bool AnglesOk => TanTheta.Where(double.IsFinite).All(StrutAndTie.StrutAngleOk);

    public bool StrutsOk => StressAtColumn <= LimitAtColumn && StressAtPile.All(s => s <= LimitAtPile);

    /// <summary>As das trações totais em x e em y (22.3.3), a distribuir nas faixas sobre as estacas.</summary>
    public (double X, double Y) TieSteel(double fyk = 500_000) => (StrutAndTie.TieSteel(TieX, fyk), StrutAndTie.TieSteel(TieY, fyk));
}

/// <summary>
/// Bloco rígido com estacas fora de polígono regular (22.7 com 22.3), generalizando o modelo de Blévot: a biela de cada
/// estaca parte do pilar a (±ap/4, ±bp/4) do centro, do lado da estaca, e chega ao topo dela na altura útil d. A tração
/// em x sai do equilíbrio de momentos no plano x = 0, fila a fila: Tfila·d = Σ Ri·(xi − ap/4) das estacas da fila de um
/// lado (o maior lado), e Tx é o número de filas vezes a maior Tfila; em y, o mesmo. Reações de
/// <see cref="PileCap.Reactions"/>, com a origem no centro do pilar. Estaca com o eixo sob o
/// pilar (bloco de 5 ou de 7 estacas com uma no centro): a carga dela desce direto, sem biela inclinada nem tirante.
/// Com a distância d' da armadura à base do bloco, a tensão junto à estaca é a de <see cref="PileCap.StressAtPile"/>.
/// </summary>
public static class PileCapGeneral
{
    public static PileCapGeneralResult Design(IReadOnlyList<(double X, double Y)> piles, IReadOnlyList<double> reactions, double ap, double bp,
        double d, double pileArea, ConcreteDesignParameters concrete, double spread = 0)
    {
        if (piles.Count < 2 || reactions.Count != piles.Count) throw new ArgumentException("Exige duas estacas ou mais, uma reação por estaca.");
        if (!(ap > 0 && bp > 0 && d > 0 && pileArea > 0)) throw new ArgumentException("Exige pilar, d e área da estaca maiores que zero.");
        if (reactions.Any(r => r < 0)) throw new ArgumentException("Estaca tracionada: o modelo de bielas exige todas comprimidas.");
        var tan = new double[piles.Count];
        var atPile = new double[piles.Count];
        for (var i = 0; i < piles.Count; i++)
        {
            // Arredondar tira o resíduo de seno e cosseno, que daria um lado à estaca sobre o eixo.
            var (x, y) = (Math.Round(piles[i].X, 6), Math.Round(piles[i].Y, 6));
            // Estaca com o eixo sob o pilar: a carga desce direto, biela vertical (sen²θ = 1), sem tirante.
            if (Math.Abs(x) < ap / 2 && Math.Abs(y) < bp / 2)
            {
                (tan[i], atPile[i]) = (double.PositiveInfinity, PileCap.StressAtPile(reactions[i], 0, d, pileArea, spread));
                continue;
            }

            var dx = x - Math.Sign(x) * ap / 4;
            var dy = y - Math.Sign(y) * bp / 4;
            var arm = Math.Sqrt(dx * dx + dy * dy);
            tan[i] = d / arm;
            atPile[i] = PileCap.StressAtPile(reactions[i], arm, d, pileArea, spread);
        }

        // Cada fila de estacas (mesma coordenada transversal) fecha o seu tirante: Σ Ri·(ci − offset)/d das estacas dela de
        // um lado, o maior lado. As barras saem divididas por igual entre as filas (FoundationRebars), então o total é o
        // número de filas vezes a fila mais carregada: com momento, a soma de um lado deixava a fila mais carregada curta.
        // shortcut: fila sem tirante (só a estaca sob o pilar) também conta; dividir as barras pela demanda de cada fila
        // tiraria esse excesso.
        double Tie(Func<(double X, double Y), double> coordinate, Func<(double X, double Y), double> across, double offset)
        {
            var rows = piles.Select((p, i) => (Row: Math.Round(across(p), 3), C: coordinate(p), R: reactions[i])).GroupBy(p => p.Row).ToList();
            double Side(IEnumerable<(double Row, double C, double R)> row, int sign) =>
                row.Where(p => sign * p.C > 0).Sum(p => p.R * (sign * p.C - offset)) / d;
            return rows.Count * Math.Max(rows.Max(r => Math.Max(Side(r, 1), Side(r, -1))), 0);
        }

        // Junto ao pilar: a parte inclinada pela biela mais abatida e a que desce direto, na área do pilar.
        var direct = Enumerable.Range(0, piles.Count).Where(i => double.IsPositiveInfinity(tan[i])).Sum(i => reactions[i]);
        var inclined = reactions.Sum() - direct;
        var flattest = tan.Where(double.IsFinite).DefaultIfEmpty(double.PositiveInfinity).Min();
        var atColumn = (inclined > 0 ? inclined / Sin2(flattest) : 0) + direct;
        return new PileCapGeneralResult(tan, atPile, atColumn / (ap * bp), Tie(p => p.X, p => p.Y, ap / 4), Tie(p => p.Y, p => p.X, bp / 4),
            StrutAndTie.StrutStrength(StrutNode.Ccc, concrete),
            StrutAndTie.StrutStrength(piles.Count == 2 ? StrutNode.Cct : StrutNode.Ctt, concrete));
    }

    private static double Sin2(double tan) => tan * tan / (1 + tan * tan);
}
