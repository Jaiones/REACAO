using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Core.Model;

namespace Reacao.Editor.Catalog;

/// <summary>Família do catálogo de uma seção, para a troca de perfil (uma barra ou um grupo).</summary>
public static class ProfileFamilies
{
    /// <summary>
    /// Perfis da família do catálogo da seção, pela referência gravada ou pelo nome e área (como a fachada da verificação),
    /// e o eixo em que o perfil está posto (deitado quando a inércia em y local não é a do perfil em pé).
    /// </summary>
    public static (CatalogProfile Current, IReadOnlyList<CatalogProfile> Profiles, BendingAxis Axis)? Of(Section section)
    {
        foreach (var catalog in ProfileCatalogs.WithUser)
        {
            if (section.Profile is { } reference && reference.Catalog != catalog.Name)
                continue;
            if (!catalog.TryFind(section.Profile?.Designation ?? section.Name, out var p))
                continue;
            if (section.Profile is null && Math.Abs(p.Properties.Area - section.Area) > 0.01 * section.Area)
                continue;
            var lying = Math.Abs(p.ToCoreSection().InertiaY - section.InertiaY) > 1e-3 * section.InertiaY;
            return (p, catalog.Family(p.Family).Profiles, lying ? BendingAxis.Y : BendingAxis.X);
        }

        return null;
    }
}
