using System.Numerics;

namespace Reacao.OpenSees;

/// <summary>
/// Fatores de flambagem a partir das matrizes K e Kg que o OpenSees montou: os menores λ positivos de
/// (K + λ·Kg)·φ = 0, a mesma definição do <c>BucklingAnalysis</c> do Reação (Cook, Malkus e Plesha, Concepts and
/// Applications of Finite Element Analysis, 3ª ed., seção 14.5, eqs. 14.5-2 a 14.5-5).
/// <para>
/// Com K positiva definida, o número de pivôs negativos da fatoração L·D·Lᵀ de K + λ·Kg é o número de fatores entre 0 e λ
/// (lei da inércia de Sylvester; Bathe, Finite Element Procedures, 2ª ed., seção 11.4). Cada fator sai por bisseção dessa
/// contagem, que não pula fatores repetidos, e a fatoração em perfil aproveita a numeração RCM do OpenSees.
/// </para>
/// </summary>
internal static class BucklingEigen
{
    /// <summary>Os primeiros <paramref name="modes"/> fatores positivos, em ordem crescente.</summary>
    /// <exception cref="InvalidOperationException">K não é positiva definida (estrutura instável).</exception>
    public static double[] Factors(double[,] k, double[,] kg, int modes)
    {
        var n = k.GetLength(0);
        // Linha i do triângulo inferior, da primeira coluna não nula até a diagonal.
        var first = new int[n];
        var (a, g) = (new double[n][], new double[n][]);
        for (var i = 0; i < n; i++)
        {
            while (first[i] < i && k[i, first[i]] == 0 && k[first[i], i] == 0 && kg[i, first[i]] == 0 && kg[first[i], i] == 0)
            {
                first[i]++;
            }

            (a[i], g[i]) = (new double[i - first[i] + 1], new double[i - first[i] + 1]);
            for (var j = first[i]; j <= i; j++)
            {
                a[i][j - first[i]] = 0.5 * (k[i, j] + k[j, i]);
                g[i][j - first[i]] = 0.5 * (kg[i, j] + kg[j, i]);
            }
        }

        var work = first.Select((f, i) => new double[i - f + 1]).ToArray();
        int Count(double factor) => NegativePivots(a, g, first, factor, work);
        if (Count(0) > 0)
        {
            throw new InvalidOperationException("A matriz de rigidez do OpenSees não é positiva definida (estrutura instável ou mecanismo).");
        }

        // Escala: o menor fator em módulo, dos dois sinais da carga, a menos de um fator 4. Acima de 10¹² vezes ele é arredondamento.
        var ratio = Enumerable.Range(0, n).Max(i => g[i].Max(Math.Abs) / a[i][^1]);
        if (ratio == 0 || double.IsNaN(ratio))
        {
            return [];
        }

        var low = 1 / ratio;
        while (Count(low) + Count(-low) > 0)
        {
            low /= 4;
        }

        while (Count(4 * low) + Count(-4 * low) == 0)
        {
            low *= 4;
        }

        // Contagens já feitas: cada fator começa no intervalo mais estreito que elas dão.
        var known = new SortedDictionary<double, int> { [low] = 0 };
        var top = low;
        while (known[top] < modes && top < 1e12 * low)
        {
            top *= 4;
            known[top] = Count(top);
        }

        var result = new List<double>();
        for (var mode = 1; mode <= modes && known[top] >= mode; mode++)
        {
            var from = known.Last(x => x.Value < mode).Key;
            var to = known.First(x => x.Value >= mode).Key;
            while (to - from > 1e-12 * to)
            {
                var middle = 0.5 * (from + to);
                if ((known[middle] = Count(middle)) >= mode)
                {
                    to = middle;
                }
                else
                {
                    from = middle;
                }
            }

            result.Add(0.5 * (from + to));
        }

        return result.ToArray();
    }

    /// <summary>Número de pivôs negativos de K + λ·Kg (L·D·Lᵀ em perfil, por linhas, sem trocar linhas).</summary>
    private static int NegativePivots(double[][] k, double[][] kg, int[] first, double factor, double[][] l)
    {
        var diagonal = new double[k.Length];
        var negative = 0;
        for (var i = 0; i < k.Length; i++)
        {
            var (row, fi) = (l[i], first[i]);
            for (var j = 0; j < row.Length; j++)
            {
                row[j] = k[i][j] + factor * kg[i][j];
            }

            // row guarda L·D até a divisão pelo pivô, feita depois de todos os produtos da linha.
            for (var j = fi + 1; j < i; j++)
            {
                var from = Math.Max(fi, first[j]);
                row[j - fi] -= Dot(row.AsSpan(from - fi, j - from), l[j].AsSpan(from - first[j], j - from));
            }

            var d = row[^1];
            for (var j = fi; j < i; j++)
            {
                var value = row[j - fi] / diagonal[j];
                d -= value * row[j - fi];
                row[j - fi] = value;
            }

            diagonal[i] = d == 0 ? 1e-300 : d;
            negative += d < 0 ? 1 : 0;
        }

        return negative;
    }

    private static double Dot(ReadOnlySpan<double> a, ReadOnlySpan<double> b)
    {
        var sum = Vector<double>.Zero;
        var i = 0;
        for (; i <= a.Length - Vector<double>.Count; i += Vector<double>.Count)
        {
            sum += new Vector<double>(a[i..]) * new Vector<double>(b[i..]);
        }

        var total = Vector.Sum(sum);
        for (; i < a.Length; i++)
        {
            total += a[i] * b[i];
        }

        return total;
    }
}
