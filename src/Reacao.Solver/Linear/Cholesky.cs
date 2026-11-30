namespace Reacao.Solver.Linear;

/// <summary>
/// Fatoração de Cholesky (K = L·Lᵀ) para matrizes simétricas positivas definidas, em perfil (skyline): cada linha
/// guarda só do primeiro coeficiente não nulo até a diagonal, e o preenchimento fica dentro desse perfil.
/// Em sistemas grandes as incógnitas são renumeradas pelo algoritmo de Cuthill-McKee invertido, que reduz o perfil
/// (George e Liu, Computer Solution of Large Sparse Positive Definite Systems, cap. 4). O custo cai de n³ para
/// cerca de n·b², com b a largura média do perfil. A matriz de entrada ainda é densa; o armazenamento esparso da
/// montagem é o passo seguinte.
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
    public static Cholesky? TryFactor(double[,] a, out int failedIndex, double relativeTolerance = 1e-12)
    {
        var n = a.GetLength(0);
        var order = n >= ReorderFrom ? ReverseCuthillMcKee(a) : Enumerable.Range(0, n).ToArray();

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
            var oi = order[i];
            var start = i;
            for (var j = 0; j < i; j++)
            {
                if (a[oi, order[j]] != 0.0)
                {
                    start = j;
                    break;
                }
            }

            first[i] = start;
            var row = new double[i - start + 1];
            for (var j = start; j <= i; j++)
            {
                row[j - start] = a[oi, order[j]];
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

    /// <summary>Renumeração de Cuthill-McKee invertida a partir do padrão de coeficientes não nulos.</summary>
    private static int[] ReverseCuthillMcKee(double[,] a)
    {
        var n = a.GetLength(0);
        var neighbors = new List<int>[n];
        for (var i = 0; i < n; i++)
        {
            neighbors[i] = new List<int>();
        }

        for (var i = 0; i < n; i++)
        {
            for (var j = 0; j < i; j++)
            {
                if (a[i, j] != 0.0)
                {
                    neighbors[i].Add(j);
                    neighbors[j].Add(i);
                }
            }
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
