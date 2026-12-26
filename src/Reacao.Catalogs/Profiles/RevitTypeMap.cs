using System.Globalization;
using System.Text.RegularExpressions;

namespace Reacao.Catalogs.Profiles;

/// <summary>
/// Correspondência entre os perfis do catálogo e os tipos de família estrutural do Revit (v1.0, perfis nativos). Não usa
/// a API do Revit: quem chama é o RevitExchange do Reação, que lê os tipos do pacote e devolve ao add-in a família, o
/// nome do tipo e os parâmetros para duplicar o tipo que faltar. Cotas do Revit em metros; as do catálogo em mm.
/// </summary>
public static partial class RevitTypeMap
{
    /// <summary>Diferença de cota que ainda é o mesmo perfil (m): meio milímetro, o arredondamento das tabelas.</summary>
    public const double Tolerance = 0.0005;

    /// <summary>
    /// Perfil do catálogo para um tipo do Revit. Procura pelo nome do tipo (variações de escrita: espaços, "x" ou "×",
    /// vírgula ou ponto, zeros à direita) e pela designação em polegadas da série (W6X8.5). Com
    /// <paramref name="dimensions"/> (cota do catálogo, como "d" ou "bf" → valor em m), confere as cotas e, se o nome não
    /// achar nada e houver ao menos três cotas (o bastante para separar as bitolas), procura o perfil de cotas iguais.
    /// Nulo quando nenhum perfil bate.
    /// </summary>
    public static CatalogProfile? Find(string typeName, IReadOnlyDictionary<string, double>? dimensions = null)
    {
        ArgumentNullException.ThrowIfNull(typeName);
        var byName = ByName(typeName);
        if (dimensions is not { Count: > 0 })
            return byName.FirstOrDefault();
        return byName.FirstOrDefault(p => SameDimensions(p, dimensions))
            ?? (dimensions.Count >= 3 ? All.Value.FirstOrDefault(p => SameDimensions(p, dimensions)) : null);
    }

    /// <summary>
    /// Disposição que o nome do tipo indica nas famílias do template do João: "▢" é o caixão de dois perfis e "└ ┘" a
    /// dupla cantoneira. O perfil de cada peça é o que <see cref="Find"/> devolve.
    /// </summary>
    public static CompositeArrangement Arrangement(string typeName) =>
        typeName.Contains('▢') ? CompositeArrangement.DoubleBox
        : typeName.Contains('└') ? CompositeArrangement.DoubleTee
        : CompositeArrangement.Single;

