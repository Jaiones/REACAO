namespace Reacao.Catalogs.Profiles;

/// <summary>
/// Correspondência entre os perfis do catálogo e os tipos de família estrutural do Revit (v1.0, perfis nativos). Não usa
/// a API do Revit: quem chama é o RevitExchange do Reação, que lê os tipos do pacote e devolve ao add-in a família, o
/// nome do tipo e os parâmetros para duplicar o tipo que faltar. Cotas do Revit em metros; as do catálogo em mm.
/// </summary>
public static class RevitTypeMap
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
        var key = ProfileCatalog.Key(typeName);
        var all = ProfileCatalogs.All.SelectMany(c => c.Profiles);
        var byName = all.Where(p => ProfileCatalog.Key(p.Designation) == key || (p.Alias is { } a && ProfileCatalog.Key(a) == key)).ToList();
        if (dimensions is not { Count: > 0 })
            return byName.FirstOrDefault();
        return byName.FirstOrDefault(p => SameDimensions(p, dimensions))
            ?? (dimensions.Count >= 3 ? all.FirstOrDefault(p => SameDimensions(p, dimensions)) : null);
    }

    /// <summary>As cotas informadas (m) batem com as do perfil, dentro de <see cref="Tolerance"/>; uma cota que o perfil não tem não bate.</summary>
    public static bool SameDimensions(CatalogProfile profile, IReadOnlyDictionary<string, double> dimensions) =>
        dimensions.All(kv => profile.Dimensions.TryGetValue(kv.Key, out var mm) && Math.Abs(mm / 1000 - kv.Value) <= Tolerance);

    /// <summary>
    /// Nome do tipo e valores dos parâmetros (m) para criar o tipo do perfil numa família do Revit.
    /// <paramref name="parameterNames"/> diz, para a família do template, qual parâmetro recebe cada cota do catálogo
    /// (por exemplo "bf" → "Largura da mesa"); cota sem parâmetro fica de fora.
    /// </summary>
    public static (string TypeName, IReadOnlyDictionary<string, double> Parameters) TypeFor(CatalogProfile profile, IReadOnlyDictionary<string, string> parameterNames)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(parameterNames);
        var values = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var (dimension, parameter) in parameterNames)
        {
            if (profile.Dimensions.TryGetValue(dimension, out var mm))
                values[parameter] = mm / 1000;
        }
        return (profile.Designation, values);
    }
}
