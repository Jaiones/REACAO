namespace Reacao.Solver.Linear;

/// <summary>
/// Gradientes conjugados precondicionados para K·x = b com K simétrica positiva definida e esparsa. O
/// precondicionador é o de Gauss-Seidel simétrico (SSOR com ω = 1), que não gasta memória além da matriz. Serve a
/// modelos muito grandes, em que a fatoração em perfil não cabe na memória; em modelos pequenos e médios a
/// fatoração direta é mais rápida e detecta mecanismos pelo pivô.
/// Referências: Cook, Malkus e Plesha, 3ª ed., apêndice B (métodos iterativos); Saad, Iterative Methods for Sparse
/// Linear Systems, 2ª ed., cap. 9 e 10.
/// </summary>
internal static class ConjugateGradient
{
    /// <returns>Solução e número de iterações.</returns>
    /// <exception cref="InvalidOperationException">Não convergiu (matriz singular ou mal condicionada demais).</exception>
    public static (double[] X, int Iterations) Solve(SparseMatrix a, double[] b, double tolerance = 1e-10, int? maxIterations = null)
    {
        var n = a.Size;
        // Linhas em vetores, separadas em parte inferior e superior, para as varreduras do precondicionador.
        var lowerColumns = new int[n][];
        var lowerValues = new double[n][];
        var upperColumns = new int[n][];
        var upperValues = new double[n][];
        var diagonal = new double[n];
        for (var i = 0; i < n; i++)
        {
            var row = a.Row(i);
            var lower = row.Where(kv => kv.Key < i && kv.Value != 0).ToArray();
            var upper = row.Where(kv => kv.Key > i && kv.Value != 0).ToArray();
            lowerColumns[i] = lower.Select(kv => kv.Key).ToArray();
            lowerValues[i] = lower.Select(kv => kv.Value).ToArray();
            upperColumns[i] = upper.Select(kv => kv.Key).ToArray();
            upperValues[i] = upper.Select(kv => kv.Value).ToArray();
            diagonal[i] = a[i, i];
            if (diagonal[i] <= 0)
            {
                throw new InvalidOperationException("A matriz tem diagonal nula ou negativa: o sistema não é positivo definido.").With("MATRIZ_NAO_POSITIVA");
            }
        }

        double[] Multiply(double[] x)
        {
            var y = new double[n];
            for (var i = 0; i < n; i++)
            {
                var sum = diagonal[i] * x[i];
                var lc = lowerColumns[i];
                var lv = lowerValues[i];
                for (var p = 0; p < lc.Length; p++)
                {
                    sum += lv[p] * x[lc[p]];
                }

                var uc = upperColumns[i];
                var uv = upperValues[i];
                for (var p = 0; p < uc.Length; p++)
                {
                    sum += uv[p] * x[uc[p]];
                }

                y[i] = sum;
            }

            return y;
        }

        // z = M⁻¹·r, com M = (D + L)·D⁻¹·(D + U).
        double[] Precondition(double[] r)
        {
            var y = new double[n];
            for (var i = 0; i < n; i++)
            {
                var sum = r[i];
                var lc = lowerColumns[i];
                var lv = lowerValues[i];
                for (var p = 0; p < lc.Length; p++)
                {
                    sum -= lv[p] * y[lc[p]];
                }

                y[i] = sum / diagonal[i];
            }

            var z = new double[n];
            for (var i = n - 1; i >= 0; i--)
            {
                var sum = diagonal[i] * y[i];
                var uc = upperColumns[i];
                var uv = upperValues[i];
                for (var p = 0; p < uc.Length; p++)
                {
                    sum -= uv[p] * z[uc[p]];
                }

                z[i] = sum / diagonal[i];
            }

            return z;
        }

        static double Dot(double[] u, double[] v)
        {
            var s = 0.0;
            for (var i = 0; i < u.Length; i++)
            {
                s += u[i] * v[i];
            }

            return s;
        }

        var x = new double[n];
        var residual = (double[])b.Clone();
        var norm0 = Math.Sqrt(Dot(b, b));
        if (norm0 == 0)
        {
            return (x, 0);
        }

        var z = Precondition(residual);
        var direction = (double[])z.Clone();
        var rz = Dot(residual, z);
        var limit = maxIterations ?? Math.Max(1000, 10 * n);
        for (var iteration = 1; iteration <= limit; iteration++)
        {
            var ap = Multiply(direction);
            var curvature = Dot(direction, ap);

            // Direção sem rigidez (pᵀ·K·p ≈ 0 diante de pᵀ·diag(K)·p): a estrutura se move sem resistência nela, ou
            // seja, é um mecanismo. A incógnita de maior participação identifica onde.
            var reference = 0.0;
            var largest = 0;
            for (var i = 0; i < n; i++)
            {
                var weight = diagonal[i] * direction[i] * direction[i];
                reference += weight;
                if (Math.Abs(direction[i]) > Math.Abs(direction[largest]))
                {
                    largest = i;
                }
            }

            if (curvature <= 1e-11 * reference)
            {
                throw new SingularDirectionException(largest);
            }

            var alpha = rz / curvature;
            if (double.IsNaN(alpha) || double.IsInfinity(alpha))
            {
                break;
            }

            for (var i = 0; i < n; i++)
            {
                x[i] += alpha * direction[i];
                residual[i] -= alpha * ap[i];
            }

            if (Math.Sqrt(Dot(residual, residual)) <= tolerance * norm0)
            {
                return (x, iteration);
            }

            z = Precondition(residual);
            var next = Dot(residual, z);
            var beta = next / rz;
            rz = next;
            for (var i = 0; i < n; i++)
            {
                direction[i] = z[i] + beta * direction[i];
            }
        }

        throw new InvalidOperationException(
            "O solver iterativo não convergiu: a estrutura pode ser um mecanismo ou estar mal condicionada. Use o solver direto para localizar o problema.").With("ITERATIVO_NAO_CONVERGIU");
    }
}

/// <summary>O solver iterativo achou uma direção sem rigidez; <see cref="Index"/> é a incógnita que mais participa dela.</summary>
internal sealed class SingularDirectionException : InvalidOperationException
{
    public SingularDirectionException(int index)
        : base("O sistema tem uma direção sem rigidez: a estrutura é um mecanismo.")
    {
        Index = index;
    }

    public int Index { get; }
}
