using System.Numerics;
using System.Runtime.InteropServices;

namespace Reacao.Solver.Linear;

/// <summary>
/// Fatoração de Cholesky (K = L·Lᵀ) para matrizes simétricas positivas definidas, esparsa e multifrontal: as incógnitas
/// com a mesma estrutura formam um bloco denso (frente), cada frente soma as contribuições das que dependem dela e passa
/// adiante a sua (Duff e Reid, The Multifrontal Solution of Indefinite Sparse Symmetric Linear Equations, ACM TOMS 9(3),
/// 1983; Davis, Direct Methods for Sparse Linear Systems, 2006, cap. 4). Em sistemas grandes a ordem de eliminação é a
/// de grau mínimo (<see cref="MinimumDegree"/>).
/// </summary>
public sealed class Cholesky
{
    /// <summary>Abaixo deste tamanho a ordem natural é mantida (o ganho não compensa e o pivô acusado num mecanismo fica o mesmo).</summary>
    private const int ReorderFrom = 400;

    /// <summary>Contas (multiplicações) a partir das quais vale repartir entre os núcleos.</summary>
    private const double ParallelWork = 3e7;

    /// <summary>Lado dos blocos das contas densas: três deles cabem na memória cache do núcleo.</summary>
    private const int Tile = 64;

    private readonly Front[] _fronts;  // em pós-ordem: quem contribui vem antes de quem recebe
    private readonly int[] _order;     // posição permutada -> índice original
    private readonly int _n;

    private Cholesky(Front[] fronts, int[] order)
    {
        _fronts = fronts;
        _order = order;
        _n = order.Length;
    }

    /// <summary>Colunas First..First+Width−1 e as linhas abaixo delas com coeficientes, em um bloco denso por linhas.</summary>
    private sealed class Front(int first, int width, int[] below)
    {
        public int First => first;
        public int Width => width;

        /// <summary>Linhas abaixo do bloco diagonal (posição permutada, em ordem crescente).</summary>
        public int[] Below => below;

        /// <summary>(Width + Below) linhas de Width coeficientes de L.</summary>
        public double[] L { get; } = new double[(long)width * (width + below.Length)];

        /// <summary>Contribuição para as frentes seguintes (triângulo inferior por linhas), até ser somada.</summary>
        public double[]? Update { get; set; }

        public Span<double> Row(int i) => L.AsSpan(i * width, width);
    }

    /// <summary>
    /// Menor razão entre o pivô e o coeficiente da diagonal antes da eliminação, com o índice original da incógnita:
    /// −log10 da razão é o número de algarismos perdidos naquela incógnita (quase mecanismo ou rigidezes muito
    /// desproporcionais; Bathe, Finite Element Procedures, 2ª ed., seção 8.2.6).
    /// </summary>
    public (double Ratio, int Index) WorstPivot { get; private init; } = (1, -1);

    /// <summary>Ordem da matriz fatorada.</summary>
    internal int Size => _n;

    /// <summary>Coeficientes guardados.</summary>
    internal long Stored => _fronts.Sum(f => (long)f.L.Length);

    /// <summary>
    /// Fatora a matriz. Retorna <c>null</c> e o índice do primeiro pivô nulo ou negativo quando a matriz
    /// não é positiva definida (no contexto estrutural: mecanismo ou grau de liberdade sem rigidez).
    /// </summary>
    public static Cholesky? TryFactor(double[,] a, out int failedIndex, double relativeTolerance = 1e-12) =>
        TryFactor(SparseMatrix.FromDense(a), out failedIndex, relativeTolerance);

