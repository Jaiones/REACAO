using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Core.Model;
using Reacao.Editor.Document;

namespace Reacao.Editor.Catalog;

/// <summary>
/// Materiais oferecidos para as barras: os em uso, todos os aços do catálogo, os concretos usuais e as classes de
/// madeira da NBR 7190-1:2022 (com o G médio da norma) e as ligas de alumínio. Usado pela ferramenta de barra e pelo painel de propriedades.
/// </summary>
public static class MaterialChoices
{
    /// <summary>Concretos oferecidos (fck em MPa).</summary>
    private static readonly double[] Fcks = [20, 25, 30, 35, 40, 45, 50];

    public static IReadOnlyList<Material> For(ModelDocument document)
    {
        var list = document.MaterialsInUse.OrderBy(m => m.Name, StringComparer.Ordinal).ToList();
        void Add(Material m)
        {
            if (list.All(x => x.Name != m.Name))
                list.Add(m);
        }

        foreach (var g in new[] { SteelGrades.A572Grade50, SteelGrades.A36 }.Concat(SteelGrades.All))
            Add(g.ToCoreMaterial());
        foreach (var fck in Fcks)
            Add(Concrete.FromFck(fck).ToCoreMaterial());
        // O nome leva o tipo: a lista da tela é por nome, e o C30 moldado no local é outro material.
        foreach (var fck in Fcks.Where(f => f >= 30))
            if (list.All(m => (m.Kind, m.Name) != (MaterialKind.PrecastConcrete, $"C{fck}")))
                Add(Concrete.FromFck(fck).ToCoreMaterial(precast: true) with { Name = $"C{fck} pré-moldado" });
        foreach (var t in TimberClasses.All)
            Add(t.ToCoreMaterial(t.ShearModulus));
        foreach (var a in AluminumAlloys.All)
            Add(a.ToCoreMaterial());
        return list;
    }

    /// <summary>
    /// Material que combina com o perfil da seção, quando o atual não combina: a classe da madeira do perfil (ou a
    /// primeira madeira), o primeiro concreto, o primeiro aço ou a primeira liga de alumínio da lista. Nulo quando o atual já serve, quando a seção
    /// não vem do catálogo.
    /// </summary>
    public static Material? Matching(Section section, IReadOnlyList<Material> choices, Material? current)
    {
        CatalogProfile? profile = null;
        if (section.Profile is { } r)
            ProfileCatalogs.WithUser.FirstOrDefault(c => c.Name == r.Catalog)?.TryFind(r.Designation, out profile);
        // Seção de concreto paramétrica: sem catálogo, a designação traz as cotas.
        if (profile is null && !ConcreteSections.TryParse(section.Name, out profile) || profile is null)
            return null;
        var kind = profile.Material switch
        {
            ProfileMaterial.Steel => MaterialKind.Steel,
            ProfileMaterial.Timber => MaterialKind.Timber,
            ProfileMaterial.Aluminium => MaterialKind.Aluminum,
            ProfileMaterial.Concrete => MaterialKind.CastInPlaceConcrete,
            _ => (MaterialKind?)null,
        };
        if (kind is not { } k)
            return null;
        bool Fits(Material m) => k == MaterialKind.CastInPlaceConcrete
            ? m.Kind is MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete
            : m.Kind == k;
        if (k == MaterialKind.Timber && profile.TimberClass is { } tc)
            return current?.Name == tc.Name ? null : choices.FirstOrDefault(m => m.Name == tc.Name);
        return current is not null && Fits(current) ? null : choices.FirstOrDefault(Fits);
    }
}
