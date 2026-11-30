namespace Reacao.Solver.Linear;

/// <summary>
/// Fatoração de Cholesky densa (K = L·Lᵀ) para matrizes simétricas positivas definidas.
/// Suficiente para a v0.1; um solver esparso entra quando os modelos crescerem (ver mapa mental, galho Motores).
/// </summary>
public sealed class Cholesky
{
    private readonly double[,] _l;
    private readonly int _n;

    private Cholesky(double[,] l, int n)
    {
        _l = l;
        _n = n;
    }

    /// <summary>
    /// Fatora a matriz. Retorna <c>null</c> e o índice do primeiro pivô nulo ou negativo quando a matriz
    /// não é positiva definida (no contexto estrutural: mecanismo ou grau de liberdade sem rigidez).
    /// </summary>
    public static Cholesky? TryFactor(double[,] a, out int failedIndex, double relativeTolerance = 1e-12)
    {
        var n = a.GetLength(0);
        var l = new double[n, n];

        var maxDiagonal = 0.0;
        for (var i = 0; i < n; i++)
        {
            maxDiagonal = Math.Max(maxDiagonal, Math.Abs(a[i, i]));
        }

        var tolerance = relativeTolerance * Math.Max(maxDiagonal, double.Epsilon);

        for (var j = 0; j < n; j++)
        {
            var sum = a[j, j];
            for (var k = 0; k < j; k++)
            {
                sum -= l[j, k] * l[j, k];
            }

            if (sum <= tolerance)
            {
                failedIndex = j;
                return null;
            }

            var ljj = Math.Sqrt(sum);
            l[j, j] = ljj;

            for (var i = j + 1; i < n; i++)
            {
                var s = a[i, j];
                for (var k = 0; k < j; k++)
                {
                    s -= l[i, k] * l[j, k];
                }

                l[i, j] = s / ljj;
            }
        }

        failedIndex = -1;
        return new Cholesky(l, n);
    }

    /// <summary>Resolve K·x = b.</summary>
    public double[] Solve(double[] b)
    {
        var y = new double[_n];
        for (var i = 0; i < _n; i++)
        {
            var s = b[i];
            for (var k = 0; k < i; k++)
            {
                s -= _l[i, k] * y[k];
            }

            y[i] = s / _l[i, i];
        }

        var x = new double[_n];
        for (var i = _n - 1; i >= 0; i--)
        {
            var s = y[i];
            for (var k = i + 1; k < _n; k++)
            {
                s -= _l[k, i] * x[k];
            }

            x[i] = s / _l[i, i];
        }

        return x;
    }

    /// <summary>Resolve L·y = b (substituição direta).</summary>
    public double[] ForwardSolve(double[] b)
    {
        var y = new double[_n];
        for (var i = 0; i < _n; i++)
        {
            var s = b[i];
            for (var k = 0; k < i; k++)
            {
                s -= _l[i, k] * y[k];
            }

            y[i] = s / _l[i, i];
        }

        return y;
    }

    /// <summary>Resolve Lᵀ·x = y (substituição inversa).</summary>
    public double[] BackSolve(double[] y)
    {
        var x = new double[_n];
        for (var i = _n - 1; i >= 0; i--)
        {
            var s = y[i];
            for (var k = i + 1; k < _n; k++)
            {
                s -= _l[k, i] * x[k];
            }

            x[i] = s / _l[i, i];
        }

        return x;
    }
}
