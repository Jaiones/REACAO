namespace Reacao.Solver.Linear;

/// <summary>
/// GMRES com reinício e pré-condicionamento à direita (Saad e Schultz, 1986; Saad, <i>Iterative Methods for Sparse
/// Linear Systems</i>, 2ª ed., SIAM, 2003, alg. 9.5): resolve A·x = b para A não simétrica, minimizando o resíduo no
/// subespaço de Krylov de A·M⁻¹. Com M próximo de A (por exemplo a parte simétrica fatorada) converge em poucas
/// iterações.
/// </summary>
internal static class Gmres
{
    /// <summary>
    /// Resolve A·x = b. <paramref name="multiply"/> calcula A·v e <paramref name="precondition"/> calcula M⁻¹·v.
    /// Devolve a solução e se o resíduo relativo ficou abaixo da tolerância.
    /// </summary>
    public static (double[] X, bool Converged, int Iterations) Solve(
        Func<double[], double[]> multiply, Func<double[], double[]> precondition, double[] b,
        double tolerance = 1e-12, int restart = 40, int maxIterations = 400)
    {
        var n = b.Length;
        var x = new double[n];
        var bNorm = Norm(b);
        if (bNorm == 0)
        {
            return (x, true, 0);
        }

        var total = 0;
        while (total < maxIterations)
        {
            var ax = multiply(x);
            var r = new double[n];
            for (var i = 0; i < n; i++)
            {
                r[i] = b[i] - ax[i];
            }

            var beta = Norm(r);
            if (beta <= tolerance * bNorm)
            {
                return (x, true, total);
            }

            var m = Math.Min(restart, maxIterations - total);
            var v = new double[m + 1][];
            var z = new double[m][];
            var h = new double[m + 1, m];
            var cs = new double[m];
            var sn = new double[m];
            var g = new double[m + 1];
            g[0] = beta;
            v[0] = r.Select(ri => ri / beta).ToArray();
            var k = 0;
            for (; k < m; k++)
            {
                total++;
                z[k] = precondition(v[k]);
                var w = multiply(z[k]);

                // Gram–Schmidt modificado.
                for (var j = 0; j <= k; j++)
                {
                    var hj = Dot(w, v[j]);
                    h[j, k] = hj;
                    for (var i = 0; i < n; i++)
                    {
                        w[i] -= hj * v[j][i];
                    }
                }

                var wNorm = Norm(w);
                h[k + 1, k] = wNorm;
                v[k + 1] = wNorm > 0 ? w.Select(wi => wi / wNorm).ToArray() : new double[n];

                // Rotações de Givens já aplicadas e a nova.
                for (var j = 0; j < k; j++)
                {
                    var t = cs[j] * h[j, k] + sn[j] * h[j + 1, k];
                    h[j + 1, k] = -sn[j] * h[j, k] + cs[j] * h[j + 1, k];
                    h[j, k] = t;
                }

                var denom = Math.Sqrt(h[k, k] * h[k, k] + h[k + 1, k] * h[k + 1, k]);
                cs[k] = denom == 0 ? 1 : h[k, k] / denom;
                sn[k] = denom == 0 ? 0 : h[k + 1, k] / denom;
                h[k, k] = denom;
                h[k + 1, k] = 0;
                g[k + 1] = -sn[k] * g[k];
                g[k] = cs[k] * g[k];

                if (Math.Abs(g[k + 1]) <= tolerance * bNorm || wNorm == 0)
                {
                    k++;
                    break;
                }
            }

            // Retrossubstituição de H·y = g e x += Z·y.
            var y = new double[k];
            for (var i = k - 1; i >= 0; i--)
            {
                var s = g[i];
                for (var j = i + 1; j < k; j++)
                {
                    s -= h[i, j] * y[j];
                }

                y[i] = h[i, i] == 0 ? 0 : s / h[i, i];
            }

            for (var j = 0; j < k; j++)
            {
                for (var i = 0; i < n; i++)
                {
                    x[i] += y[j] * z[j][i];
                }
            }
        }

        var final = multiply(x);
        var residual = Math.Sqrt(b.Select((bi, i) => (bi - final[i]) * (bi - final[i])).Sum());
        return (x, residual <= tolerance * bNorm, total);
    }

    private static double Dot(double[] a, double[] b)
    {
        var s = 0.0;
        for (var i = 0; i < a.Length; i++)
        {
            s += a[i] * b[i];
        }

        return s;
    }

    private static double Norm(double[] a) => Math.Sqrt(Dot(a, a));
}
