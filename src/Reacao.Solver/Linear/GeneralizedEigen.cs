using System.Numerics;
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

    /// <summary>Tamanho a partir do qual os autovalores saem por iteração de subespaços em vez da solução completa.</summary>
    public const int SubspaceFrom = 600;

    /// <summary>
    /// Maior modelo em que a solução completa (densa) substitui a iteração de subespaços que degenerou ou não
    /// convergiu; acima dele a análise para com erro em vez de devolver pares próprios não convergidos.
    /// </summary>
    public const int DenseFallbackLimit = 6000;

    /// <summary>Recusa a troca pela solução completa num modelo grande demais para ela.</summary>
    public static void EnsureDenseFallback(int size, string analysis)
    {
        if (size > DenseFallbackLimit)
        {
            throw new InvalidOperationException(
                $"A iteração de subespaços da {analysis} não convergiu (autovalores e resíduos dos pares próprios) e o modelo tem {size} incógnitas, acima do limite da solução completa ({DenseFallbackLimit}). Peça menos modos ou reveja o modelo.").With("SUBESPACOS_NAO_CONVERGIU", ("analise", analysis), ("incognitas", size), ("limite", DenseFallbackLimit));
        }
    }

    /// <summary>
    /// Maiores autovalores μ de B·φ = μ·K·φ por iteração de subespaços (Bathe, Finite Element Procedures, seção
    /// 11.6): a cada passo o subespaço é multiplicado por K⁻¹·B e o problema é resolvido projetado nele. Só usa
    /// produtos pela matriz esparsa B e soluções com a fatoração de K, então serve para modelos grandes.
    /// <paramref name="sign"/> = −1 troca o sinal de B (flambagem: B = −Kg). Se B tiver posto menor que o subespaço
    /// (massa concentrada em poucos graus), as direções dependentes saem por deflação e o subespaço segue menor.
    /// Devolve nulo se sobrarem menos direções que os pares pedidos ou se não convergir em <paramref name="maxIterations"/> iterações; nesse caso
    /// use a solução completa. Convergência: variação relativa dos autovalores pedidos abaixo de 10⁻¹⁰ e resíduo
    /// ‖K⁻¹·B·φ − μ·φ‖/‖μ·φ‖ de cada par pedido abaixo de <see cref="ResidualTolerance"/> (Bathe, seção 11.6.4); os
    /// valores e os vetores devolvidos são sempre da mesma iteração. <paramref name="width"/> alarga o subespaço sem pedir
    /// mais pares: a convergência depende da distância até o primeiro autovalor de fora dele.
    /// </summary>
    public static (double[] Values, double[][] Vectors)? SolveLargest(Cholesky stiffness, SparseMatrix b, double sign, int count, int maxIterations = 200, int width = 0)
    {
        var n = b.Size;
        var q = Math.Min(n, Math.Max(width, Math.Max(2 * count, count + 8)));
        var random = new Random(12345);
        var x = new double[q][];
        for (var j = 0; j < q; j++)
        {
            x[j] = new double[n];
            for (var i = 0; i < n; i++)
            {
                x[j][i] = j == 0 ? 1.0 : random.NextDouble() - 0.5;
            }
        }

        double[] Times(double[] v)
        {
            var result = new double[n];
            for (var i = 0; i < n; i++)
            {
                var s = 0.0;
                foreach (var (column, value) in b.Row(i))
                {
                    s += value * v[column];
                }

                result[i] = sign * s;
            }

            return result;
        }

        static double[][] Each(double[][] vectors, Func<double[], double[]> f)
        {
            var result = new double[vectors.Length][];
            Parallel.For(0, vectors.Length, j => result[j] = f(vectors[j]));
            return result;
        }

        static double Dot(double[] u, double[] v) => Cholesky.Dot(u, v);

        double[]? previous = null;
        for (var iteration = 0; iteration < maxIterations; iteration++)
        {
            // Iterações até convergir: o total não é conhecido.
            AnalysisScope.Step(iteration, 0);
            // Cada vetor do subespaço é independente dos outros: resolvidos em paralelo.
            var bx = Each(x, Times);
            var y = Each(bx, stiffness.Solve);
            var by = Each(y, Times);
            var kr = new double[q, q];
            var br = new double[q, q];
            for (var i = 0; i < q; i++)
            {
                for (var j = i; j < q; j++)
                {
                    kr[i, j] = kr[j, i] = 0.5 * (Dot(y[i], bx[j]) + Dot(y[j], bx[i]));
                    br[i, j] = br[j, i] = 0.5 * (Dot(y[i], by[j]) + Dot(y[j], by[i]));
                }
            }

            var reduced = Cholesky.TryFactor(kr, out _, 1e-13);
            double[] values;
            double[][] z;
            if (reduced is not null)
            {
                (values, z) = Solve(reduced, br);
            }
            else
            {
                // B com posto menor que o subespaço (massa concentrada em poucos graus, por exemplo): os vetores
                // ficam dependentes e a rigidez projetada, singular. Tira as direções dependentes (deflação) e segue
                // com o subespaço menor; se sobrarem menos direções que os pares pedidos, o problema não tem tantos
                // autovalores finitos e quem chama decide.
                var deflated = Deflate(kr, br);
                if (deflated is null || deflated.Value.Values.Length < count)
                {
                    return null;
                }

                (values, z) = deflated.Value;
            }

            // z traz os coeficientes nos q vetores de Y; depois da deflação o subespaço segue com menos vetores.
            var basis = q;
            q = values.Length;
            var next = Each(z[..q], coefficients =>
            {
                var target = new double[n];
                for (var m = 0; m < basis; m++)
                {
                    var c = coefficients[m];
                    if (c == 0)
                    {
                        continue;
                    }

                    var source = y[m];
                    var i = 0;
                    for (; i <= n - Vector<double>.Count; i += Vector<double>.Count)
                    {
                        (new Vector<double>(target, i) + c * new Vector<double>(source, i)).CopyTo(target, i);
                    }

                    for (; i < n; i++)
                    {
                        target[i] += c * source[i];
                    }
                }

                return target;
            });

            x = next;
            var top = values.Take(count).ToArray();
            if (previous is not null)
            {
                var change = 0.0;
                for (var i = 0; i < top.Length; i++)
                {
                    change = Math.Max(change, Math.Abs(top[i] - previous[i]) / Math.Max(Math.Abs(top[i]), 1e-300));
                }

                if (change < 1e-10 && Residuals(values, x, count).All(r => r <= ResidualTolerance))
                {
                    return (values, x);
                }
            }

            previous = top;
        }

        return null;

        // Resíduo de cada par pedido na forma K⁻¹·B·φ − μ·φ (só usa a fatoração de K).
        double[] Residuals(double[] values, double[][] vectors, int pairs)
        {
            var result = new double[Math.Min(pairs, values.Length)];
            var images = Each(vectors[..result.Length], v => stiffness.Solve(Times(v)));
            for (var j = 0; j < result.Length; j++)
            {
                var w = images[j];
                double r = 0, size = 0;
                for (var i = 0; i < n; i++)
                {
                    var target = values[j] * vectors[j][i];
                    r += Math.Pow(w[i] - target, 2);
                    size += target * target;
                }

                result[j] = size > 0 ? Math.Sqrt(r / size) : double.PositiveInfinity;
            }

            return result;
        }
    }

    /// <summary>
    /// Problema projetado br·z = μ·kr·z com kr semidefinida: decompõe kr = V·Λ·Vᵀ, descarta as direções com
    /// Λ ≤ 10⁻¹⁰·max Λ (dependentes no subespaço) e resolve na base W = V·Λ^(−1/2) das que sobram, em que
    /// Wᵀ·kr·W = I. Devolve os pares em ordem decrescente de μ, com z = W·z' (coeficientes nos q vetores originais).
    /// </summary>
    private static (double[] Values, double[][] Vectors)? Deflate(double[,] kr, double[,] br)
    {
        var q = kr.GetLength(0);
        var (lambda, v) = SymmetricEigen.DecomposeTridiagonal((double[,])kr.Clone());
        var largest = lambda.Max();
        if (!(largest > 0))
        {
            return null;
        }

        var kept = Enumerable.Range(0, q).Where(k => lambda[k] > 1e-10 * largest).ToArray();
        var r = kept.Length;
        var w = new double[q, r];
        for (var a = 0; a < r; a++)
        {
            var scale = 1 / Math.Sqrt(lambda[kept[a]]);
            for (var i = 0; i < q; i++)
            {
                w[i, a] = v[i, kept[a]] * scale;
            }
        }

        // br' = Wᵀ·br·W (simétrica).
        var bw = new double[q, r];
        for (var i = 0; i < q; i++)
        {
            for (var a = 0; a < r; a++)
            {
                var sum = 0.0;
                for (var m = 0; m < q; m++)
                {
                    sum += br[i, m] * w[m, a];
                }

                bw[i, a] = sum;
            }
        }

        var projected = new double[r, r];
        for (var a = 0; a < r; a++)
        {
            for (var c = a; c < r; c++)
            {
                var sum = 0.0;
                for (var i = 0; i < q; i++)
                {
                    sum += w[i, a] * bw[i, c];
                }

                projected[a, c] = projected[c, a] = sum;
            }
        }

        var (mu, zr) = SymmetricEigen.DecomposeTridiagonal(projected);
        var order = Enumerable.Range(0, r).OrderByDescending(k => mu[k]).ToArray();
        var values = new double[r];
        var vectors = new double[r][];
        for (var e = 0; e < r; e++)
        {
            values[e] = mu[order[e]];
            vectors[e] = new double[q];
            for (var i = 0; i < q; i++)
            {
                var sum = 0.0;
                for (var a = 0; a < r; a++)
                {
                    sum += w[i, a] * zr[a, order[e]];
                }

                vectors[e][i] = sum;
            }
        }

        return (values, vectors);
    }

    /// <summary>Resíduo relativo máximo aceito em cada par próprio da iteração de subespaços.</summary>
    public const double ResidualTolerance = 1e-6;
}
