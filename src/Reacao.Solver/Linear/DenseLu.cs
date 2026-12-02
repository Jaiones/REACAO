namespace Reacao.Solver.Linear;

/// <summary>Sistema linear denso geral (matriz não simétrica ou indefinida): eliminação de Gauss com pivotamento parcial.</summary>
internal static class DenseLu
{
    /// <summary>Resolve A·x = b. Lança <see cref="InvalidOperationException"/> se a matriz for singular.</summary>
    public static double[] Solve(double[,] matrix, double[] rhs)
    {
        var n = rhs.Length;
        var a = (double[,])matrix.Clone();
        var b = (double[])rhs.Clone();
        var scale = 0.0;
        foreach (var v in a)
        {
            scale = Math.Max(scale, Math.Abs(v));
        }

        for (var k = 0; k < n; k++)
        {
            var pivot = k;
            for (var i = k + 1; i < n; i++)
            {
                if (Math.Abs(a[i, k]) > Math.Abs(a[pivot, k]))
                {
                    pivot = i;
                }
            }

            if (Math.Abs(a[pivot, k]) <= 1e-14 * scale)
            {
                throw new InvalidOperationException("Sistema singular.").With("MATRIZ_SINGULAR");
            }

            if (pivot != k)
            {
                for (var j = k; j < n; j++)
                {
                    (a[k, j], a[pivot, j]) = (a[pivot, j], a[k, j]);
                }

                (b[k], b[pivot]) = (b[pivot], b[k]);
            }

            for (var i = k + 1; i < n; i++)
            {
                var factor = a[i, k] / a[k, k];
                if (factor == 0)
                {
                    continue;
                }

                for (var j = k + 1; j < n; j++)
                {
                    a[i, j] -= factor * a[k, j];
                }

                b[i] -= factor * b[k];
            }
        }

        var x = new double[n];
        for (var i = n - 1; i >= 0; i--)
        {
            var s = b[i];
            for (var j = i + 1; j < n; j++)
            {
                s -= a[i, j] * x[j];
            }

            x[i] = s / a[i, i];
        }

        return x;
    }

    /// <summary>
    /// Fatora A uma vez (pivotamento parcial) e devolve a resolução de A·x = b e o sinal do determinante. Nulo se a
    /// matriz for singular.
    /// </summary>
    public static (Func<double[], double[]> Solve, int Sign)? Factor(double[,] matrix)
    {
        var n = matrix.GetLength(0);
        var a = (double[,])matrix.Clone();
        var perm = Enumerable.Range(0, n).ToArray();
        var sign = 1;
        var scale = 0.0;
        foreach (var v in a)
        {
            scale = Math.Max(scale, Math.Abs(v));
        }

        for (var k = 0; k < n; k++)
        {
            var pivot = k;
            for (var i = k + 1; i < n; i++)
            {
                if (Math.Abs(a[i, k]) > Math.Abs(a[pivot, k]))
                {
                    pivot = i;
                }
            }

            if (Math.Abs(a[pivot, k]) <= 1e-14 * scale)
            {
                return null;
            }

            if (pivot != k)
            {
                for (var j = 0; j < n; j++)
                {
                    (a[k, j], a[pivot, j]) = (a[pivot, j], a[k, j]);
                }

                (perm[k], perm[pivot]) = (perm[pivot], perm[k]);
                sign = -sign;
            }

            if (a[k, k] < 0)
            {
                sign = -sign;
            }

            for (var i = k + 1; i < n; i++)
            {
                var factor = a[i, k] /= a[k, k];
                if (factor == 0)
                {
                    continue;
                }

                for (var j = k + 1; j < n; j++)
                {
                    a[i, j] -= factor * a[k, j];
                }
            }
        }

        double[] Solve(double[] rhs)
        {
            var x = new double[n];
            for (var i = 0; i < n; i++)
            {
                var s = rhs[perm[i]];
                for (var j = 0; j < i; j++)
                {
                    s -= a[i, j] * x[j];
                }

                x[i] = s;
            }

            for (var i = n - 1; i >= 0; i--)
            {
                var s = x[i];
                for (var j = i + 1; j < n; j++)
                {
                    s -= a[i, j] * x[j];
                }

                x[i] = s / a[i, i];
            }

            return x;
        }

        return (Solve, sign);
    }
}