    /// <summary>
    /// Parâmetros das famílias de perfil do template estrutural do João (projeto do Supermercado Dubairro), por família:
    /// cota do catálogo → parâmetro do tipo, para <see cref="TypeFor"/>. "re" é o raio externo da dobra (ri + t). As
    /// famílias W, UC, metalon e barra redonda não têm cota editável e ficam de fora; no caixão de C a altura D do
    /// template não é a do perfil e também fica de fora.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> TemplateFamilies =
        new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal)
        {
            ["Perfil Tipo U - Simples"] = Map(("bw", "D"), ("bf", "B"), ("t", "t"), ("ri", "r"), ("re", "R")),
            ["Perfil Tipo U- Duplo Caixão"] = Map(("bw", "D"), ("bf", "B"), ("t", "t"), ("ri", "r"), ("re", "R")),
            ["Perfil Tipo C - Simples"] = Map(("bw", "D"), ("bf", "B"), ("D", "d"), ("t", "t"), ("ri", "r"), ("re", "R")),
            ["Perfil Tipo C - Duplo Caixão"] = Map(("bf", "B"), ("D", "d"), ("t", "t"), ("ri", "r"), ("re", "R")),
            ["Perfil Tipo Z - Simples"] = Map(("bw", "H"), ("bf", "B"), ("D", "d"), ("t", "t"), ("ri", "r"), ("re", "R")),
            ["Cantoneira - Simples"] = Map(("b", "b"), ("b", "d"), ("t", "t")),
            ["Cantoneira - Dupla"] = Map(("b", "b"), ("b", "d"), ("t", "t")),
            ["CFT - Redondo - Coluna"] = Map(("D", "OD"), ("t", "t")),
        };

    private static Dictionary<string, string> Map(params (string Dimension, string Parameter)[] pairs)
    {
        // Uma cota pode alimentar dois parâmetros (as abas b e d da cantoneira), então a chave é o parâmetro.
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (dimension, parameter) in pairs)
            map[parameter] = dimension;
        return map;
    }

    private static readonly Lazy<CatalogProfile[]> All = new(() => ProfileCatalogs.All.SelectMany(c => c.Profiles).ToArray());

    // Índice pela chave do nome (designação e designação em polegadas): a busca linear levava ~50 ms por tipo.
    private static readonly Lazy<ILookup<string, CatalogProfile>> Index = new(() =>
        All.Value.SelectMany(p => (p.Alias is { } a ? new[] { p.Designation, a } : [p.Designation]).Select(n => (Key: ProfileCatalog.Key(n), p)))
            .ToLookup(x => x.Key, x => x.p));

    private static IEnumerable<CatalogProfile> ByName(string typeName)
    {
        var name = BaseName(typeName);
        if ((name.Contains('"') || name.Contains('/')) && Inches().Match(name) is { Success: true } inch)
            return InchAngle(inch);
        // Dobrados do template: C = U enrijecido, H = tubo retangular (metalon).
        name = LippedOrTube().Replace(name, m => (m.Groups[1].Value.ToUpperInvariant() == "C" ? "UE " : "Tubo ") + m.Groups[2].Value);
        var found = Index.Value[ProfileCatalog.Key(name)];
        return found.Any() ? found : Index.Value[ProfileCatalog.Key(typeName)];
    }

    // Cantoneira em polegadas ("L 1 x 3/16", "1.1/2 x 1/8"): acha pela aba e pela espessura, porque as tabelas
    // arredondam as frações de modos diferentes (3,17 ou 3,18 para 1/8").
    private static IEnumerable<CatalogProfile> InchAngle(Match m)
    {
        var b = Inch(m.Groups["b"].Value) / 1000;
        var t = Inch(m.Groups["t"].Value) / 1000;
        return All.Value.Where(p => p.Shape == ProfileShape.Angle && p.Designation.StartsWith('L')
            && p.Dimensions.TryGetValue("b", out var pb) && Math.Abs(pb / 1000 - b) <= Tolerance
            && p.Dimensions.TryGetValue("t", out var pt) && Math.Abs(pt / 1000 - t) <= Tolerance)
            .OrderBy(p => Math.Abs(p.Dimensions["t"] / 1000 - t) + Math.Abs(p.Dimensions["b"] / 1000 - b));
    }

    /// <summary>Nome do perfil de cada peça, sem o símbolo da disposição nem o "mm"; o caixão sem letra é de U simples ("▢127x50x3.00" → "U127x50x3.00").</summary>
    public static string BaseName(string typeName)
    {
        var name = TrailingMm().Replace(typeName.Replace("▢", "").Replace("└", "").Replace("┘", "").Trim(), "");
        return typeName.Contains('▢') && name.Length > 0 && char.IsDigit(name[0]) ? "U" + name : name;
    }

    /// <summary>Polegadas em mm: "2", "3/16", "1.1/2" ou "1 1/2" (inteiro e fração).</summary>
    public static double Inch(string text)
    {
        var parts = text.Trim().Split(['.', ' ', '-'], StringSplitOptions.RemoveEmptyEntries);
        var total = 0.0;
        foreach (var part in parts)
        {
            var f = part.Split('/');
            total += f.Length == 2
                ? double.Parse(f[0], CultureInfo.InvariantCulture) / double.Parse(f[1], CultureInfo.InvariantCulture)
                : double.Parse(f[0], CultureInfo.InvariantCulture);
        }
        return total * 25.4;
    }

    [GeneratedRegex(@"\s*mm\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex TrailingMm();

    [GeneratedRegex(@"^L?\s*(?<b>\d+(?:[.\s-]\d+/\d+)?)\s*x\s*(?<t>\d+/\d+|\d+(?:[.\s-]\d+/\d+)?)\s*""?$", RegexOptions.IgnoreCase)]
    private static partial Regex Inches();

    [GeneratedRegex(@"^([CH])\s*(\d.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex LippedOrTube();

    /// <summary>As cotas informadas (m) batem com as do perfil, dentro de <see cref="Tolerance"/>; uma cota que o perfil não tem não bate.</summary>
    public static bool SameDimensions(CatalogProfile profile, IReadOnlyDictionary<string, double> dimensions) =>
        dimensions.All(kv => profile.Dimensions.TryGetValue(kv.Key, out var mm) && Math.Abs(mm / 1000 - kv.Value) <= Tolerance);

    /// <summary>
    /// Nome do tipo e valores dos parâmetros (m) para criar o tipo do perfil numa família do Revit.
    /// <paramref name="parameterNames"/> diz, para a família do template, de que cota do catálogo sai cada parâmetro
    /// (por exemplo "Largura da mesa" → "bf"; veja <see cref="TemplateFamilies"/>); cota que o perfil não tem fica de fora.
    /// </summary>
    public static (string TypeName, IReadOnlyDictionary<string, double> Parameters) TypeFor(CatalogProfile profile, IReadOnlyDictionary<string, string> parameterNames)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(parameterNames);
        var values = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var (parameter, dimension) in parameterNames)
        {
            if (Dimension(profile, dimension) is { } mm)
                values[parameter] = mm / 1000;
        }
        return (profile.Designation, values);
    }

    private static double? Dimension(CatalogProfile profile, string dimension) =>
        profile.Dimensions.TryGetValue(dimension, out var mm) ? mm
        : dimension == "re" && profile.Dimensions.TryGetValue("ri", out var ri) && profile.Dimensions.TryGetValue("t", out var t) ? ri + t
        : dimension == "b" && profile.Dimensions.TryGetValue("a", out var a) ? a
        : null;
}
