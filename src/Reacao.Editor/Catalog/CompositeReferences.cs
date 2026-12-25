using System.Reflection;
using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Core.Model;

namespace Reacao.Editor.Catalog;

/// <summary>
/// Ponte entre a seção composta do catálogo (<see cref="CompositeSection"/>) e as quatro partes gravadas na seção do
/// núcleo (<see cref="CatalogReference"/>, formato 11): montar a seção do núcleo e reabrir a composta a partir dela.
/// </summary>
public static class CompositeReferences
{
    private static readonly PropertyInfo[] DataProperties = typeof(CompositeData).GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.CanWrite).ToArray();

    /// <summary>Seção do núcleo da composta, com as quatro partes na referência ao catálogo (a simples sai como o perfil).</summary>
    public static Section ToSection(CompositeSection c)
    {
        if (c.Arrangement == CompositeArrangement.Single)
            return c.Profile.ToCoreSection();
        var catalog = ProfileCatalogs.All.FirstOrDefault(k => k.Profiles.Contains(c.Profile))?.Name ?? UserProfiles.CatalogName;
        return c.ToCoreSection() with
        {
            Profile = new CatalogReference(catalog, c.Profile.Designation)
            {
                Arrangement = c.Arrangement.ToString(),
                Connection = c.Connection.ToString(),
                Data = DataOf(c.Data),
                Second = c.Second?.Designation,
            },
        };
    }

    /// <summary>Dados diferentes de zero, pelo nome da propriedade (verdadeiro = 1).</summary>
    public static IReadOnlyDictionary<string, double>? DataOf(CompositeData data)
    {
        var d = new SortedDictionary<string, double>(StringComparer.Ordinal);
        foreach (var p in DataProperties)
        {
            var v = p.GetValue(data) switch { double x => x, bool b => b ? 1 : 0, _ => 0 };
            if (v != 0)
                d[p.Name] = v;
        }

        return d.Count == 0 ? null : d;
    }

    /// <summary>Dados da disposição a partir do que foi gravado (nomes desconhecidos ficam de fora).</summary>
    public static CompositeData DataFrom(IReadOnlyDictionary<string, double>? values)
    {
        var data = new CompositeData();
        foreach (var p in DataProperties)
        {
            if (values is not null && values.TryGetValue(p.Name, out var v))
                p.SetValue(data, p.PropertyType == typeof(bool) ? v != 0 : v);
        }

        return data;
    }

    /// <summary>Reabre a composta gravada; nulo se a seção não é composta ou o perfil-base (ou o segundo perfil) sumiu dos catálogos.</summary>
    public static CompositeSection? Build(CatalogReference? reference, UserProfileRegistry? registry = null)
    {
        if (reference is not { Arrangement: { } a, Connection: { } c }
            || !Enum.TryParse<CompositeArrangement>(a, out var arrangement) || !Enum.TryParse<CompositeConnection>(c, out var connection))
            return null;
        var profile = registry?.Find(reference.Designation) ?? ProfileCatalogs.FindAll(reference.Designation).FirstOrDefault();
        var second = reference.Second is { } d ? registry?.Find(d) ?? ProfileCatalogs.FindAll(d).FirstOrDefault() : null;
        if (profile is null || (reference.Second is not null && second is null))
            return null;
        try
        {
            return new CompositeSection(profile, arrangement, connection, DataFrom(reference.Data), second);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }
}
