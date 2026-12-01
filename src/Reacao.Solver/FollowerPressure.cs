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
        if (x.Length is 3 or 6)
        {
            // Triângulo plano pelos três vértices; com seis nós (face do tetraedro de 10 nós) a carga uniforme vai
            // toda para os nós de meio de lado, um terço para cada.
            var n = Cross(
                new[] { x[1][0] - x[0][0], x[1][1] - x[0][1], x[1][2] - x[0][2] },
                new[] { x[2][0] - x[0][0], x[2][1] - x[0][1], x[2][2] - x[0][2] });
            for (var i = 0; i < 3; i++)
            {
                var weight = x.Length == 3
                    ? (2 * pressure[i] + pressure[(i + 1) % 3] + pressure[(i + 2) % 3]) / 24
                    : pressure.Average() / 6;
                for (var c = 0; c < 3; c++)
                {
                    force[3 * (x.Length == 3 ? i : 3 + i) + c] = weight * n[c];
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
