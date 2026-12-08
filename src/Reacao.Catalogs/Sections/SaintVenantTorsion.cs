namespace Reacao.Catalogs.Sections;

/// <summary>
/// Constante de torção de Saint-Venant de uma seção maciça qualquer pela função de tensão de Prandtl:
/// ∇²φ = −2 na seção, φ = 0 no contorno, J = 2∫φ dA, resolvida por diferenças finitas numa malha quadrada e
/// extrapolada (Richardson) entre duas malhas. Timoshenko e Goodier, Teoria da Elasticidade, cap. 10 (torção,
/// analogia da membrana e solução numérica); citado de memória. Serve para trilho, concreto T, L e I e outras seções
/// grossas, onde a soma de retângulos é só uma estimativa.
/// </summary>
public static class SaintVenantTorsion
{
    /// <summary>J da seção cujo contorno são os laços dados (furos descontam pela regra par-ímpar).</summary>
    /// <param name="cells">Células na maior dimensão da malha grossa; a fina tem o dobro.</param>
    public static double Of(IEnumerable<IReadOnlyList<(double X, double Y)>> loops, int cells = 120)
    {
        var l = loops.Select(x => x.ToArray()).ToList();
        var coarse = Solve(l, cells);
        var fine = Solve(l, 2 * cells);
        return 2 * fine - coarse; // erro da malha em escada é de 1ª ordem
    }

    private static double Solve(List<(double X, double Y)[]> loops, int cells)
    {
        double x0 = loops.Min(l => l.Min(p => p.X)), x1 = loops.Max(l => l.Max(p => p.X));
        double y0 = loops.Min(l => l.Min(p => p.Y)), y1 = loops.Max(l => l.Max(p => p.Y));
        var h = Math.Max(x1 - x0, y1 - y0) / cells;
        int nx = (int)Math.Ceiling((x1 - x0) / h) + 1, ny = (int)Math.Ceiling((y1 - y0) / h) + 1;

        // Nós internos: centro de cada célula da malha, dentro da seção (varredura por linha).
        var index = new int[nx, ny];
        var count = 0;
        for (var j = 0; j < ny; j++)
        {
            var y = y0 + (j + 0.5) * h;
            var xs = new List<double>();
            foreach (var l in loops)
                for (var i = 0; i < l.Length; i++)
                {
                    var (a, c) = (l[i], l[(i + 1) % l.Length]);
                    if (a.Y <= y != c.Y <= y) xs.Add(a.X + (y - a.Y) / (c.Y - a.Y) * (c.X - a.X));
                }
            xs.Sort();
            for (var i = 0; i < nx; i++)
            {
                var x = x0 + (i + 0.5) * h;
                var inside = xs.Count(v => v < x) % 2 == 1;
                index[i, j] = inside ? count++ : -1;
            }
        }
        if (count == 0) return 0;

        // Gradiente conjugado para A·φ = 2h², A = 4φ − Σ vizinhos (vizinho fora vale zero).
        var phi = new double[count];
        var r = new double[count];
        Array.Fill(r, 2 * h * h);
        var p = (double[])r.Clone();
        var ap = new double[count];
        var rr = r.Sum(v => v * v);
        for (var it = 0; it < 20 * cells && rr > 1e-30 * count; it++)
        {
            for (var i = 0; i < nx; i++)
                for (var j = 0; j < ny; j++)
                {
                    var k = index[i, j];
                    if (k < 0) continue;
                    var s = 4 * p[k];
                    if (i > 0 && index[i - 1, j] >= 0) s -= p[index[i - 1, j]];
                    if (i < nx - 1 && index[i + 1, j] >= 0) s -= p[index[i + 1, j]];
                    if (j > 0 && index[i, j - 1] >= 0) s -= p[index[i, j - 1]];
                    if (j < ny - 1 && index[i, j + 1] >= 0) s -= p[index[i, j + 1]];
                    ap[k] = s;
                }
            double pap = 0;
            for (var k = 0; k < count; k++) pap += p[k] * ap[k];
            var alpha = rr / pap;
            double rr2 = 0;
            for (var k = 0; k < count; k++)
            {
                phi[k] += alpha * p[k];
                r[k] -= alpha * ap[k];
                rr2 += r[k] * r[k];
            }
            var beta = rr2 / rr;
            rr = rr2;
            for (var k = 0; k < count; k++) p[k] = r[k] + beta * p[k];
        }
        return 2 * phi.Sum() * h * h;
    }
}
