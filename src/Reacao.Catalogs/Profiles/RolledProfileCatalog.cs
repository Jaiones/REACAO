using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Reacao.Catalogs.Profiles;

/// <summary>Catálogo de perfis laminados de um fabricante, lido de um arquivo de dados embutido.</summary>
public sealed partial class RolledProfileCatalog
{
    private static readonly Lazy<RolledProfileCatalog> GerdauCatalog =
        new(() => LoadEmbedded("Reacao.Catalogs.Data.gerdau-w-hp.json"));

    private readonly Dictionary<string, RolledIProfile> _byKey = new();

    private RolledProfileCatalog(CatalogFile file)
    {
        Name = file.Name;
        Source = file.Source;
        Standard = file.Standard;
        Profiles = file.Profiles;
        foreach (var p in Profiles)
        {
            if (!_byKey.TryAdd(Key(p.Designation), p))
                throw new InvalidDataException($"Designação repetida no catálogo: {p.Designation}.");
        }
    }

    /// <summary>Perfis estruturais Gerdau, séries W e HP (tabela de bitolas, revisão 11/2018).</summary>
    public static RolledProfileCatalog Gerdau => GerdauCatalog.Value;

    public string Name { get; }

    /// <summary>Documento de onde os valores foram transcritos.</summary>
    public string Source { get; }

    /// <summary>Normas de fabricação citadas pelo catálogo.</summary>
    public string Standard { get; }

    /// <summary>Perfis na ordem do catálogo.</summary>
    public IReadOnlyList<RolledIProfile> Profiles { get; }

    /// <summary>
    /// Procura pela designação, tolerando espaços, maiúsculas, ponto ou vírgula decimal e o
    /// sufixo "(H)". "W 310 x 38,7", "w310x38.7" e "W 310 X 38,7 (H)" acham o mesmo perfil.
    /// </summary>
    public bool TryFind(string designation, [NotNullWhen(true)] out RolledIProfile? profile) =>
        _byKey.TryGetValue(Key(designation), out profile);

    /// <summary>Como <see cref="TryFind"/>, mas lança <see cref="KeyNotFoundException"/> se não achar.</summary>
    public RolledIProfile Find(string designation) =>
        TryFind(designation, out var p)
            ? p
            : throw new KeyNotFoundException($"Perfil \"{designation}\" não encontrado no catálogo {Name}.");

    /// <summary>Perfis de uma série ("W" ou "HP").</summary>
    public IEnumerable<RolledIProfile> BySeries(string series) =>
        Profiles.Where(p => string.Equals(p.Series, series.Trim(), StringComparison.OrdinalIgnoreCase));

    private static string Key(string designation)
    {
        var m = DesignationPattern().Match(designation ?? "");
        if (!m.Success) return (designation ?? "").Trim().ToUpperInvariant();
        var mass = double.Parse(m.Groups[3].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
        return $"{m.Groups[1].Value.ToUpperInvariant()}{m.Groups[2].Value}X{mass.ToString("0.###", CultureInfo.InvariantCulture)}";
    }

    [GeneratedRegex(@"^\s*([A-Za-z]+)\s*(\d+)\s*[xX×]\s*(\d+(?:[.,]\d+)?)\s*(?:\(H\))?\s*\*?\s*$")]
    private static partial Regex DesignationPattern();

    private static RolledProfileCatalog LoadEmbedded(string resource)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"Recurso embutido não encontrado: {resource}.");
        var file = JsonSerializer.Deserialize<CatalogFile>(stream)
            ?? throw new InvalidDataException($"Arquivo de catálogo vazio: {resource}.");
        return new RolledProfileCatalog(file);
    }

    private sealed class CatalogFile
    {
        [JsonPropertyName("catalogo")] public required string Name { get; init; }
        [JsonPropertyName("fonte")] public required string Source { get; init; }
        [JsonPropertyName("norma")] public required string Standard { get; init; }
        [JsonPropertyName("perfis")] public required List<RolledIProfile> Profiles { get; init; }
    }
}
