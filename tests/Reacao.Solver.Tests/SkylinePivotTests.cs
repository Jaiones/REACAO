using Reacao.Solver.Linear;
using Xunit;

namespace Reacao.Solver.Tests;

/// <summary>
/// Pivô nulo na fatoração sem pivotamento: a tolerância é relativa à escala de cada linha. Um elo de 10⁹ não faz de
/// uma rigidez de 4·10⁻³ (casca plastificada) um pivô nulo, e uma linha que só depende de outra continua singular.
/// </summary>
public class SkylinePivotTests
{
    [Fact]
    public void Small_stiffness_next_to_a_stiff_link_is_not_singular()
    {
        var k = new SparseMatrix(3);
        k[0, 0] = 1e9;
        k[0, 1] = -1e9;
        k[1, 0] = -1e9;
        k[1, 1] = 1e9 + 1;
        k[2, 2] = 4e-3;
        var x = ComplexSkyline.Solve(k, null, [0, 0, 1]).Select(v => v.Real).ToArray();
        Assert.Equal(250, x[2], 9);
    }

    [Fact]
    public void Dependent_row_is_still_singular()
    {
        var k = new SparseMatrix(2);
        k[0, 0] = 4e-3;
        k[0, 1] = -4e-3;
        k[1, 0] = -4e-3;
        k[1, 1] = 4e-3;
        Assert.Throws<InvalidOperationException>(() => ComplexSkyline.Solve(k, null, [1, 0]));
    }
}
