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
    /// <summary>
    /// Cholesky esparsa com as contas vetorizadas: laplaciano de uma malha 3D de 10 × 10 × 8 (800 incógnitas,
    /// acima do limite da renumeração) mais a diagonal, que é simétrico positivo definido.
    /// A solução tem de coincidir com a eliminação de Gauss densa e o resíduo ficar no arredondamento.
    /// </summary>
    [Fact]
    public void Cholesky_vetorizada_coincide_com_Gauss_denso()
    {
        const int nx = 10, ny = 10, nz = 8, n = nx * ny * nz;
        var k = new SparseMatrix(n);
        int Id(int i, int j, int l) => i + nx * (j + ny * l);
        for (var l = 0; l < nz; l++)
        {
            for (var j = 0; j < ny; j++)
            {
                for (var i = 0; i < nx; i++)
                {
                    var a = Id(i, j, l);
                    k[a, a] = 6.5;
                    foreach (var (di, dj, dl) in new[] { (1, 0, 0), (0, 1, 0), (0, 0, 1) })
                    {
                        if (i + di < nx && j + dj < ny && l + dl < nz)
                        {
                            var b = Id(i + di, j + dj, l + dl);
                            k[a, b] = k[b, a] = -1;
                        }
                    }
                }
            }
        }

        var rhs = Enumerable.Range(0, n).Select(i => Math.Sin(0.37 * i) + 0.1 * i / n).ToArray();
        var x = Cholesky.TryFactor(k, out var failed)!.Solve(rhs);
        Assert.Equal(-1, failed);
        var exact = DenseLu.Solve(k.ToDense(), rhs);
        for (var i = 0; i < n; i++)
        {
            Assert.Equal(exact[i], x[i], 1e-12);
        }

        var residual = k.Multiply(x).Zip(rhs, (a, b) => Math.Abs(a - b)).Max();
        Assert.True(residual < 1e-12, $"resíduo {residual:E2}");
    }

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

        // O caminho esparso (GMRES, para modelos grandes) dá o mesmo.
        var ks = new SparseMatrix(2);
        var gsSparse = new SparseMatrix(2);
        var skew = new SparseMatrix(2);
        for (var i = 0; i < 2; i++)
        {
            for (var j = 0; j < 2; j++)
            {
                ks[i, j] = k[i, j];
                gsSparse[i, j] = gs[i, j];
                skew[i, j] = g[i, j] - gs[i, j];
            }
        }

        var (sparseLambda, _, sparseConverged) = BucklingAnalysis.RefineSparse(ks, gsSparse, skew, start, x0);
        Assert.Equal(converged, sparseConverged);
        if (converged)
        {
            Assert.True(Math.Abs(sparseLambda - lambda) < 1e-9 * lambda, $"η = {eta}: esparso {sparseLambda}, denso {lambda}.");
        }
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

    /// <summary>
    /// Iteração não simétrica da flambagem, caminho esparso contra o denso, num problema de 300 incógnitas: K de
    /// laplaciano (positiva definida), G_sim = −I (compressão uniforme) e parte antissimétrica pequena (o primeiro
    /// autovalor continua real). Os dois caminhos acham o mesmo fator, diferente do simetrizado.
    /// </summary>
    [Fact]
    public void Flambagem_nao_simetrica_esparsa_igual_a_densa()
    {
        const int n = 300;
        var k = new SparseMatrix(n);
        var gs = new SparseMatrix(n);
        var skew = new SparseMatrix(n);
        var random = new Random(3);
        for (var i = 0; i < n; i++)
        {
            k[i, i] = 2.5;
            gs[i, i] = -1;
            if (i + 1 < n)
            {
                k[i, i + 1] = k[i + 1, i] = -1;
                var a = 0.05 * (random.NextDouble() - 0.5);
                skew[i, i + 1] = a;
                skew[i + 1, i] = -a;
            }
        }

        // Ponto de partida: o primeiro autovalor simetrizado de K + λ·G_sim (λ = menor autovalor de K) e o modo.
        var start = 2.5 - 2 * Math.Cos(Math.PI / (n + 1));
        var x0 = Enumerable.Range(1, n).Select(i => Math.Sin(Math.PI * i / (n + 1))).ToArray();
        var g = gs.ToDense();
        var s = skew.ToDense();
        for (var i = 0; i < n; i++)
        {
            for (var j = 0; j < n; j++)
            {
                g[i, j] += s[i, j];
            }
        }

        var (dense, _, denseOk) = BucklingAnalysis.Refine(k.ToDense(), g, start, x0);
        var (sparse, _, sparseOk) = BucklingAnalysis.RefineSparse(k, gs, skew, start, x0);
        Assert.True(denseOk && sparseOk);
        Assert.True(Math.Abs(dense - sparse) < 1e-7 * dense, $"denso {dense}, esparso {sparse}");
        Assert.True(Math.Abs(dense - start) > 1e-8 * start, "A parte antissimétrica deveria mudar o fator.");
    }

    /// <summary>
    /// Iteração de subespaços (auditoria, achados 01 e 02): corda discretizada, K = tridiag(−1, 2, −1) com 700 graus e
    /// B = I, cujos autovalores são λ_k = 2 − 2·cos(k·π/(n + 1)) (solução fechada da matriz de diferenças finitas,
    /// Strang, Introduction to Applied Mathematics, seção 1.5). Os maiores μ = 1/λ conferem, cada par tem resíduo
    /// ‖K⁻¹·φ − μ·φ‖/‖μ·φ‖ abaixo da tolerância e, com iterações de menos, o método devolve nulo (não convergido) em
    /// vez de pares inconsistentes.
    /// </summary>
    [Fact]
    public void Subespacos_conferem_residuo_e_recusam_nao_convergido()
    {
        const int n = 700, count = 6;
        var k = new SparseMatrix(n);
        var b = new SparseMatrix(n);
        for (var i = 0; i < n; i++)
        {
            k[i, i] = 2;
            b[i, i] = 1;
            if (i > 0)
            {
                k[i, i - 1] = k[i - 1, i] = -1;
            }
        }

        var chol = Cholesky.TryFactor(k, out _)!;
        var found = GeneralizedEigen.SolveLargest(chol, b, 1.0, count);
        Assert.NotNull(found);
        var (values, vectors) = found.Value;
        for (var m = 0; m < count; m++)
        {
            var exact = 1 / (2 - 2 * Math.Cos((m + 1) * Math.PI / (n + 1)));
            Assert.True(Math.Abs(values[m] - exact) <= 1e-8 * exact, $"modo {m + 1}: {values[m]} contra {exact}");
            var w = chol.Solve(vectors[m]);
            var residual = Math.Sqrt(Enumerable.Range(0, n).Sum(i => Math.Pow(w[i] - values[m] * vectors[m][i], 2)))
                / Math.Sqrt(Enumerable.Range(0, n).Sum(i => Math.Pow(values[m] * vectors[m][i], 2)));
            Assert.True(residual <= GeneralizedEigen.ResidualTolerance, $"modo {m + 1}: resíduo {residual}");
        }

        Assert.Null(GeneralizedEigen.SolveLargest(chol, b, 1.0, count, maxIterations: 2));
        Assert.Throws<InvalidOperationException>(() => GeneralizedEigen.EnsureDenseFallback(GeneralizedEigen.DenseFallbackLimit + 1, "análise modal"));
    }

    /// <summary>
    /// Vinte autovalores a 0,01% um do outro, como os fatores de flambagem de barras repetidas: o subespaço de 9 vetores
    /// não converge e o de 72 acha o maior. K = I e B diagonal: os autovalores são a própria diagonal.
    /// </summary>
    [Fact]
    public void Subespaco_mais_largo_separa_autovalores_quase_iguais()
    {
        const int n = 700;
        var k = new SparseMatrix(n);
        var b = new SparseMatrix(n);
        for (var i = 0; i < n; i++)
        {
            k[i, i] = 1;
            b[i, i] = i < 20 ? 1 - 1e-4 * i : 0.5 * (n - i) / n;
        }

        var chol = Cholesky.TryFactor(k, out _)!;
        Assert.Null(GeneralizedEigen.SolveLargest(chol, b, 1.0, 1));
        Assert.Equal(1, GeneralizedEigen.SolveLargest(chol, b, 1.0, 1, width: 72)!.Value.Values[0], 1e-9);
    }

    /// <summary>
    /// Matriz grande, fatorada por frentes em vários núcleos: a solução conhecida volta, e o pivô nulo é acusado na
    /// mesma incógnita. Laplaciano de uma grade n × n (cinco pontos), positivo definido.
    /// </summary>
    [Fact]
    public void Cholesky_por_blocos_em_paralelo_devolve_a_solucao_conhecida()
    {
        const int side = 60;
        const int size = side * side;
        static SparseMatrix Grid(int? loose)
        {
            var k = new SparseMatrix(size);
            for (var i = 0; i < size; i++)
            {
                k[i, i] = i == loose ? 0 : 4 + 0.001 * i;
                foreach (var j in new[] { i % side < side - 1 ? i + 1 : -1, i + side })
                {
                    if (j > 0 && j < size && i != loose && j != loose)
                    {
                        k[i, j] = k[j, i] = -1;
                    }
                }
            }

            return k;
        }

        var matrix = Grid(null);
        var expected = Enumerable.Range(0, size).Select(i => Math.Sin(i)).ToArray();
        var rhs = Enumerable.Range(0, size).Select(i => matrix.Row(i).Sum(c => c.Value * expected[c.Key])).ToArray();
        var x = Cholesky.TryFactor(matrix, out _)!.Solve(rhs);
        for (var i = 0; i < size; i++)
        {
            Assert.Equal(expected[i], x[i], 10);
        }

        Assert.Null(Cholesky.TryFactor(Grid(loose: 1234), out var failed));
        Assert.Equal(1234, failed);
    }

    /// <summary>
    /// Lajes empilhadas ligadas só por poucos pilares (o prédio com malha em todas as lajes): a ordem de grau mínimo é
    /// uma permutação, a fatoração devolve a solução conhecida guardando bem menos do que a largura de todas as lajes
    /// pediria, o pivô quase nulo é acusado na incógnita certa, e a ordem emprestada de uma matriz parecida resolve igual.
    /// </summary>
    [Fact]
    public void Cholesky_esparsa_separa_as_lajes_do_predio()
    {
        const int side = 24, floors = 6, slab = side * side, size = floors * slab;
        static SparseMatrix Building(double extra, int more = 0)
        {
            var k = new SparseMatrix(size + more);
            void Link(int i, int j) => k[i, j] = k[j, i] = -1;
            for (var i = 0; i < size; i++)
            {
                k[i, i] = 6.01 + extra;
                var (x, y, z) = (i % side, i / side % side, i / slab);
                if (x + 1 < side) Link(i, i + 1);
                if (y + 1 < side) Link(i, i + side);
                if (z + 1 < floors && x % 8 == 0 && y % 8 == 0) Link(i, i + slab);
            }

            return k;
        }

        var matrix = Building(0);
        var neighbors = Enumerable.Range(0, size).Select(i => matrix.Row(i).Select(c => c.Key).Where(j => j != i).ToArray()).ToArray();
        Assert.Equal(Enumerable.Range(0, size), MinimumDegree.Order(neighbors).Order());

        var expected = Enumerable.Range(0, size).Select(i => Math.Cos(i)).ToArray();
        var first = Cholesky.TryFactor(matrix, out _)!;
        Assert.True(first.Stored < size * 40, $"{first.Stored} coeficientes guardados"); // em perfil passa de 130 por linha
        Assert.All(first.Solve(matrix.Multiply(expected)).Zip(expected), p => Assert.Equal(p.Second, p.First, 10));

        var similar = Building(0.5);
        var borrowed = Cholesky.TryFactor(similar, out _, like: first)!;
        Assert.All(borrowed.Solve(similar.Multiply(expected)).Zip(expected), p => Assert.Equal(p.Second, p.First, 10));

        // Coeficiente que o arredondamento zerou só de um lado do par: a estrutura continua simétrica.
        var lopsided = Building(0);
        for (var i = 0; i + slab + 8 < size; i += 5)
        {
            lopsided[i, i + slab + 8] = 1e-14;
            lopsided[i + slab + 3, i] = 1e-14;
        }

        Assert.All(Cholesky.TryFactor(lopsided, out _)!.Solve(matrix.Multiply(expected)).Zip(expected), p => Assert.Equal(p.Second, p.First, 10));

        // Mais duas incógnitas ligadas só entre si, com a rigidez quase cancelada: o pivô fraco (2·10⁻¹¹) é um dos dois.
        var weak = Building(0, more: 2);
        weak[size, size] = weak[size + 1, size + 1] = 1;
        weak[size, size + 1] = weak[size + 1, size] = -(1 - 1e-11);
        var (ratio, index) = Cholesky.TryFactor(weak, out _)!.WorstPivot;
        Assert.InRange(ratio, 1.9e-11, 2.1e-11);
        Assert.InRange(index, size, size + 1);
    }
}
