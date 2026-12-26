namespace Reacao.Editor.Assistant;

/// <summary>Palavra conhecida mais parecida com a que veio (erro de digitação, acento, maiúscula, "_" ou espaço).</summary>
public static class ProposalNames
{
    /// <summary>Sem acento, maiúscula, "_", espaço nem "-": "Envoltória" e "envoltoria" ficam iguais.</summary>
    public static string Plain(string s) => new string(s.Normalize(System.Text.NormalizationForm.FormD)
        .Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark && c is not ('_' or ' ' or '-'))
        .ToArray()).ToLowerInvariant();

    /// <summary>
    /// A palavra de <paramref name="known"/> mais perto de <paramref name="name"/>, ou nula: sem acento, maiúscula, "_",
    /// espaço e "-", até min(3, max(1, tamanho/4)) letras trocadas (duas letras invertidas contam como uma).
    /// </summary>
    public static string? Nearest(string name, IEnumerable<string> known)
    {
        var plain = Plain(name);
        return known.Select(k => (k, d: Distance(plain, Plain(k)))).Where(x => x.d <= Math.Min(3, Math.Max(1, plain.Length / 4)))
            .OrderBy(x => x.d).Select(x => x.k).FirstOrDefault();
    }

    private static int Distance(string a, string b)
    {
        var d = new int[b.Length + 1];
        var previous = new int[b.Length + 1];
        var before = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) d[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            (previous, before) = (before, previous);
            Array.Copy(d, before, d.Length);
            var diagonal = d[0];
            d[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var up = d[j];
                d[j] = Math.Min(Math.Min(d[j] + 1, d[j - 1] + 1), diagonal + (a[i - 1] == b[j - 1] ? 0 : 1));
                // duas letras trocadas de lugar ("valro") contam como um erro só
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                    d[j] = Math.Min(d[j], previous[j - 2] + 1);
                diagonal = up;
            }
        }

        return d[b.Length];
    }

    /// <summary>
    /// Os <paramref name="count"/> nomes de <paramref name="known"/> mais perto de <paramref name="name"/>, sem limite de
    /// distância, para listar ao lado de uma recusa ("W 999 x 1": os W perto dele).
    /// </summary>
    public static IReadOnlyList<string> Closest(string name, IEnumerable<string> known, int count)
    {
        var plain = Plain(name);
        return [.. known.Distinct().Select(k => (k, d: Distance(plain, Plain(k)))).OrderBy(x => x.d).ThenBy(x => x.k.Length).Take(count).Select(x => x.k)];
    }

    /// <summary>
    /// Acrescenta "Você quis dizer" às recusas no formato <c>"valor" desconhecido: use a, b ou c.</c>, que é como as
    /// operações recusam um nome fora da lista.
    /// </summary>
    internal static string WithGuess(string message)
    {
        var m = System.Text.RegularExpressions.Regex.Match(message, "\"(?<v>[^\"]+)\" desconhecid[oa][^:]*?[:.] [Uu]se:? (?<l>[^.]+)\\.");
        if (!m.Success || message.Contains("Você quis dizer", StringComparison.Ordinal))
            return message;
        var options = System.Text.RegularExpressions.Regex.Split(m.Groups["l"].Value, ", | ou ").Select(o => o.Trim()).Where(o => o.Length > 0);
        return Nearest(m.Groups["v"].Value, options) is { } g ? message.TrimEnd() + $" Você quis dizer \"{g}\"?" : message;
    }
}
