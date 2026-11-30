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
                throw new InvalidOperationException("Sistema singular.");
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
}
