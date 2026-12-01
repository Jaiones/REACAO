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

    /// <summary>
    /// Coluna de Ziegler (duas barras rígidas de comprimento l com molas de giro k, força P no topo; Ziegler, 1952;
    /// Bažant e Cedolin, Stability of Structures, 1991, seção 3.1), com a força inclinada de η vezes o giro da barra de
    /// cima (η = 0: direção fixa; η = 1: seguidora). Equações (K − P·l·A)·θ = 0, K = k[2 −1; −1 1],
    /// A = [1 −η; 0 1 − η]. Com η ≤ 5/9 há carga crítica estática P·l/k = [3 − √(9 − 4/(1 − η))]/2 (η = 0: 0,382;
    /// η = 0,3: 0,594); com η = 1 não há raiz real (a coluna só perde a estabilidade por flutter, em P·l/k = 2,086).
    /// A iteração não simétrica da flambagem parte do problema simetrizado, como na análise.
    /// </summary>
    [Theory]
    [InlineData(0.0)]
    [InlineData(0.3)]
    [InlineData(0.5)]
    [InlineData(1.0)]
    public void Coluna_de_Ziegler_com_forca_parcialmente_seguidora(double eta)
    {
        double[,] k = { { 2, -1 }, { -1, 1 } };
        double[,] g = { { -1, eta }, { 0, -(1 - eta) } };

        // Ponto de partida: menor autovalor positivo do problema simetrizado (K + λ·Gs)·x = 0.
        double[,] gs = { { g[0, 0], (g[0, 1] + g[1, 0]) / 2 }, { (g[0, 1] + g[1, 0]) / 2, g[1, 1] } };
        double a = gs[0, 0] * gs[1, 1] - gs[0, 1] * gs[0, 1];
        double b = k[0, 0] * gs[1, 1] + k[1, 1] * gs[0, 0] - 2 * k[0, 1] * gs[0, 1];
        double c = k[0, 0] * k[1, 1] - k[0, 1] * k[0, 1];
        var roots = new[] { (-b - Math.Sqrt(b * b - 4 * a * c)) / (2 * a), (-b + Math.Sqrt(b * b - 4 * a * c)) / (2 * a) }
            .Where(r => r > 0).OrderBy(r => r).ToArray();
        var start = roots[0];
        double[] x0 = { -(k[0, 1] + start * gs[0, 1]), k[0, 0] + start * gs[0, 0] };

        var (lambda, _, converged) = BucklingAnalysis.Refine(k, g, start, x0);
        if (eta <= 5.0 / 9)
        {
            var exact = (3 - Math.Sqrt(9 - 4 / (1 - eta))) / 2;
            Assert.True(converged, $"η = {eta}: devia achar a carga crítica estática.");
            Assert.True(Math.Abs(lambda - exact) < 1e-10, $"η = {eta}: {lambda} contra {exact} (simetrizado {start}).");
        }
        else
        {
            Assert.False(converged, $"η = {eta}: não há carga crítica estática (flutter), mas a iteração deu {lambda}.");
        }
    }
}
