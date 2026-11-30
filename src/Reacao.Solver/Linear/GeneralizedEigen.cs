namespace Reacao.Solver.Linear;

/// <summary>
/// Problema de autovalores generalizado simétrico B·φ = μ·K·φ, com K positiva definida.
/// Reduz ao problema padrão pela fatoração de Cholesky K = L·Lᵀ: C = L⁻¹·B·L⁻ᵀ, C·y = μ·y, φ = L⁻ᵀ·y
/// (transformação à forma padrão; Cook, Malkus e Plesha, 3ª ed., apêndice C). Os autovetores saem normalizados com φᵀ·K·φ = 1.
/// Escrito com a rigidez do lado direito, serve para a flambagem (B = −Kg, μ = 1/λ) e para a vibração
/// (B = M, μ = 1/ω²) mesmo quando B é singular, como a massa concentrada sem inércia de rotação.
/// </summary>
internal static class GeneralizedEigen
{
    /// <summary>Devolve os pares (μ, φ) em ordem decrescente de μ.</summary>
    public static (double[] Values, double[][] Vectors) Solve(Cholesky stiffness, double[,] b)
    {
        var n = b.GetLength(0);

        // W = L⁻¹·B (coluna a coluna) e C = W·L⁻ᵀ = (L⁻¹·Wᵀ)ᵀ.
        var w = new double[n, n];
        var column = new double[n];
        for (var j = 0; j < n; j++)
        {
            for (var i = 0; i < n; i++)
            {
                column[i] = b[i, j];
            }

            var y = stiffness.ForwardSolve(column);
            for (var i = 0; i < n; i++)
            {
                w[i, j] = y[i];
            }
        }

        var c = new double[n, n];
        for (var i = 0; i < n; i++)
        {
            for (var j = 0; j < n; j++)
            {
                column[j] = w[i, j];
            }

            var y = stiffness.ForwardSolve(column);
            for (var j = 0; j < n; j++)
            {
                c[i, j] = y[j];
            }
        }

        // Simetriza para tirar o arredondamento.
        for (var i = 0; i < n; i++)
        {
            for (var j = i + 1; j < n; j++)
            {
                c[i, j] = c[j, i] = 0.5 * (c[i, j] + c[j, i]);
            }
        }

        var (values, vectors) = SymmetricEigen.DecomposeTridiagonal(c);
        var order = Enumerable.Range(0, n).OrderByDescending(i => values[i]).ToArray();
        var sortedValues = new double[n];
        var sortedVectors = new double[n][];
        for (var e = 0; e < n; e++)
        {
            var source = order[e];
            for (var i = 0; i < n; i++)
            {
                column[i] = vectors[i, source];
            }

            sortedValues[e] = values[source];
            sortedVectors[e] = stiffness.BackSolve(column);
        }

        return (sortedValues, sortedVectors);
    }
}
