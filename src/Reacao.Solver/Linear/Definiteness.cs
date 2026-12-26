namespace Reacao.Solver.Linear;

/// <summary>
/// Confere que K é positiva definida com a fatoração P = L·Lᵀ de uma matriz vizinha, sem fatorar K: Lanczos com
/// partida ao acaso em C = L⁻¹·K·L⁻ᵀ, que tem os mesmos sinais de autovalor que K (lei da inércia de Sylvester).
/// Se C tivesse autovalor ≤ 0 e, em k passos, o menor valor de Ritz θ₁ ainda fosse positivo, o erro relativo seria
/// de pelo menos ε = θ₁/θₖ, e a chance disso é menor que 1,648·√n·e^(−√ε·(2k−1)): Kuczyński e Woźniakowski,
/// "Estimating the largest eigenvalue by the power and Lanczos algorithms with a random start", SIAM J. Matrix Anal.
/// Appl. 13(4), 1992. Longe da flambagem bastam cerca de 12 passos, cada um com o custo de uma substituição.
/// </summary>
internal static class Definiteness
{
    private const double FailureChance = 1e-6;
    private const int MaxSteps = 30;

    /// <summary>Verdadeiro quando K é positiva definida; falso = não é, ou está perto da singularidade: fatore K.</summary>
    public static bool Confirm(SparseMatrix k, Cholesky nearby)
    {
        var n = k.Size;
        var random = new Random(1);
        var v = new double[n];
        for (var i = 0; i < n; i++)
        {
            // Normal padrão (Box-Muller): a direção sai uniforme na esfera, como pede o teorema.
            v[i] = Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble());
        }

        Scale(v, 1 / Math.Sqrt(Cholesky.Dot(v, v)));
        var previous = new double[n];
        var tridiagonal = new double[MaxSteps, MaxSteps];
        var beta = 0.0;
        var (x, kx, work, w) = (new double[n], new double[n], new double[n], new double[n]);
        for (var step = 1; step <= MaxSteps; step++)
        {
            nearby.BackSolve(v, x, work);
            k.Multiply(x, kx);
            nearby.ForwardSolve(kx, w);
            var alpha = Cholesky.Dot(w, v);
            for (var i = 0; i < n; i++)
            {
                w[i] -= alpha * v[i] + beta * previous[i];
            }

            tridiagonal[step - 1, step - 1] = alpha;
            var leading = new double[step, step];
            for (var i = 0; i < step; i++)
            {
                for (var j = Math.Max(0, i - 1); j < Math.Min(step, i + 2); j++)
                {
                    leading[i, j] = tridiagonal[i, j];
                }
            }

            var ritz = SymmetricEigen.Decompose(leading).Values;
            var (low, high) = (ritz.Min(), ritz.Max());
            if (!(low > 0))
            {
                return false;
            }

            if (1.648 * Math.Sqrt(n) * Math.Exp(-Math.Sqrt(low / high) * (2 * step - 1)) < FailureChance)
            {
                return true;
            }

            beta = Math.Sqrt(Cholesky.Dot(w, w));
            if (step == MaxSteps || !(beta > 0))
            {
                return false;
            }

            tridiagonal[step - 1, step] = tridiagonal[step, step - 1] = beta;
            Scale(w, 1 / beta);
            (previous, v, w) = (v, w, previous);
        }

        return false;
    }

    private static void Scale(double[] x, double factor)
    {
        for (var i = 0; i < x.Length; i++)
        {
            x[i] *= factor;
        }
    }
}
