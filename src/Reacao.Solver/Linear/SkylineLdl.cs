namespace Reacao.Solver.Linear;

/// <summary>
/// Fatoração K = L·D·Lᵀ em perfil, real e sem pivotamento, para matrizes simétricas que podem ser indefinidas
/// (tangente depois do pico no controle de deslocamento). Mesma renumeração e mesmo produto vetorial da
/// <see cref="Cholesky"/>; fatora uma vez e resolve vários termos independentes (Bathe, Finite Element Procedures,
/// 2ª ed., seção 8.2.3, fatoração L·D·Lᵀ em colunas ativas).
/// </summary>
internal sealed class SkylineLdl
{
    private readonly double[][] _rows; // linha i: L nas colunas first[i]..i−1, D na diagonal
    private readonly int[] _first;
    private readonly int[] _order;

    private SkylineLdl(double[][] rows, int[] first, int[] order)
    {
        _rows = rows;
        _first = first;
        _order = order;
    }

    /// <summary>Pivôs negativos de D: pela lei da inércia de Sylvester, o número de autovalores negativos de K.</summary>
    public int NegativePivots => Enumerable.Range(0, _rows.Length).Count(i => _rows[i][i - _first[i]] < 0);

    /// <param name="perRow">Pivô nulo relativo ao maior coeficiente da própria linha (padrão: ao maior da matriz).</param>
    /// <exception cref="InvalidOperationException">Pivô nulo: matriz singular.</exception>
    public static SkylineLdl Factor(SparseMatrix a, double relativeTolerance = 1e-11, bool perRow = false)
    {
        var n = a.Size;
        var order = Cholesky.Ordering(a);
        var position = new int[n];
        for (var i = 0; i < n; i++)
        {
            position[order[i]] = i;
        }

        var first = new int[n];
        var rows = new double[n][];
        var rowMax = new double[n];
        for (var i = 0; i < n; i++)
        {
            var start = i;
            foreach (var (column, value) in a.Row(order[i]))
            {
                start = Math.Min(start, position[column]);
                rowMax[i] = Math.Max(rowMax[i], Math.Abs(value));
            }

            first[i] = start;
            var row = new double[i - start + 1];
            foreach (var (column, value) in a.Row(order[i]))
            {
                if (position[column] <= i)
                {
                    row[position[column] - start] += value;
                }
            }

            rows[i] = row;
        }

        var global = relativeTolerance * Math.Max(rowMax.DefaultIfEmpty().Max(), double.Epsilon);
        for (var i = 0; i < n; i++)
        {
            var row = rows[i];
            var fi = first[i];
            // g_ij = a_ij − Σ g_ik·l_jk (g = L·D da linha i, ainda por dividir); depois l_ij = g_ij/d_j.
            for (var j = fi; j < i; j++)
            {
                var other = rows[j];
                var fj = first[j];
                var k0 = Math.Max(fi, fj);
                row[j - fi] -= Cholesky.Dot(row.AsSpan(k0 - fi, j - k0), other.AsSpan(k0 - fj, j - k0));
            }

            var d = row[i - fi];
            for (var j = fi; j < i; j++)
            {
                var g = row[j - fi];
                var l = g / rows[j][j - first[j]];
                d -= g * l;
                row[j - fi] = l;
            }

            if (Math.Abs(d) <= (perRow ? relativeTolerance * Math.Max(rowMax[i], double.Epsilon) : global))
            {
                throw new InvalidOperationException("Matriz singular.").With("MATRIZ_SINGULAR");
            }

            row[i - fi] = d;
        }

        return new SkylineLdl(rows, first, order);
    }

    /// <summary>Resolve K·x = b.</summary>
    public double[] Solve(double[] b)
    {
        var n = _order.Length;
        var y = new double[n];
        for (var i = 0; i < n; i++)
        {
            var row = _rows[i];
            var fi = _first[i];
            y[i] = b[_order[i]] - Cholesky.Dot(row.AsSpan(0, i - fi), y.AsSpan(fi, i - fi));
        }

        for (var i = 0; i < n; i++)
        {
            y[i] /= _rows[i][i - _first[i]];
        }

        for (var i = n - 1; i >= 0; i--)
        {
            var row = _rows[i];
            var fi = _first[i];
            var yi = y[i];
            for (var k = fi; k < i; k++)
            {
                y[k] -= row[k - fi] * yi;
            }
        }

        var x = new double[n];
        for (var i = 0; i < n; i++)
        {
            x[_order[i]] = y[i];
        }

        return x;
    }
}
