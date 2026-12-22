using Reacao.Solver.Linear;
using Xunit;

namespace Reacao.Solver.Tests;

/// <summary>
/// Pivô nulo na fatoração sem pivotamento. Pela matriz, um elo de 10⁹ faz de uma rigidez de 4·10⁻³ (casca
/// plastificada) um pivô nulo; pela linha, não, e uma linha que só depende de outra continua singular.
/// </summary>
public class SkylinePivotTests
{
    private static SparseMatrix LinkAndSoftRow()
    {
        var k = new SparseMatrix(3);
        k[0, 0] = 1e9;
        k[0, 1] = -1e9;
        k[1, 0] = -1e9;
        k[1, 1] = 1e9 + 1;
        k[2, 2] = 4e-3;
        return k;
    }

    [Fact]
    public void Per_row_pivot_accepts_a_soft_row_next_to_a_stiff_link()
    {
        Assert.Throws<InvalidOperationException>(() => ComplexSkyline.Solve(LinkAndSoftRow(), null, [0, 0, 1]));
        var x = ComplexSkyline.Solve(LinkAndSoftRow(), null, [0, 0, 1], perRow: true).Select(v => v.Real).ToArray();
        Assert.Equal(250, x[2], 9);
    }

    [Fact]
    public void Dependent_row_is_still_singular_per_row()
    {
        var k = new SparseMatrix(2);
        k[0, 0] = 4e-3;
        k[0, 1] = -4e-3;
        k[1, 0] = -4e-3;
        k[1, 1] = 4e-3;
        Assert.Throws<InvalidOperationException>(() => ComplexSkyline.Solve(k, null, [1, 0], perRow: true));
    }

    [Fact]
    public void Real_ldl_has_the_same_pivot_rules()
    {
        Assert.Throws<InvalidOperationException>(() => SkylineLdl.Factor(LinkAndSoftRow()));
        Assert.Equal(250, SkylineLdl.Factor(LinkAndSoftRow(), perRow: true).Solve([0, 0, 1])[2], 9);
        var k = new SparseMatrix(2);
        k[0, 0] = 4e-3;
        k[0, 1] = -4e-3;
        k[1, 0] = -4e-3;
        k[1, 1] = 4e-3;
        Assert.Throws<InvalidOperationException>(() => SkylineLdl.Factor(k, perRow: true));
    }

    /// <summary>
    /// Matriz simétrica indefinida e esparsa (faixa com um pivô negativo no meio), grande o bastante para a
    /// renumeração: L·D·Lᵀ real e a fatoração complexa dão a mesma solução, e K·x devolve b.
    /// </summary>
    [Fact]
    public void Real_ldl_solves_an_indefinite_banded_matrix_like_the_complex_one()
    {
        const int n = 600;
        var random = new Random(7);
        var k = new SparseMatrix(n);
        for (var i = 0; i < n; i++)
        {
            k[i, i] = i == n / 2 ? -3 : 4 + random.NextDouble();
            foreach (var j in new[] { i + 1, i + 7 }.Where(j => j < n))
            {
                var v = random.NextDouble() - 0.5;
                k[i, j] = v;
                k[j, i] = v;
            }
        }

        var b = Enumerable.Range(0, n).Select(_ => random.NextDouble()).ToArray();
        var lu = SkylineLdl.Factor(k);
        var x = lu.Solve(b);
        var reference = ComplexSkyline.Solve(k, null, b).Select(v => v.Real).ToArray();
        var kx = k.Multiply(x);
        for (var i = 0; i < n; i++)
        {
            Assert.Equal(reference[i], x[i], 10);
            Assert.Equal(b[i], kx[i], 10);
        }

        Assert.Equal(x, lu.Solve(b));
    }
}
