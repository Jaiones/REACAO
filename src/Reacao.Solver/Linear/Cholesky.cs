using System.Numerics;
using System.Runtime.InteropServices;

namespace Reacao.Solver.Linear;

/// <summary>
/// Fatoração de Cholesky (K = L·Lᵀ) para matrizes simétricas positivas definidas, em perfil (skyline): cada linha
/// guarda só do primeiro coeficiente não nulo até a diagonal, e o preenchimento fica dentro desse perfil.
/// Em sistemas grandes as incógnitas são renumeradas pelo algoritmo de Cuthill-McKee invertido, que reduz o perfil
/// (George e Liu, Computer Solution of Large Sparse Positive Definite Systems, cap. 4). O custo cai de n³ para
/// cerca de n·b², com b a largura média do perfil. A montagem entrega a matriz já esparsa.
/// </summary>
public sealed class Cholesky
{
    /// <summary>Abaixo deste tamanho a ordem natural é mantida (o ganho não compensa e o pivô acusado num mecanismo fica o mesmo).</summary>
    private const int ReorderFrom = 400;

    private readonly double[][] _rows; // linha i: colunas first[i]..i, na ordem permutada
    private readonly int[] _first;
    private readonly int[] _order;     // posição permutada -> índice original
    private readonly int _n;

    private Cholesky(double[][] rows, int[] first, int[] order)
    {
        _rows = rows;
        _first = first;
        _order = order;
        _n = order.Length;
    }

    /// <summary>
    /// Fatora a matriz. Retorna <c>null</c> e o índice do primeiro pivô nulo ou negativo quando a matriz
    /// não é positiva definida (no contexto estrutural: mecanismo ou grau de liberdade sem rigidez).
    /// </summary>
    public static Cholesky? TryFactor(double[,] a, out int failedIndex, double relativeTolerance = 1e-12) =>
        TryFactor(SparseMatrix.FromDense(a), out failedIndex, relativeTolerance);

    /// <summary>Fatora uma matriz esparsa simétrica (todos os coeficientes guardados, não só um triângulo).</summary>
    internal static Cholesky? TryFactor(SparseMatrix a, out int failedIndex, double relativeTolerance = 1e-12)
    {
        var n = a.Size;
        var order = n >= ReorderFrom ? ReverseCuthillMcKee(a) : Enumerable.Range(0, n).ToArray();
        var position = new int[n];
        for (var i = 0; i < n; i++)
        {
            position[order[i]] = i;
        }

        var maxDiagonal = 0.0;
        for (var i = 0; i < n; i++)
        {
            maxDiagonal = Math.Max(maxDiagonal, Math.Abs(a[i, i]));
        }

        var tolerance = relativeTolerance * Math.Max(maxDiagonal, double.Epsilon);
        var first = new int[n];
        var rows = new double[n][];
        for (var i = 0; i < n; i++)
        {
            var source = a.Row(order[i]);
            var start = i;
            foreach (var (column, value) in source)
            {
                if (value != 0.0 && position[column] < start)
                {
                    start = position[column];
                }
            }

            first[i] = start;
            var row = new double[i - start + 1];
            foreach (var (column, value) in source)
            {
                var j = position[column];
                if (j <= i && j >= start)
                {
                    row[j - start] = value;
                }
            }

            rows[i] = row;
        }

        for (var i = 0; i < n; i++)
        {
            var row = rows[i];
            var fi = first[i];
            for (var j = fi; j <= i; j++)
            {
                var other = rows[j];
                var fj = first[j];
                var k0 = Math.Max(fi, fj);
                var s = row[j - fi] - Dot(row.AsSpan(k0 - fi, j - k0), other.AsSpan(k0 - fj, j - k0));

                if (j < i)
                {
                    row[j - fi] = s / other[j - fj];
                }
                else
                {
                    if (s <= tolerance)
                    {
                        failedIndex = order[i];
                        return null;
                    }

                    row[j - fi] = Math.Sqrt(s);
                }
            }
        }

        failedIndex = -1;
        return new Cholesky(rows, first, order);
    }