    /// <summary>Fatora uma matriz esparsa simétrica (todos os coeficientes guardados, não só um triângulo).</summary>
    /// <param name="like">
    /// Fatoração de uma matriz com quase os mesmos coeficientes não nulos (a iteração anterior): a ordem de eliminação
    /// dela serve e poupa a procura, que nas malhas custa mais do que a própria fatoração.
    /// </param>
    internal static Cholesky? TryFactor(SparseMatrix a, out int failedIndex, double relativeTolerance = 1e-12, Cholesky? like = null)
    {
        var n = a.Size;
        var neighbors = Neighbors(a);
        var elimination = n < ReorderFrom ? Enumerable.Range(0, n).ToArray()
            : like?.Size == n ? like._order : MinimumDegree.Order(neighbors);
        var post = PostOrder(EliminationTree(neighbors, elimination));
        var order = Array.ConvertAll(post, i => elimination[i]);
        var position = Invert(order);
        var parent = EliminationTree(neighbors, order);
        var fronts = Symbolic(neighbors, order, position, parent, out var frontOf);

        var diagonal = new double[n];
        var maxDiagonal = 0.0;
        for (var i = 0; i < n; i++)
        {
            diagonal[i] = a[order[i], order[i]];
            maxDiagonal = Math.Max(maxDiagonal, Math.Abs(diagonal[i]));
        }

        // Abaixo da tolerância sobre a maior diagonal, o pivô só é nulo se também caiu em relação à diagonal da própria
        // linha (perdeu seis algarismos) ou se fica abaixo de 1/100 dela: uma barra de fração de milímetro
        // (12·E·I/L³ ~ 10¹⁵) não pode tornar "sem rigidez" o giro de casca, que é real mas 10¹³ menor.
        var tolerance = relativeTolerance * Math.Max(maxDiagonal, double.Epsilon);
        var children = new List<int>[fronts.Length];
        var work = new double[fronts.Length]; // contas da frente e de todas as que contribuem para ela
        var top = new int[fronts.Length];     // frente que recebe a contribuição (−1 = nenhuma)
        for (var s = 0; s < fronts.Length; s++)
        {
            var f = fronts[s];
            double rows = f.Width + f.Below.Length;
            work[s] += f.Width * rows * rows / 2;
            top[s] = f.Below.Length > 0 ? frontOf[f.Below[0]] : -1;
            if (top[s] >= 0)
            {
                work[top[s]] += work[s];
                (children[top[s]] ??= new List<int>()).Add(s);
            }
        }

        // Pivô que falhou (posição na ordem de eliminação; n = nenhum) e o pior de cada frente. Quem recebe de uma frente
        // que falhou não é calculado; as outras seguem, para acusar sempre o primeiro da ordem.
        var failed = new int[fronts.Length];
        var worst = new (double Ratio, int Index)[fronts.Length];
        void Factor(int s, bool parallel)
        {
            var f = fronts[s];
            failed[s] = n;
            worst[s] = (1, -1);
            foreach (var c in children[s] ?? [])
            {
                if (failed[c] < n)
                {
                    failed[s] = Math.Min(failed[s], failed[c]);
                }
            }

            if (failed[s] < n)
            {
                return;
            }

            Assemble(f, a, order, position);
            f.Update = new double[(long)f.Below.Length * (f.Below.Length + 1) / 2];
            foreach (var c in children[s] ?? [])
            {
                Extend(fronts[c], f, parallel);
                fronts[c].Update = null;
            }

            var bad = Eliminate(f, diagonal, tolerance, ref worst[s], parallel);
            if (bad >= 0)
            {
                failed[s] = post[bad];
            }
        }

        var total = 0.0;
        for (var s = 0; s < fronts.Length; s++)
        {
            total += top[s] < 0 ? work[s] : 0;
        }

        if (total < ParallelWork)
        {
            for (var s = 0; s < fronts.Length; s++)
            {
                Factor(s, false);
            }
        }
        else
        {
            // Ramos independentes da árvore em paralelo (um ramo é uma faixa contígua da pós-ordem); o tronco, que junta
            // os ramos, sai em ordem com as contas de cada frente repartidas.
            var share = total / (8 * Environment.ProcessorCount);
            var branches = new List<(int From, int To)>();
            var trunk = new List<int>();
            var from = 0;
            for (var s = 0; s < fronts.Length; s++)
            {
                if (work[s] > share)
                {
                    trunk.Add(s);
                    from = s + 1;
                }
                else if (top[s] < 0 || work[top[s]] > share)
                {
                    branches.Add((from, s));
                    from = s + 1;
                }
            }

            Parallel.ForEach(branches.OrderByDescending(b => work[b.To]), b =>
            {
                for (var s = b.From; s <= b.To; s++)
                {
                    Factor(s, false);
                }
            });
            foreach (var s in trunk)
            {
                double rows = fronts[s].Width + fronts[s].Below.Length;
                Factor(s, fronts[s].Width * rows * rows / 2 > ParallelWork);
            }
        }

        var first = failed.DefaultIfEmpty(n).Min();
        if (first < n)
        {
            failedIndex = elimination[first];
            return null;
        }

        failedIndex = -1;
        (double Ratio, int Index) weakest = (1, -1);
        foreach (var w in worst)
        {
            weakest = w.Ratio < weakest.Ratio ? (w.Ratio, order[w.Index]) : weakest;
        }

        return new Cholesky(fronts, order) { WorstPivot = weakest };
    }

