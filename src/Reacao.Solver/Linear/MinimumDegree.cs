namespace Reacao.Solver.Linear;

/// <summary>
/// Ordem de eliminação por grau mínimo aproximado, no grafo quociente (Amestoy, Davis e Duff, An Approximate Minimum
/// Degree Ordering Algorithm, SIAM J. Matrix Anal. Appl. 17(4), 1996): elimina primeiro a incógnita com menos vizinhas,
/// o que deixa poucos coeficientes novos na fatoração esparsa. Num prédio cada laje sai quase sozinha e só os pilares
/// ligam uma à outra; a ordem de Cuthill-McKee carregaria a largura de todas as lajes até o fim.
/// </summary>
internal static class MinimumDegree
{
    /// <summary>Ordem de eliminação (posição → índice original).</summary>
    /// <param name="neighbors">Vizinhas de cada incógnita, sem ela mesma (grafo simétrico).</param>
    public static int[] Order(int[][] neighbors)
    {
        var n = neighbors.Length;
        // Variável i representa Weight[i] incógnitas de mesma vizinhança (0 = já absorvida); Next encadeia as incógnitas.
        var weight = new int[n];
        var next = new int[n];
        var last = new int[n];
        for (var i = 0; i < n; i++)
        {
            (weight[i], next[i], last[i]) = (1, -1, i);
        }

        void Absorb(int into, int from)
        {
            weight[into] += weight[from];
            weight[from] = 0;
            next[last[into]] = from;
            last[into] = last[from];
        }

        // Os graus de liberdade do mesmo nó têm quase sempre a mesma vizinhança: viram uma variável só já na partida.
        foreach (var group in Enumerable.Range(0, n).GroupBy(i => neighbors[i].Aggregate((long)i * i * 31 + i, (h, j) => h + (long)j * j * 31 + j)))
        {
            var heads = new List<int>();
            foreach (var i in group)
            {
                var head = heads.FindIndex(h => SameClosed(neighbors, h, i));
                if (head >= 0)
                {
                    Absorb(heads[head], i);
                }
                else
                {
                    heads.Add(i);
                }
            }
        }

        var variables = new List<int>[n];  // vizinhas ainda ligadas por coeficientes da matriz
        var elements = new List<int>[n];   // elementos (incógnitas já eliminadas) em que a variável aparece
        var boundary = new int[n][];       // variáveis de cada elemento; nulo = não é elemento ou foi absorvido
        var degree = new int[n];
        var queue = new PriorityQueue<int, (int Degree, int Index)>();
        for (var i = 0; i < n; i++)
        {
            if (weight[i] == 0)
            {
                continue;
            }

            variables[i] = neighbors[i].Where(j => weight[j] > 0).ToList();
            elements[i] = new List<int>();
            degree[i] = variables[i].Sum(j => weight[j]);
            queue.Enqueue(i, (degree[i], i));
        }

        var order = new List<int>(n);
        var eliminated = new bool[n];
        var mark = new int[n];      // mark[i] == p: i está na fronteira do pivô p (índices deslocados de 1)
        var outside = new int[n];   // |Le \ Lp| de cada elemento, válido quando stamp[e] == p
        var stamp = new int[n];
        var remaining = n;
        var alike = new Dictionary<long, List<int>>();
        while (queue.TryDequeue(out var p, out var key))
        {
            if (eliminated[p] || weight[p] == 0 || key.Degree != degree[p])
            {
                continue;
            }

            // Fronteira do novo elemento: vizinhas diretas e as dos elementos que ele absorve.
            var tag = p + 1;
            mark[p] = tag;
            var front = new List<int>();
            void Take(IEnumerable<int> source)
            {
                foreach (var i in source)
                {
                    if (weight[i] > 0 && !eliminated[i] && mark[i] != tag)
                    {
                        mark[i] = tag;
                        front.Add(i);
                    }
                }
            }

            Take(variables[p]);
            foreach (var e in elements[p])
            {
                if (boundary[e] is { } vars)
                {
                    Take(vars);
                    boundary[e] = null!;
                }
            }

            eliminated[p] = true;
            remaining -= weight[p];
            for (var i = p; i >= 0; i = next[i])
            {
                order.Add(i);
            }

            var size = front.Sum(i => weight[i]);
            foreach (var i in front)
            {
                foreach (var e in elements[i])
                {
                    if (boundary[e] is null)
                    {
                        continue;
                    }

                    if (stamp[e] != tag)
                    {
                        stamp[e] = tag;
                        outside[e] = boundary[e].Sum(j => eliminated[j] ? 0 : weight[j]);
                    }

                    outside[e] -= weight[i];
                }
            }

            alike.Clear();
            foreach (var i in front)
            {
                // Elemento contido na fronteira nova não acrescenta nada: é absorvido.
                elements[i].RemoveAll(e => boundary[e] is null || outside[e] == 0);
                variables[i].RemoveAll(j => weight[j] == 0 || eliminated[j] || mark[j] == tag);
                long hash = 0;
                var external = 0;
                foreach (var e in elements[i])
                {
                    external += outside[e];
                    hash += (long)e * e * 31 + e;
                }

                foreach (var j in variables[i])
                {
                    external += weight[j];
                    hash += (long)j * j * 17 + j;
                }

                elements[i].Add(p);
                degree[i] = external; // a parte da fronteira entra depois das fusões
                if (!alike.TryGetValue(hash, out var same))
                {
                    alike[hash] = same = new List<int>();
                }

                var twin = same.FindIndex(j => elements[j].Count == elements[i].Count && variables[j].Count == variables[i].Count
                    && elements[j].ToHashSet().SetEquals(elements[i]) && variables[j].ToHashSet().SetEquals(variables[i]));
                if (twin >= 0)
                {
                    Absorb(same[twin], i);
                }
                else
                {
                    same.Add(i);
                }
            }

            boundary[p] = front.Where(i => weight[i] > 0).ToArray();
            foreach (var i in boundary[p])
            {
                degree[i] = Math.Min(remaining - weight[i], degree[i] + size - weight[i]);
                queue.Enqueue(i, (degree[i], i));
            }
        }

        return order.ToArray();
    }

    private static bool SameClosed(int[][] neighbors, int a, int b)
    {
        if (neighbors[a].Length != neighbors[b].Length)
        {
            return false;
        }

        var set = neighbors[a].Append(a).ToHashSet();
        return set.Contains(b) && neighbors[b].All(set.Contains);
    }
}
