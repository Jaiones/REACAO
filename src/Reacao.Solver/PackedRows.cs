using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Reacao.Solver;

/// <summary>
/// Dicionário só de leitura guardado como chaves ordenadas e um vetor único de números (largura fixa por chave): as
/// combinações guardadas pelo resultado custavam um objeto e um vetor por barra. Lê de volta os mesmos números, bit a
/// bit; cada leitura monta o valor de novo.
/// </summary>
internal sealed class PackedRows<T> : IReadOnlyDictionary<int, T>
{
    private readonly int[] _keys;
    private readonly double[] _values;
    private readonly int _width;
    private readonly Func<int, ReadOnlyMemory<double>, T> _read;

    public PackedRows(IReadOnlyDictionary<int, T> source, int width, Action<T, Span<double>> write, Func<int, ReadOnlyMemory<double>, T> read)
    {
        _width = width;
        _read = read;
        _keys = source.Keys.Order().ToArray();
        _values = new double[_keys.Length * width];
        for (var i = 0; i < _keys.Length; i++)
            write(source[_keys[i]], _values.AsSpan(i * width, width));
    }

    /// <summary>Linhas já no vetor, na ordem crescente das chaves.</summary>
    public PackedRows(int[] sortedKeys, double[] values, int width, Func<int, ReadOnlyMemory<double>, T> read) =>
        (_keys, _values, _width, _read) = (sortedKeys, values, width, read);

    public T this[int key] => TryGetValue(key, out var value) ? value : throw new KeyNotFoundException($"Chave {key} não encontrada.");

    public IEnumerable<int> Keys => _keys;

    public IEnumerable<T> Values => _keys.Select(k => this[k]);

    public int Count => _keys.Length;

    public bool ContainsKey(int key) => Array.BinarySearch(_keys, key) >= 0;

    public bool TryGetValue(int key, [MaybeNullWhen(false)] out T value)
    {
        var i = Array.BinarySearch(_keys, key);
        if (i < 0)
        {
            value = default;
            return false;
        }

        value = _read(key, _values.AsMemory(i * _width, _width));
        return true;
    }

    /// <summary>Os números guardados da chave, sem montar o valor (leitura quente).</summary>
    public bool TryGetSpan(int key, out ReadOnlySpan<double> values)
    {
        var i = Array.BinarySearch(_keys, key);
        values = i < 0 ? default : _values.AsSpan(i * _width, _width);
        return i >= 0;
    }

    public IEnumerator<KeyValuePair<int, T>> GetEnumerator() => _keys.Select(k => new KeyValuePair<int, T>(k, this[k])).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>
/// Dicionário só de leitura cujo valor é calculado a cada leitura (nada fica guardado). O conjunto das chaves é um só por
/// vetor de chaves: as combinações de 2ª ordem passam o mesmo vetor, e um conjunto por combinação somava centenas de MB.
/// </summary>
internal sealed class ComputedRows<T>(int[] keys, Func<int, T> read) : IReadOnlyDictionary<int, T>
{
    private static readonly ConditionalWeakTable<int[], HashSet<int>> Sets = new();

    private readonly HashSet<int> _keys = Sets.GetValue(keys, k => [.. k]);

    public T this[int key] => TryGetValue(key, out var value) ? value : throw new KeyNotFoundException($"Chave {key} não encontrada.");

    public IEnumerable<int> Keys => keys;

    public IEnumerable<T> Values => keys.Select(read);

    public int Count => keys.Length;

    public bool ContainsKey(int key) => _keys.Contains(key);

    public bool TryGetValue(int key, [MaybeNullWhen(false)] out T value)
    {
        var found = _keys.Contains(key);
        value = found ? read(key) : default;
        return found;
    }

    public IEnumerator<KeyValuePair<int, T>> GetEnumerator() => keys.Select(k => new KeyValuePair<int, T>(k, read(k))).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

internal static class PackedRows
{
    private static MemberEndForces ReadEnds(int id, ReadOnlyMemory<double> m)
    {
        var s = m.Span;
        return new MemberEndForces(id, s[0], s[1], s[2], s[3], s[4], s[5], s[6], s[7], s[8], s[9], s[10], s[11]);
    }

    private static (double Axial, double[] Ends) ReadSecond(int id, ReadOnlyMemory<double> m) => (m.Span[0], m[1..].ToArray());

    public static IReadOnlyDictionary<int, MemberEndForces> EndForces(int[] sortedIds, double[] values) => new PackedRows<MemberEndForces>(sortedIds, values, 12, ReadEnds);

    public static IReadOnlyDictionary<int, (double Axial, double[] Ends)> SecondOrder(int[] sortedIds, double[] values) =>
        new PackedRows<(double Axial, double[] Ends)>(sortedIds, values, 13, ReadSecond);

    public static IReadOnlyDictionary<int, double[]> Arrays(IReadOnlyDictionary<int, double[]> source, int width) =>
        source is PackedRows<double[]> or ComputedRows<double[]> || source.Values.Any(v => v.Length != width) ? source
            : new PackedRows<double[]>(source, width, (v, s) => v.CopyTo(s), (_, m) => m.ToArray());

    public static IReadOnlyDictionary<int, (double Axial, double[] Ends)>? SecondOrder(IReadOnlyDictionary<int, (double Axial, double[] Ends)>? source) =>
        source is null or PackedRows<(double, double[])> || source.Values.Any(v => v.Ends.Length != 12) ? source
            : new PackedRows<(double Axial, double[] Ends)>(source, 13, (v, s) => { s[0] = v.Axial; v.Ends.CopyTo(s[1..]); }, ReadSecond);

    public static IReadOnlyDictionary<int, MemberEndForces> EndForces(IReadOnlyDictionary<int, MemberEndForces> source) =>
        source is PackedRows<MemberEndForces> || source.Any(kv => kv.Value.MemberId != kv.Key) ? source
            : new PackedRows<MemberEndForces>(source, 12, (e, s) =>
            {
                s[0] = e.FxI; s[1] = e.FyI; s[2] = e.FzI; s[3] = e.MxI; s[4] = e.MyI; s[5] = e.MzI;
                s[6] = e.FxJ; s[7] = e.FyJ; s[8] = e.FzJ; s[9] = e.MxJ; s[10] = e.MyJ; s[11] = e.MzJ;
            }, ReadEnds);
}