    /// <summary>
    /// Produto escalar do laço interno da fatoração, com instruções vetoriais (AVX): metade do tempo nas grelhas 3D
    /// de 15 000 a 87 000 incógnitas (estudo com o OpenSees, gap 3).
    /// </summary>
    internal static double Dot(ReadOnlySpan<double> x, ReadOnlySpan<double> y)
    {
        var sum = 0.0;
        var i = 0;
        if (Vector.IsHardwareAccelerated && x.Length >= 2 * Vector<double>.Count)
        {
            var vx = MemoryMarshal.Cast<double, Vector<double>>(x);
            var vy = MemoryMarshal.Cast<double, Vector<double>>(y);
            var acc = Vector<double>.Zero;
            for (var v = 0; v < vx.Length; v++)
            {
                acc += vx[v] * vy[v];
            }

            sum = Vector.Sum(acc);
            i = vx.Length * Vector<double>.Count;
        }

        for (; i < x.Length; i++)
        {
            sum += x[i] * y[i];
        }

        return sum;
    }

    /// <summary>Ordem de eliminação usada na fatoração em perfil (Cuthill-McKee invertida nas matrizes grandes).</summary>
    internal static int[] Ordering(SparseMatrix a) =>
        a.Size >= ReorderFrom ? ReverseCuthillMcKee(a) : Enumerable.Range(0, a.Size).ToArray();

    /// <summary>Renumeração de Cuthill-McKee invertida a partir do padrão de coeficientes não nulos.</summary>
    private static int[] ReverseCuthillMcKee(SparseMatrix a)
    {
        var n = a.Size;
        var neighbors = new List<int>[n];
        for (var i = 0; i < n; i++)
        {
            neighbors[i] = a.Row(i).Where(kv => kv.Key != i && kv.Value != 0.0).Select(kv => kv.Key).ToList();
        }

        var visited = new bool[n];
        var result = new List<int>(n);
        foreach (var seed in Enumerable.Range(0, n).OrderBy(i => neighbors[i].Count))
        {
            if (visited[seed])
            {
                continue;
            }

            var queue = new Queue<int>();
            queue.Enqueue(seed);
            visited[seed] = true;
            while (queue.Count > 0)
            {
                var node = queue.Dequeue();
                result.Add(node);
                foreach (var next in neighbors[node].Where(x => !visited[x]).OrderBy(x => neighbors[x].Count))
                {
                    visited[next] = true;
                    queue.Enqueue(next);
                }
            }
        }

        result.Reverse();
        return result.ToArray();
    }

    /// <summary>Resolve K·x = b.</summary>
    public double[] Solve(double[] b) => BackSolve(ForwardSolve(b));

    /// <summary>Resolve L·y = P·b (substituição direta, na ordem interna).</summary>
    public double[] ForwardSolve(double[] b)
    {
        var y = new double[_n];
        for (var i = 0; i < _n; i++)
        {
            var row = _rows[i];
            var fi = _first[i];
            var s = b[_order[i]];
            for (var k = fi; k < i; k++)
            {
                s -= row[k - fi] * y[k];
            }

            y[i] = s / row[i - fi];
        }

        return y;
    }

    /// <summary>Resolve Lᵀ·(P·x) = y e devolve x na ordem original (substituição inversa).</summary>
    public double[] BackSolve(double[] y)
    {
        var z = (double[])y.Clone();
        for (var i = _n - 1; i >= 0; i--)
        {
            var row = _rows[i];
            var fi = _first[i];
            z[i] /= row[i - fi];
            var zi = z[i];
            for (var k = fi; k < i; k++)
            {
                z[k] -= row[k - fi] * zi;
            }
        }

        var x = new double[_n];
        for (var i = 0; i < _n; i++)
        {
            x[_order[i]] = z[i];
        }

        return x;
    }
}