    /// <summary>
    /// Vizinhas de cada incógnita. O arredondamento da montagem às vezes zera só um dos lados do par (k_ij = 0 e
    /// k_ji = 1e-12): basta um deles para os dois serem vizinhos, senão a árvore de eliminação e as frentes discordam.
    /// </summary>
    private static int[][] Neighbors(SparseMatrix a)
    {
        var lists = new List<int>[a.Size];
        for (var i = 0; i < a.Size; i++)
        {
            lists[i] = new List<int>(a.Row(i).Count);
        }

        for (var i = 0; i < a.Size; i++)
        {
            foreach (var (j, value) in a.Row(i))
            {
                if (j != i && value != 0.0)
                {
                    lists[i].Add(j);
                    if (a[j, i] == 0.0)
                    {
                        lists[j].Add(i);
                    }
                }
            }
        }

        return Array.ConvertAll(lists, l => l.ToArray());
    }

    private static int[] Invert(int[] order)
    {
        var position = new int[order.Length];
        for (var i = 0; i < order.Length; i++)
        {
            position[order[i]] = i;
        }

        return position;
    }

    /// <summary>Árvore de eliminação (Liu, The Role of Elimination Trees in Sparse Factorization, 1990): pai de cada coluna, −1 na raiz.</summary>
    private static int[] EliminationTree(int[][] neighbors, int[] order)
    {
        var position = Invert(order);
        var parent = new int[order.Length];
        var ancestor = new int[order.Length];
        for (var i = 0; i < order.Length; i++)
        {
            parent[i] = ancestor[i] = -1;
            foreach (var neighbor in neighbors[order[i]])
            {
                for (var k = position[neighbor]; k >= 0 && k < i;)
                {
                    var up = ancestor[k];
                    ancestor[k] = i;
                    if (up < 0)
                    {
                        parent[k] = i;
                    }

                    k = up;
                }
            }
        }

        return parent;
    }

    /// <summary>Pós-ordem da árvore: cada ramo numa faixa contígua, filhos antes do pai.</summary>
    private static int[] PostOrder(int[] parent)
    {
        var n = parent.Length;
        var head = new int[n + 1]; // último lugar: as raízes
        var sibling = new int[n];
        Array.Fill(head, -1);
        for (var i = n - 1; i >= 0; i--)
        {
            var p = parent[i] < 0 ? n : parent[i];
            sibling[i] = head[p];
            head[p] = i;
        }

        var result = new int[n];
        var count = 0;
        var stack = new Stack<int>();
        for (var root = head[n]; root >= 0; root = sibling[root])
        {
            stack.Push(root);
            while (stack.Count > 0)
            {
                var i = stack.Peek();
                if (head[i] >= 0)
                {
                    stack.Push(head[i]);
                    head[i] = sibling[head[i]];
                }
                else
                {
                    result[count++] = stack.Pop();
                }
            }
        }

        return result;
    }

