using System.Text.Json;
using Reacao.Codes;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;

namespace Reacao.Editor.Catalog;

/// <summary>Famílias da biblioteca de cargas, na ordem da tela.</summary>
public enum LoadFamily
{
    Use,
    Walls,
    Floors,
    Roofs,
    Ceilings,
    Fills,
    Materials,
    Stored,
    Pipes,
    Custom,
}

/// <summary>Item da biblioteca de cargas.</summary>
/// <param name="Value">Valor positivo, na unidade de <paramref name="Unit"/> (kN/m², kN/m³ ou kN/m).</param>
/// <param name="Variable">Ação variável (uso, armazenagem); falso = permanente.</param>
/// <param name="Reference">Tabela de origem, ou vazio na carga do usuário.</param>
public sealed record LoadItem(string Id, LoadFamily Family, string Group, string Name, double Value, string Unit, bool Variable,
    string? Note, string Reference)
{
    /// <summary>Parede, divisória e tubo vão em linha (vigas); o resto, por área.</summary>
    public bool LineByDefault => Family is LoadFamily.Walls or LoadFamily.Pipes || Unit == "kN/m";

    public bool Fits(bool line) => line ? Unit != "kN/m³" : Unit != "kN/m";

    /// <summary>A carga precisa de uma medida além da tabela: altura ou largura na viga, espessura ou altura no peso por volume.</summary>
    public bool NeedsFactor(bool line) => line ? Unit == "kN/m²" : Unit == "kN/m³";

    public LoadSource Source(double factor = 1) => new(Id, Family == LoadFamily.Use ? $"{Group}: {Name}" : Name, Value, Unit, factor);
}

/// <summary>Carga cadastrada pelo usuário (<c>cargas-usuario.json</c>, fora do projeto).</summary>
public sealed record UserLoad(string Id, string Group, string Name, double Value, string Unit, bool Variable);

/// <summary>Biblioteca de cargas: as tabelas da NBR 6120:2019 e as cargas do usuário, num formato só.</summary>
public static class LoadLibrary
{
    public static readonly IReadOnlyList<string> Units = ["kN/m²", "kN/m³", "kN/m"];

    private static readonly Lazy<IReadOnlyList<LoadItem>> Norm = new(() =>
    {
        var n = Nbr6120.Edition2019;
        string At(NormReference r) => $"NBR 6120:2019, {r.Table ?? r.Item}";
        static string Named(string name, string? variant) => variant is null ? name : $"{name}, {variant}";
        return
        [
            .. n.UseLoads.Select(u => new LoadItem("nbr6120:uso:" + u.Id, LoadFamily.Use, u.Group, u.Place, u.Distributed, "kN/m²", true, u.Note, At(u.Source))),
            .. n.Components.Select(c => new LoadItem("nbr6120:componente:" + c.Id, FamilyOf(c.Group), c.Group, Named(c.Component, c.Variant), c.Weight, c.Unit, false, c.Note, At(c.Source))),
            .. n.MaterialWeights.Select(m => new LoadItem("nbr6120:material:" + m.Id, LoadFamily.Materials, m.Group, m.Material, m.Weight, "kN/m³", false, null, At(m.Source))),
            .. n.StoredMaterials.Select(m => new LoadItem("nbr6120:armazenagem:" + m.Id, LoadFamily.Stored, m.Class, Named(m.Material, m.Subgroup), m.Weight, "kN/m³", true, null, At(m.Source))),
        ];
    });

    public static IReadOnlyList<LoadItem> Nbr => Norm.Value;

    public static LoadItem ToItem(UserLoad u) => new(u.Id, LoadFamily.Custom, u.Group, u.Name, u.Value, u.Unit, u.Variable, null, "");

    /// <summary>Problema do cadastro (chave de texto), ou nulo.</summary>
    public static string? Problem(UserLoad u) =>
        string.IsNullOrWhiteSpace(u.Name) ? "loadlib.custom.noName"
        : !(u.Value > 0 && double.IsFinite(u.Value)) ? "loadlib.custom.badValue"
        : !Units.Contains(u.Unit) ? "loadlib.custom.badUnit" : null;

    public static string ToJson(IReadOnlyList<UserLoad> loads) => JsonSerializer.Serialize(loads, Options);

    /// <exception cref="InvalidDataException">Arquivo ilegível ou com carga inválida.</exception>
    public static IReadOnlyList<UserLoad> FromJson(string json)
    {
        try
        {
            var list = JsonSerializer.Deserialize<List<UserLoad>>(json, Options) ?? [];
            return list.All(u => u is { Id: not null, Group: not null } && Problem(u) is null) ? list
                : throw new InvalidDataException("O arquivo de cargas do usuário tem uma carga sem nome, sem valor ou com unidade desconhecida.");
        }
        catch (JsonException e)
        {
            throw new InvalidDataException("O arquivo de cargas do usuário não é um JSON válido: " + e.Message, e);
        }
    }

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static LoadFamily FamilyOf(string group) => group switch
    {
        "Alvenaria estrutural" or "Alvenaria de vedação" or "Divisórias e caixilhos" => LoadFamily.Walls,
        "Telhas" or "Telhados" => LoadFamily.Roofs,
        "Forros, dutos e sprinkler" => LoadFamily.Ceilings,
        "Enchimentos" => LoadFamily.Fills,
        "Tubos de aço cheios d'água" => LoadFamily.Pipes,
        _ => LoadFamily.Floors,
    };
}
