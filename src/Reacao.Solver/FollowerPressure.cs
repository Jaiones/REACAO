namespace Reacao.Solver;

/// <summary>
/// Pressão seguidora (normal à superfície deformada e proporcional à área deformada) em faces de três, quatro ou seis
/// nós: forças nodais na posição atual e a rigidez de carga. Usada nos grandes deslocamentos e na flambagem.
/// </summary>
internal static class FollowerPressure
{
    /// <summary>Forças nodais p·∫ N·(∂x/∂ξ × ∂x/∂η) dξ dη (3 por nó) com os nós em <paramref name="x"/>.</summary>
    public static double[] Forces(double[][] x, double[] pressure)
    {
        static double[] Cross(double[] a, double[] b) =>
            new[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] };
        var force = new double[3 * x.Length];
        if (x.Length == 3)
        {
            // Triângulo plano: n = (x1 − x0) × (x2 − x0) constante e pressão linear entre os vértices.
            var n = Cross(
                new[] { x[1][0] - x[0][0], x[1][1] - x[0][1], x[1][2] - x[0][2] },
                new[] { x[2][0] - x[0][0], x[2][1] - x[0][1], x[2][2] - x[0][2] });
            for (var i = 0; i < 3; i++)
            {
                var weight = (2 * pressure[i] + pressure[(i + 1) % 3] + pressure[(i + 2) % 3]) / 24;
                for (var c = 0; c < 3; c++)
                {
                    force[3 * i + c] = weight * n[c];
                }
            }

            return force;
        }

        if (x.Length == 6)
        {
            // Triângulo quadrático (face do tetraedro de 10 nós), curvo se os nós de meio de lado saem do plano dos
            // vértices: ∫ N·p·(∂x/∂r × ∂x/∂s) dr ds com as funções de forma do 2º grau e a regra de 6 pontos de grau 4
            // (Dunavant, 1985). No triângulo plano com pressão uniforme dá nada nos cantos e um terço da força em cada
            // nó de meio de lado.
            foreach (var (shape, dr, ds, weight) in Quadratic6())
            {
                var g1 = new double[3];
                var g2 = new double[3];
                var value = 0.0;
                for (var i = 0; i < 6; i++)
                {
                    value += shape[i] * pressure[i];
                    for (var c = 0; c < 3; c++)
                    {
                        g1[c] += dr[i] * x[i][c];
                        g2[c] += ds[i] * x[i][c];
                    }
                }

                var n = Cross(g1, g2);
                for (var i = 0; i < 6; i++)
                {
                    for (var c = 0; c < 3; c++)
                    {
                        force[3 * i + c] += weight * value * shape[i] * n[c];
                    }
                }
            }

            return force;
        }

        var g = 1 / Math.Sqrt(3);
        double[] xi = { -1, 1, 1, -1 }, eta = { -1, -1, 1, 1 };
        foreach (var a in new[] { -g, g })
        {
            foreach (var b in new[] { -g, g })
            {
                var g1 = new double[3];
                var g2 = new double[3];
                var shape = new double[4];
                for (var i = 0; i < 4; i++)
                {
                    shape[i] = (1 + xi[i] * a) * (1 + eta[i] * b) / 4;
                    for (var c = 0; c < 3; c++)
                    {
                        g1[c] += xi[i] * (1 + eta[i] * b) / 4 * x[i][c];
                        g2[c] += eta[i] * (1 + xi[i] * a) / 4 * x[i][c];
                    }
                }

                var n = Cross(g1, g2);
                var value = shape[0] * pressure[0] + shape[1] * pressure[1] + shape[2] * pressure[2] + shape[3] * pressure[3];
                for (var i = 0; i < 4; i++)
                {
                    for (var c = 0; c < 3; c++)
                    {
                        force[3 * i + c] += value * shape[i] * n[c];
                    }
                }
            }
        }

        return force;
    }

    /// <summary>
    /// Pontos da regra de 6 pontos de grau 4 no triângulo (Dunavant, "High degree efficient symmetrical Gaussian
    /// quadrature rules for the triangle", 1985), com as funções de forma do triângulo de 6 nós (vértices 0, 1, 2 e
    /// meios dos lados 0-1, 1-2 e 2-0) e as derivadas em r e s; os pesos já incluem a área 1/2 do triângulo natural.
    /// </summary>
    internal static IEnumerable<(double[] Shape, double[] Dr, double[] Ds, double Weight)> Quadratic6()
    {
        const double a1 = 0.445948490915965, b1 = 0.108103018168070, w1 = 0.223381589678011;
        const double a2 = 0.091576213509771, b2 = 0.816847572980459, w2 = 0.109951743655322;
        var points = new (double L1, double L2, double L3, double W)[]
        {
            (b1, a1, a1, w1), (a1, b1, a1, w1), (a1, a1, b1, w1),
            (b2, a2, a2, w2), (a2, b2, a2, w2), (a2, a2, b2, w2),
        };
        foreach (var (l1, l2, l3, w) in points)
        {
            // L1 = 1 − r − s, L2 = r, L3 = s.
            var shape = new[] { l1 * (2 * l1 - 1), l2 * (2 * l2 - 1), l3 * (2 * l3 - 1), 4 * l1 * l2, 4 * l2 * l3, 4 * l3 * l1 };
            var dr = new[] { -(4 * l1 - 1), 4 * l2 - 1, 0, 4 * (l1 - l2), 4 * l3, -4 * l3 };
            var ds = new[] { -(4 * l1 - 1), 0, 4 * l3 - 1, -4 * l2, 4 * l2, 4 * (l1 - l3) };
            yield return (shape, dr, ds, w / 2);
        }
    }

    /// <summary>
    /// Rigidez de carga −∂f/∂x (3 por nó, translações) na posição <paramref name="x"/>, por diferenças centrais (as
    /// forças são quadráticas nas coordenadas, então a diferença central é exata a menos do arredondamento).
    /// Não é simétrica num elemento isolado; numa superfície fechada (ou com bordas fixas) a soma é.
    /// </summary>
    public static double[,] LoadStiffness(double[][] x, double[] pressure)
    {
        var count = x.Length;
        var k = new double[3 * count, 3 * count];
        var size = 0.0;
        for (var i = 1; i < count; i++)
        {
            size = Math.Max(size, Math.Sqrt(Enumerable.Range(0, 3).Sum(c => Math.Pow(x[i][c] - x[0][c], 2))));
        }

        var step = 1e-6 * size;
        var work = x.Select(p => (double[])p.Clone()).ToArray();
        for (var j = 0; j < count; j++)
        {
            for (var cj = 0; cj < 3; cj++)
            {
                var saved = work[j][cj];
                work[j][cj] = saved + step;
                var plus = Forces(work, pressure);
                work[j][cj] = saved - step;
                var minus = Forces(work, pressure);
                work[j][cj] = saved;
                for (var r = 0; r < 3 * count; r++)
                {
                    k[r, 3 * j + cj] = -(plus[r] - minus[r]) / (2 * step);
                }
            }
        }

        return k;
    }
}
