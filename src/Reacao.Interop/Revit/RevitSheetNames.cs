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

    /// <summary>Letras do título grande que cabem numa linha: a partir daí o Revit quebra o texto em cima do próprio traço.</summary>
    private const int Line = 62;

    /// <summary>
    /// Título do desenho de peças iguais: "V1 = V3". O que não cabe numa linha junta os pavimentos, "P2 e P15 (5º a 7º pavimento)", ou a mesma
    /// viga de cada um, "V103, V203, …, V803".
    /// </summary>
    public static string Title(IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        var full = string.Join(" = ", names);
        if (full.Length <= Line)
            return full;
        var parts = names.Select(n => n.Split(' ', 2)).ToList();
        if (parts.TrueForAll(p => p.Length == 2))
        {
            return string.Join(" = ", parts.GroupBy(p => p[0], p => p[1]).GroupBy(g => Floors([.. g]), g => g.Key)
                .Select(g => $"{And([.. g])} ({g.Key})"));
        }

        // V103 e V203 são a mesma viga em dois pavimentos: muda só a centena.
        return names.All(n => n.Length > 3 && n[^3..].All(char.IsAsciiDigit)) ? string.Join(" = ", names.GroupBy(n => n[^2..]).Select(g => Series([.. g]))) : full;

        static string Series(List<string> same) => same.Count > 3 && Follow(same.ConvertAll(n => n[..^2])) ? $"{same[0]}, {same[1]}, …, {same[^1]}" : string.Join(", ", same);
        static string And(List<string> list) => list.Count == 1 ? list[0] : $"{string.Join(", ", list.SkipLast(1))} e {list[^1]}";

        // "5º pavimento", "6º pavimento" e "7º pavimento" viram "5º a 7º pavimento".
        static string Floors(List<string> levels)
        {
            var words = levels.ConvertAll(l => l.Split(' ', 2));
            if (levels.Count == 1 || !words.TrueForAll(w => w.Length == 2 && w[1] == words[0][1]))
                return And(levels);
            var heads = words.ConvertAll(w => w[0]);
            return $"{(heads.Count > 2 && Follow(heads) ? $"{heads[0]} a {heads[^1]}" : And(heads))} {words[0][1]}";
        }

        static bool Follow(List<string> list)
        {
            var numbers = list.ConvertAll(t => int.TryParse(string.Concat(t.Where(char.IsAsciiDigit)), CultureInfo.InvariantCulture, out var n) ? n : -1);
            return numbers[0] >= 0 && numbers.Zip(numbers.Skip(1), (a, b) => b - a).All(step => step == 1);
        }
    }
}
