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

    /// <summary>A partir deste tamanho a fatoração usa os núcleos do processador; abaixo, repartir custa mais que a conta.</summary>
    private const int ParallelFrom = 3000;

    private const int ParallelBlock = 96;
    private const int ParallelGroup = 12;
    private const int ParallelColumns = 16;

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
    /// Menor razão entre o pivô e o coeficiente da diagonal antes da eliminação, com o índice original da incógnita:
    /// −log10 da razão é o número de algarismos perdidos naquela incógnita (quase mecanismo ou rigidezes muito
    /// desproporcionais; Bathe, Finite Element Procedures, 2ª ed., seção 8.2.6).
    /// </summary>
    public (double Ratio, int Index) WorstPivot { get; private init; } = (1, -1);

    /// <summary>Ordem da matriz fatorada.</summary>
    internal int Size => _n;

    /// <summary>Coeficientes guardados no perfil.</summary>
    internal long Stored => _rows.Sum(r => (long)r.Length);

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
        var (worst, worstIndex) = (1.0, -1);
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

        // Linha i: coeficientes de L nas colunas from..to−1 (to ≤ i), que só dependem das linhas anteriores a "to".
        void Eliminate(int i, int from, int to)
        {
            var row = rows[i];
            var fi = first[i];
            for (var j = Math.Max(fi, from); j < to; j++)
            {
                var other = rows[j];
                var fj = first[j];
                var k0 = Math.Max(fi, fj);
                row[j - fi] = (row[j - fi] - Dot(row.AsSpan(k0 - fi, j - k0), other.AsSpan(k0 - fj, j - k0))) / other[j - fj];
            }
        }

        // Por blocos de linhas: a parte à esquerda do bloco é independente linha a linha e sai em paralelo; o resto, em
        // ordem. As contas são as mesmas da ordem natural, com o mesmo arredondamento.
        var block = n >= ParallelFrom ? ParallelBlock : n;
        for (var start = 0; start < n; start += block)
        {
            var end = Math.Min(start + block, n);
            var done = start;
            if (start > 0)
            {
                Parallel.For(0, (end - start + ParallelGroup - 1) / ParallelGroup, g =>
                {
                    // O grupo de linhas passa junto por poucas colunas de cada vez: as linhas lidas ficam na memória
                    // cache do núcleo e servem ao grupo inteiro (ler o perfil todo a cada linha era o que limitava).
                    var (from, to) = (done + g * ParallelGroup, Math.Min(done + (g + 1) * ParallelGroup, end));
                    for (var c = first.AsSpan(from, to - from).ToArray().Min(); c < done; c += ParallelColumns)
                    {
                        for (var i = from; i < to; i++)
                        {
                            Eliminate(i, c, Math.Min(c + ParallelColumns, done));
                        }
                    }
                });
            }

            for (var i = start; i < end; i++)
            {
                Eliminate(i, done, i);
                var row = rows[i];
                var head = row.AsSpan(0, i - first[i]);
                var s = row[^1] - Dot(head, head);
                if (s <= tolerance)
                {
                    failedIndex = order[i];
                    return null;
                }

                if (s < worst * row[^1])
                {
                    (worst, worstIndex) = (s / row[^1], order[i]);
                }

                row[^1] = Math.Sqrt(s);
            }
        }

        failedIndex = -1;
        return new Cholesky(rows, first, order) { WorstPivot = (worst, worstIndex) };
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
            // Quatro somas em paralelo: uma só espera a latência de cada soma antes da próxima.
            Vector<double> a0 = default, a1 = default, a2 = default, a3 = default;
            var v = 0;
            for (; v + 4 <= vx.Length; v += 4)
            {
                a0 += vx[v] * vy[v];
                a1 += vx[v + 1] * vy[v + 1];
                a2 += vx[v + 2] * vy[v + 2];
                a3 += vx[v + 3] * vy[v + 3];
            }

            for (; v < vx.Length; v++)
            {
                a0 += vx[v] * vy[v];
            }

            sum = Vector.Sum(a0 + a1 + (a2 + a3));
            i = vx.Length * Vector<double>.Count;
        }

        for (; i < x.Length; i++)
        {
            sum += x[i] * y[i];
        }

        return sum;
    }

    /// <summary>y −= f·x, com instruções vetoriais.</summary>
    private static void SubtractScaled(Span<double> y, ReadOnlySpan<double> x, double f)
    {
        var vy = MemoryMarshal.Cast<double, Vector<double>>(y);
        var vx = MemoryMarshal.Cast<double, Vector<double>>(x);
        for (var v = 0; v < vy.Length; v++)
        {
            vy[v] -= vx[v] * f;
        }

        for (var i = vy.Length * Vector<double>.Count; i < y.Length; i++)
        {
            y[i] -= x[i] * f;
        }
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
            y[i] = (b[_order[i]] - Dot(row.AsSpan(0, i - fi), y.AsSpan(fi, i - fi))) / row[i - fi];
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
            SubtractScaled(z.AsSpan(fi, i - fi), row.AsSpan(0, i - fi), zi);
        }

        var x = new double[_n];
        for (var i = 0; i < _n; i++)
        {
            x[_order[i]] = z[i];
        }

        return x;
    }
}
