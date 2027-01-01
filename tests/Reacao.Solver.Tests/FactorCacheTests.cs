using Reacao.Solver.Linear;

namespace Reacao.Solver.Tests;

public class FactorCacheTests
{
    /// <summary>Combinações em paralelo que pedem a mesma matriz: uma fatora, as outras esperam e leem a dela.</summary>
    [Fact]
    public void Same_matrix_asked_in_parallel_is_factored_once()
    {
        var cache = new LinearStaticAnalysis.FactorCache();
        var made = 0;
        SparseMatrix Matrix(double diagonal) => SparseMatrix.FromDense(new[,] { { diagonal, 1 }, { 1, diagonal } });
        Cholesky? Ask(double diagonal)
        {
            var a = Matrix(diagonal);
            return cache.GetOrFactor(a, () =>
            {
                Interlocked.Increment(ref made);
                Thread.Sleep(20); // as outras chegam com a conta no meio
                return Cholesky.TryFactor(a, out _);
            });
        }

        Parallel.For(0, 16, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i => Assert.NotNull(Ask(i % 2 == 0 ? 4 : 5)));

        Assert.Equal(2, made);
        Assert.Equal(2, cache.Factored);
        // Sem solução não se guarda nada: quem pedir de novo tenta de novo.
        Assert.Null(Ask(0.5));
        Assert.Null(Ask(0.5));
        Assert.Equal(4, made);
    }
}