    /// <summary>Reparte as colunas em frentes e acha as linhas de cada uma.</summary>
    private static Front[] Symbolic(int[][] neighbors, int[] order, int[] position, int[] parent, out int[] frontOf)
    {
        var n = order.Length;
        var count = new int[n]; // coeficientes de L por coluna, com a diagonal
        var seen = new int[n];
        for (var i = 0; i < n; i++)
        {
            count[i] = 1;
            seen[i] = i;
            foreach (var neighbor in neighbors[order[i]])
            {
                for (var k = position[neighbor]; k < i && seen[k] != i; k = parent[k])
                {
                    count[k]++;
                    seen[k] = i;
                }
            }
        }

        // Colunas em cadeia ficam na mesma frente quando os zeros guardados a mais são poucos: contas densas em blocos
        // maiores saem mais rápido do que muitas frentes pequenas.
        var starts = new List<int>();
        long real = 0;
        for (var i = 0; i < n; i++)
        {
            if (starts.Count > 0 && parent[i - 1] == i)
            {
                long width = i - starts[^1] + 1;
                var stored = width * (width + 1) / 2 + width * (count[i] - 1);
                if (stored <= 1.15 * (real + count[i]) + 64)
                {
                    real += count[i];
                    continue;
                }
            }

            starts.Add(i);
            real = count[i];
        }

        frontOf = new int[n];
        var fronts = new Front[starts.Count];
        var incoming = new List<int>[fronts.Length];
        var below = new List<int>();
        Array.Fill(seen, -1);
        for (var s = 0; s < fronts.Length; s++)
        {
            var end = s + 1 < fronts.Length ? starts[s + 1] : n;
            below.Clear();
            void Take(int row)
            {
                if (row >= end && seen[row] != s)
                {
                    seen[row] = s;
                    below.Add(row);
                }
            }

            for (var i = starts[s]; i < end; i++)
            {
                frontOf[i] = s;
                foreach (var neighbor in neighbors[order[i]])
                {
                    Take(position[neighbor]);
                }
            }

            foreach (var c in incoming[s] ?? [])
            {
                foreach (var row in fronts[c].Below)
                {
                    Take(row);
                }
            }

            below.Sort();
            fronts[s] = new Front(starts[s], end - starts[s], below.ToArray());
            if (below.Count > 0)
            {
                var receiver = starts.BinarySearch(below[0]);
                receiver = receiver < 0 ? ~receiver - 1 : receiver;
                (incoming[receiver] ??= new List<int>()).Add(s);
            }
        }

        return fronts;
    }

    /// <summary>Coeficientes da matriz nas colunas da frente.</summary>
    private static void Assemble(Front f, SparseMatrix a, int[] order, int[] position)
    {
        for (var c = 0; c < f.Width; c++)
        {
            foreach (var (column, value) in a.Row(order[f.First + c]))
            {
                var row = position[column] - f.First;
                if (row >= c && value != 0.0)
                {
                    f.Row(row < f.Width ? row : f.Width + Array.BinarySearch(f.Below, position[column]))[c] = value;
                }
            }
        }
    }

    /// <summary>Soma a contribuição de uma frente na que a recebe.</summary>
    private static void Extend(Front child, Front f, bool parallel)
    {
        var rows = child.Below;
        var local = new int[rows.Length];
        for (int i = 0, k = 0; i < rows.Length; i++)
        {
            if (rows[i] < f.First + f.Width)
            {
                local[i] = rows[i] - f.First;
                continue;
            }

            while (f.Below[k] != rows[i])
            {
                k++;
            }

            local[i] = f.Width + k;
        }

        var inside = Array.FindIndex(local, r => r >= f.Width);
        inside = inside < 0 ? local.Length : inside;
        For(rows.Length, parallel && rows.Length > 4 * Tile, i =>
        {
            var source = child.Update.AsSpan((int)((long)i * (i + 1) / 2), i + 1);
            var panel = f.Row(local[i]);
            var split = Math.Min(inside, i + 1);
            for (var j = 0; j < split; j++)
            {
                panel[local[j]] += source[j];
            }

            if (i >= inside)
            {
                var r = local[i] - f.Width;
                var target = f.Update.AsSpan((int)((long)r * (r + 1) / 2), r + 1);
                for (var j = split; j <= i; j++)
                {
                    target[local[j] - f.Width] += source[j];
                }
            }
        });
    }

    /// <summary>Queda do pivô em relação à diagonal da linha que, abaixo da tolerância global, caracteriza mecanismo.</summary>
    private const double LostDigits = 1e-6;

