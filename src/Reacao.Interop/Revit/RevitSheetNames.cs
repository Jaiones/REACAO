using System.Globalization;

namespace Reacao.Interop.Revit;

/// <summary>Nome das peças de uma folha, curto para caber numa linha do carimbo.</summary>
public static class RevitSheetNames
{
    /// <summary>"P1 a P8" em nomes seguidos; senão até três nomes, ou dois e quantos faltam.</summary>
    public static string Of(IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        var parts = names.Select(n => (Letters: n.TrimEnd([.. "0123456789"]), Digits: n[n.TrimEnd([.. "0123456789"]).Length..])).ToList();
        var numbers = parts.Where(p => p.Digits.Length is > 0 and < 9 && p.Letters == parts[0].Letters).Select(p => int.Parse(p.Digits, CultureInfo.InvariantCulture)).Order().ToList();
        if (names.Count > 2 && numbers.Count == names.Count && numbers.Zip(numbers.Skip(1), (a, b) => b - a).All(step => step == 1))
            return $"{parts[0].Letters}{numbers[0]} a {parts[0].Letters}{numbers[^1]}";
        return names.Count > 3 ? $"{names[0]}, {names[1]} e mais {names.Count - 2}" : string.Join(", ", names);
    }
}
