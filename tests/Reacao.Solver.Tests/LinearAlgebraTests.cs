using Reacao.Solver.Linear;
using Xunit;

namespace Reacao.Solver.Tests;

/// <summary>Solvers lineares internos, contra a eliminação de Gauss densa.</summary>
public class LinearAlgebraTests
{
    /// <summary>
    /// Matriz não simétrica esparsa do tipo da tangente dos isoladores: parte simétrica positiva definida (laplaciano
    /// de uma malha 2D) mais termos antissimétricos de acoplamento. A solução por GMRES pré-condicionado pela parte
    /// simétrica (caminho acima do limite denso) tem de coincidir com a do LU denso.
    /// </summary>
    [Fact]
    public void Tangente_nao_simetrica_grande_por_GMRES_coincide_com_LU_denso()
    {
        const int side = 18, n = side * side;
        var a = new SparseMatrix(n);
        var random = new Random(7);
        for (var r = 0; r < side; r++)
        {
            for (var c = 0; c < side; c++)
            {
                var i = r * side + c;
                a[i, i] += 4.5;
                foreach (var (dr, dc) in new[] { (0, 1), (1, 0) })
                {
                    if (r + dr >= side || c + dc >= side)
                    {
                        continue;
                    }

                    var j = (r + dr) * side + c + dc;
                    var skew = 0.6 * (random.NextDouble() - 0.5);
                    a[i, j] += -1 + skew;
                    a[j, i] += -1 - skew;
                }
            }
        }

        var b = Enumerable.Range(0, n).Select(i => Math.Sin(0.37 * i) + 0.1).ToArray();
        var dense = DenseLu.Solve(a.ToDense(), b);
        var iterative = NonlinearLinkAnalysis.Factor(a, n, nonsymmetric: true, denseLimit: 0)!(b);
        var error = dense.Zip(iterative, (x, y) => Math.Abs(x - y)).Max() / dense.Max(Math.Abs);
        Assert.True(error < 1e-10, $"Erro relativo {error:E2}");

        // A parte simétrica sozinha (comportamento anterior) não dá a mesma solução.
        var symmetric = new SparseMatrix(n);
        for (var i = 0; i < n; i++)
        {
            foreach (var (j, value) in a.Row(i))
            {
                symmetric[i, j] += 0.5 * value;
                symmetric[j, i] += 0.5 * value;
            }
        }

        var approximate = Cholesky.TryFactor(symmetric, out _)!.Solve(b);
        Assert.True(dense.Zip(approximate, (x, y) => Math.Abs(x - y)).Max() / dense.Max(Math.Abs) > 1e-3);
    }
}