    /// <summary>Elimina as colunas da frente e desconta a contribuição delas nas linhas de baixo. Devolve a coluna do pivô que falhou ou −1.</summary>
    private static int Eliminate(Front f, double[] diagonal, double tolerance, ref (double Ratio, int Index) worst, bool parallel)
    {
        var (width, m) = (f.Width, f.Below.Length);
        for (var start = 0; start < width; start += Tile)
        {
            var end = Math.Min(start + Tile, width);
            for (var i = start; i < end; i++)
            {
                var row = f.Row(i);
                Reduce(f, row, start, i);
                var head = row[start..i];
                var s = row[i] - Dot(head, head);
                if (!(s > tolerance) && (!(s > 1e-2 * tolerance) || s <= LostDigits * diagonal[f.First + i]))
                {
                    return f.First + i;
                }

                if (s < worst.Ratio * diagonal[f.First + i])
                {
                    worst = (s / diagonal[f.First + i], f.First + i);
                }

                row[i] = Math.Sqrt(s);
            }

            // Linhas abaixo do bloco e, em seguida, o desconto do bloco nas colunas que faltam da própria frente.
            var tiles = (width + m - end + Tile - 1) / Tile;
            For(tiles, parallel, t =>
            {
                for (var i = end + t * Tile; i < Math.Min(end + (t + 1) * Tile, width + m); i++)
                {
                    Reduce(f, f.Row(i), start, end);
                }
            });
            For(tiles, parallel, t =>
            {
                var (from, to) = (end + t * Tile, Math.Min(end + (t + 1) * Tile, width + m));
                for (var c = end; c < Math.Min(to, width); c += Tile)
                {
                    for (var i = from; i < to; i++)
                    {
                        var stop = Math.Min(Math.Min(c + Tile, width), i + 1);
                        SubtractDots(f, i, start, end - start, c, stop, f.Row(i)[c..Math.Max(c, stop)]);
                    }
                }
            });
        }

        // Contribuição para as frentes seguintes: −L₂·L₂ᵀ.
        For((m + Tile - 1) / Tile, parallel, t =>
        {
            var (from, to) = (t * Tile, Math.Min((t + 1) * Tile, m));
            for (var start = 0; start < width; start += Tile)
            {
                var length = Math.Min(Tile, width - start);
                for (var c = 0; c < to; c += Tile)
                {
                    for (var i = from; i < to; i++)
                    {
                        var stop = Math.Min(c + Tile, i + 1);
                        if (stop > c)
                        {
                            SubtractDots(f, width + i, start, length, width + c, width + stop,
                                f.Update.AsSpan((int)((long)i * (i + 1) / 2) + c, stop - c));
                        }
                    }
                }
            }
        });
        return -1;
    }

    /// <summary>Substituição direta da linha no bloco diagonal, colunas from..to−1.</summary>
    private static void Reduce(Front f, Span<double> row, int from, int to)
    {
        for (var j = from; j < to; j++)
        {
            var other = f.Row(j);
            row[j] = (row[j] - Dot(row[from..j], other[from..j])) / other[j];
        }
    }

    /// <summary>target[j] −= L(i, trecho)·L(j, trecho) para j de from a to−1.</summary>
    private static void SubtractDots(Front f, int i, int start, int length, int from, int to, Span<double> target)
    {
        var x = f.Row(i).Slice(start, length);
        var j = from;
        for (; j + 4 <= to; j += 4)
        {
            Dot4(x, f.L.AsSpan(j * f.Width + start), f.Width, target[(j - from)..]);
        }

        for (; j < to; j++)
        {
            target[j - from] -= Dot(x, f.Row(j).Slice(start, length));
        }
    }

    /// <summary>Quatro produtos escalares de uma vez (linhas seguidas de y, a cada <paramref name="stride"/>), descontados de target.</summary>
    private static void Dot4(ReadOnlySpan<double> x, ReadOnlySpan<double> y, int stride, Span<double> target)
    {
        Vector<double> a0 = default, a1 = default, a2 = default, a3 = default;
        var i = 0;
        ref var px = ref MemoryMarshal.GetReference(x);
        ref var py = ref MemoryMarshal.GetReference(y);
        for (; i + Vector<double>.Count <= x.Length; i += Vector<double>.Count)
        {
            var v = Vector.LoadUnsafe(ref px, (nuint)i);
            a0 = Vector.FusedMultiplyAdd(v, Vector.LoadUnsafe(ref py, (nuint)i), a0);
            a1 = Vector.FusedMultiplyAdd(v, Vector.LoadUnsafe(ref py, (nuint)(i + stride)), a1);
            a2 = Vector.FusedMultiplyAdd(v, Vector.LoadUnsafe(ref py, (nuint)(i + 2 * stride)), a2);
            a3 = Vector.FusedMultiplyAdd(v, Vector.LoadUnsafe(ref py, (nuint)(i + 3 * stride)), a3);
        }

        var (s0, s1, s2, s3) = (Vector.Sum(a0), Vector.Sum(a1), Vector.Sum(a2), Vector.Sum(a3));
        for (; i < x.Length; i++)
        {
            s0 += x[i] * y[i];
            s1 += x[i] * y[i + stride];
            s2 += x[i] * y[i + 2 * stride];
            s3 += x[i] * y[i + 3 * stride];
        }

        target[0] -= s0;
        target[1] -= s1;
        target[2] -= s2;
        target[3] -= s3;
    }

