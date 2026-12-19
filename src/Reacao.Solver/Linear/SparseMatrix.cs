namespace Reacao.Solver.Linear;

/// <summary>
/// Matriz quadrada esparsa montada por coeficientes (um dicionário por linha). Guarda só os coeficientes não nulos:
/// a memória cresce com o número de ligações entre graus de liberdade, não com o quadrado do tamanho.
/// </summary>
internal sealed class SparseMatrix
{
    private readonly Dictionary<int, double>[] _rows;

    public SparseMatrix(int size)
    {
        Size = size;
        _rows = new Dictionary<int, double>[size];
        for (var i = 0; i < size; i++)
        {
            _rows[i] = new Dictionary<int, double>();
        }
    }

    public int Size { get; }

    public double this[int i, int j]
    {
        get => _rows[i].TryGetValue(j, out var value) ? value : 0.0;
        set
        {
            if (value != 0.0 || _rows[i].ContainsKey(j))
            {
                _rows[i][j] = value;
            }
        }
    }

    /// <summary>Coeficientes guardados da linha (coluna, valor).</summary>
    public IReadOnlyDictionary<int, double> Row(int i) => _rows[i];

    /// <summary>Impressão da matriz (independe da ordem de inserção): matrizes iguais têm a mesma.</summary>
    public long Fingerprint()
    {
        var print = (long)Size;
        for (var i = 0; i < Size; i++)
        {
            foreach (var (j, v) in _rows[i])
            {
                print += HashCode.Combine(i, j, v);
            }
        }

        return print;
    }

    /// <summary>Mesma ordem e os mesmos coeficientes, termo a termo.</summary>
    public bool SameAs(SparseMatrix other)
    {
        if (other.Size != Size)
        {
            return false;
        }

        for (var i = 0; i < Size; i++)
        {
            var (a, b) = (_rows[i], other._rows[i]);
            if (a.Count != b.Count)
            {
                return false;
            }

            foreach (var (j, v) in a)
            {
                if (!b.TryGetValue(j, out var w) || v != w)
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>Produto da matriz por um vetor.</summary>
    public double[] Multiply(double[] x)
    {
        var y = new double[Size];
        for (var i = 0; i < Size; i++)
        {
            var sum = 0.0;
            foreach (var (j, value) in _rows[i])
            {
                sum += value * x[j];
            }

            y[i] = sum;
        }

        return y;
    }

    public static SparseMatrix FromDense(double[,] dense)
    {
        var n = dense.GetLength(0);
        var result = new SparseMatrix(n);
        for (var i = 0; i < n; i++)
        {
            for (var j = 0; j < n; j++)
            {
                if (dense[i, j] != 0.0)
                {
                    result._rows[i][j] = dense[i, j];
                }
            }
        }

        return result;
    }

    public double[,] ToDense()
    {
        var dense = new double[Size, Size];
        for (var i = 0; i < Size; i++)
        {
            foreach (var (j, value) in _rows[i])
            {
                dense[i, j] = value;
            }
        }

        return dense;
    }
}
