using System.Collections;

namespace Reacao.Solver.Linear;

/// <summary>
/// Matriz quadrada esparsa montada por coeficientes. Cada linha guarda as colunas e os valores em vetores seguidos, na
/// ordem em que entraram: com as poucas dezenas de coeficientes por linha da análise estrutural, procurar a coluna num
/// vetor sai mais rápido do que num dicionário e ocupa menos da metade da memória.
/// A memória cresce com o número de ligações entre graus de liberdade, não com o quadrado do tamanho.
/// </summary>
internal sealed class SparseMatrix
{
    private readonly SparseRow[] _rows;

    public SparseMatrix(int size)
    {
        Size = size;
        _rows = new SparseRow[size];
        for (var i = 0; i < size; i++)
        {
            _rows[i] = new SparseRow();
        }
    }

    private SparseMatrix(SparseRow[] rows)
    {
        Size = rows.Length;
        _rows = rows;
    }

    public int Size { get; }

    public SparseMatrix Clone() => new(Array.ConvertAll(_rows, r => r.Clone()));

    public double this[int i, int j]
    {
        get => _rows[i].TryGetValue(j, out var value) ? value : 0.0;
        set => _rows[i].Set(j, value);
    }

    /// <summary>Soma ao coeficiente, com uma procura só (a soma pelo indexador faz duas).</summary>
    public void Add(int i, int j, double value) => _rows[i].Add(j, value);

    /// <summary>Coeficiente numa coluna que a linha ainda não tem (quem chama garante): entra sem procura.</summary>
    public void Append(int i, int j, double value) => _rows[i].Append(j, value);

    /// <summary>Coeficientes guardados da linha (coluna, valor).</summary>
    public SparseRow Row(int i) => _rows[i];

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
        Multiply(x, y);
        return y;
    }

    /// <summary>y = A·x, sem alocar.</summary>
    public void Multiply(double[] x, double[] y)
    {
        for (var i = 0; i < Size; i++)
        {
            var sum = 0.0;
            var columns = _rows[i].Columns;
            var values = _rows[i].Values;
            for (var k = 0; k < columns.Length; k++)
            {
                sum += values[k] * x[columns[k]];
            }

            y[i] = sum;
        }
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
                    result.Append(i, j, dense[i, j]);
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

/// <summary>Linha da matriz esparsa: (coluna, valor) na ordem de entrada, sem coluna repetida.</summary>
internal sealed class SparseRow : IReadOnlyCollection<KeyValuePair<int, double>>
{
    private int[] _columns = [];
    private double[] _values = [];

    public int Count { get; private set; }

    public SparseRow Clone() => new() { _columns = Columns.ToArray(), _values = Values.ToArray(), Count = Count };

    /// <summary>Separa espaço para a linha inteira de uma vez.</summary>
    public void Reserve(int capacity)
    {
        if (capacity > _columns.Length)
        {
            Array.Resize(ref _columns, capacity);
            Array.Resize(ref _values, capacity);
        }
    }

    public ReadOnlySpan<int> Columns => _columns.AsSpan(0, Count);

    public ReadOnlySpan<double> Values => _values.AsSpan(0, Count);

    public bool TryGetValue(int column, out double value)
    {
        var k = Columns.IndexOf(column);
        value = k < 0 ? 0.0 : _values[k];
        return k >= 0;
    }

    /// <summary>Troca o valor; o zero só fica guardado onde já havia coeficiente.</summary>
    public void Set(int column, double value)
    {
        var k = Columns.IndexOf(column);
        if (k >= 0)
        {
            _values[k] = value;
        }
        else if (value != 0.0)
        {
            Append(column, value);
        }
    }

    public void Add(int column, double value)
    {
        var k = Columns.IndexOf(column);
        if (k >= 0)
        {
            _values[k] += value;
        }
        else if (value != 0.0)
        {
            Append(column, value);
        }
    }

    public void Append(int column, double value)
    {
        if (Count == _columns.Length)
        {
            var capacity = Math.Max(12, 2 * Count);
            Array.Resize(ref _columns, capacity);
            Array.Resize(ref _values, capacity);
        }

        _columns[Count] = column;
        _values[Count++] = value;
    }

    public Enumerator GetEnumerator() => new(this);

    IEnumerator<KeyValuePair<int, double>> IEnumerable<KeyValuePair<int, double>>.GetEnumerator() => GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public struct Enumerator(SparseRow row) : IEnumerator<KeyValuePair<int, double>>
    {
        private int _index = -1;

        public readonly KeyValuePair<int, double> Current => new(row._columns[_index], row._values[_index]);

        readonly object IEnumerator.Current => Current;

        public bool MoveNext() => ++_index < row.Count;

        public void Reset() => _index = -1;

        public readonly void Dispose()
        {
        }
    }
}
