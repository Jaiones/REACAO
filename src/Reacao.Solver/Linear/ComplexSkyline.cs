using System.Numerics;

namespace Reacao.Solver.Linear;

/// <summary>
/// Solução de A·x = b com A complexa simétrica (não hermitiana) e esparsa, pela fatoração A = L·Lᵀ em perfil, sem
/// pivotamento, com a mesma renumeração de Cuthill-McKee da fatoração real. É o caso da rigidez dinâmica
/// K − Ω²·M + i·Ω·C da análise harmônica, que deixa de ser positiva definida acima da primeira frequência natural
/// mas continua simétrica (Cook, Malkus e Plesha, 3ª ed., seção 13.2 e apêndice B).
/// </summary>
internal static class ComplexSkyline
{
    /// <param name="real">Parte real (todos os coeficientes guardados).</param>
    /// <param name="imaginary">Parte imaginária, com o mesmo padrão ou um subconjunto dele; nulo = matriz real.</param>
    /// <param name="perRow">
    /// Pivô nulo relativo ao maior coeficiente da própria linha, e não da matriz: elos e molas muito rígidos (10⁹) não
    /// fazem de uma rigidez pequena e legítima (casca plastificada, 10⁻³) um pivô nulo.
    /// </param>
    /// <exception cref="InvalidOperationException">Pivô nulo: matriz singular.</exception>
    public static Complex[] Solve(SparseMatrix real, SparseMatrix? imaginary, double[] rhs, double relativeTolerance = 1e-11, bool perRow = false)
    {
        var n = real.Size;
        var pattern = new SparseMatrix(n);
        for (var i = 0; i < n; i++)
        {
            foreach (var (j, value) in real.Row(i))
            {
                pattern[i, j] = Math.Abs(value) + 1;
            }

            if (imaginary is not null)
            {
                foreach (var (j, value) in imaginary.Row(i))
                {
                    pattern[i, j] = Math.Abs(value) + 1;
                }
            }
        }

        var order = Cholesky.Ordering(pattern);
        var position = new int[n];
        for (var i = 0; i < n; i++)
        {
            position[order[i]] = i;
        }

        var first = new int[n];
        var rows = new Complex[n][];
        var scale = 0.0;
        for (var i = 0; i < n; i++)
        {
            var source = pattern.Row(order[i]);
            var start = i;
            foreach (var (column, _) in source)
            {
                start = Math.Min(start, position[column]);
            }

            first[i] = start;
            var row = new Complex[i - start + 1];
            foreach (var (column, value) in real.Row(order[i]))
            {
                if (position[column] <= i)
                {
                    row[position[column] - start] += value;
                }
            }

            if (imaginary is not null)
            {
                foreach (var (column, value) in imaginary.Row(order[i]))
                {
                    if (position[column] <= i)
                    {
                        row[position[column] - start] += new Complex(0, value);
                    }
                }
            }

            rows[i] = row;
            // Escala por todos os coeficientes, não só pela diagonal: com diagonais quase nulas (rigidez dinâmica perto
            // de uma antirressonância) a escala da diagonal tornaria aceitável um pivô que é só arredondamento.
            foreach (var value in row)
            {
                scale = Math.Max(scale, value.Magnitude);
            }
        }

        var tolerance = relativeTolerance * Math.Max(scale, double.Epsilon);
        double Tolerance(int i) => perRow
            ? relativeTolerance * Math.Max(real.Row(order[i]).Concat(imaginary?.Row(order[i]) ?? Enumerable.Empty<KeyValuePair<int, double>>()).Max(v => Math.Abs(v.Value)), double.Epsilon)
            : tolerance;
        for (var i = 0; i < n; i++)
        {
            var row = rows[i];
            var fi = first[i];
            for (var j = fi; j <= i; j++)
            {
                var other = rows[j];
                var fj = first[j];
                var s = row[j - fi];
                for (var k = Math.Max(fi, fj); k < j; k++)
                {
                    s -= row[k - fi] * other[k - fj];
                }

                if (j < i)
                {
                    row[j - fi] = s / other[j - fj];
                }
                else
                {
                    if (s.Magnitude <= Tolerance(i))
                    {
                        throw new InvalidOperationException("Matriz singular.").With("MATRIZ_SINGULAR");
                    }

                    row[j - fi] = Complex.Sqrt(s);
                }
            }
        }

        // L·y = P·b e Lᵀ·z = y.
        var y = new Complex[n];
        for (var i = 0; i < n; i++)
        {
            Complex s = rhs[order[i]];
            var row = rows[i];
            var fi = first[i];
            for (var k = fi; k < i; k++)
            {
                s -= row[k - fi] * y[k];
            }

            y[i] = s / row[i - fi];
        }

        for (var i = n - 1; i >= 0; i--)
        {
            var row = rows[i];
            var fi = first[i];
            y[i] /= row[i - fi];
            for (var k = fi; k < i; k++)
            {
                y[k] -= row[k - fi] * y[i];
            }
        }

        var x = new Complex[n];
        for (var i = 0; i < n; i++)
        {
            x[order[i]] = y[i];
        }

        return x;
    }
}