    private static void For(int count, bool parallel, Action<int> body)
    {
        if (parallel && count > 1)
        {
            Parallel.For(0, count, body);
            return;
        }

        for (var i = 0; i < count; i++)
        {
            body(i);
        }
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

    /// <summary>Ordem de eliminação das fatorações em perfil, <see cref="SkylineLdl"/> e <see cref="ComplexSkyline"/> (Cuthill-McKee invertida nas matrizes grandes).</summary>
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
    public double[] Solve(double[] b)
    {
        var x = new double[_n];
        Solve(b, x, new double[_n]);
        return x;
    }

    /// <summary>
    /// Resolve K·x = b sem alocar: <paramref name="work"/> (tamanho n) é rascunho. Nos sistemas de malha os vetores
    /// passam de 85 kB e cada alocação ia para o heap de objetos grandes, que só se limpa na coleta completa.
    /// </summary>
    public void Solve(double[] b, double[] x, double[] work)
    {
        for (var i = 0; i < _n; i++)
        {
            work[i] = b[_order[i]];
        }

        Forward(work);
        Back(work);
        for (var i = 0; i < _n; i++)
        {
            x[_order[i]] = work[i];
        }
    }

    /// <summary>Resolve L·y = P·b (substituição direta, na ordem interna).</summary>
    public double[] ForwardSolve(double[] b)
    {
        var y = new double[_n];
        for (var i = 0; i < _n; i++)
        {
            y[i] = b[_order[i]];
        }

        Forward(y);
        return y;
    }

    /// <summary>Resolve Lᵀ·(P·x) = y e devolve x na ordem original (substituição inversa).</summary>
    public double[] BackSolve(double[] y)
    {
        var z = (double[])y.Clone();
        Back(z);
        var x = new double[_n];
        for (var i = 0; i < _n; i++)
        {
            x[_order[i]] = z[i];
        }

        return x;
    }

    /// <summary><see cref="ForwardSolve(double[])"/> em <paramref name="y"/>, sem alocar.</summary>
    internal void ForwardSolve(double[] b, double[] y)
    {
        for (var i = 0; i < _n; i++)
        {
            y[i] = b[_order[i]];
        }

        Forward(y);
    }

    /// <summary><see cref="BackSolve(double[])"/> em <paramref name="x"/>, sem alocar (<paramref name="work"/> é rascunho).</summary>
    internal void BackSolve(double[] y, double[] x, double[] work)
    {
        Array.Copy(y, work, _n);
        Back(work);
        for (var i = 0; i < _n; i++)
        {
            x[_order[i]] = work[i];
        }
    }

    private void Forward(double[] y)
    {
        foreach (var f in _fronts)
        {
            var own = y.AsSpan(f.First, f.Width);
            if (own.IndexOfAnyExcept(0.0) < 0)
            {
                continue; // carga em poucos nós: só passam as frentes acima deles
            }

            for (var i = 0; i < f.Width; i++)
            {
                var row = f.Row(i);
                own[i] = (own[i] - Dot(row[..i], own[..i])) / row[i];
            }

            for (var i = 0; i < f.Below.Length; i++)
            {
                y[f.Below[i]] -= Dot(f.Row(f.Width + i), own);
            }
        }
    }

    private void Back(double[] z)
    {
        for (var s = _fronts.Length - 1; s >= 0; s--)
        {
            var f = _fronts[s];
            var own = z.AsSpan(f.First, f.Width);
            for (var i = 0; i < f.Below.Length; i++)
            {
                SubtractScaled(own, f.Row(f.Width + i), z[f.Below[i]]);
            }

            for (var i = f.Width - 1; i >= 0; i--)
            {
                var row = f.Row(i);
                own[i] /= row[i];
                SubtractScaled(own[..i], row[..i], own[i]);
            }
        }
    }
}
