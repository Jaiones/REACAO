using Reacao.Core.Model;

namespace Reacao.Catalogs.Profiles;

/// <summary>
/// Liga ao catálogo as seções que não apontam para ele (arquivos antigos, exemplos, IFC, DXF, CSV e Revit): acha o perfil
/// pelo nome, aceitando as variações de escrita de <see cref="RevitTypeMap"/>, e só liga se a área e a maior inércia
/// conferem. A seção guarda as propriedades que tinha; ganha a referência do catálogo (e a disposição, se faltava), que
/// as ligações, a verificação e a troca de perfil usam.
/// </summary>
public static class CatalogLink
{
    /// <summary>Diferença relativa aceita na área (a das tabelas arredonda a terceira casa).</summary>
    public const double AreaTolerance = 0.01;

    /// <summary>Diferença relativa aceita na maior inércia (raios de concordância diferentes entre tabelas).</summary>
    public const double InertiaTolerance = 0.03;

    /// <summary>
    /// A seção com a referência do perfil de catálogo de mesmo nome e mesmas propriedades; nula quando ela já aponta para
    /// o catálogo, quando nenhum perfil tem esse nome ou quando as propriedades não conferem.
    /// </summary>
    public static Section? Linked(Section section)
    {
        ArgumentNullException.ThrowIfNull(section);
        if (section.Profile is not null || section.Area <= 0)
            return null;
        var candidates = ProfileCatalogs.FindAll(section.Name).Append(RevitTypeMap.Find(section.Name)).OfType<CatalogProfile>();
        foreach (var profile in candidates)
        {
            if (profile.ToCoreSection() is not { Profile: { } reference } standing)
                continue; // concreto paramétrico e perfis fora dos catálogos
            if (Math.Abs(standing.Area - section.Area) > AreaTolerance * standing.Area)
                continue;
            var major = Math.Max(section.InertiaY, section.InertiaZ);
            if (Math.Abs(standing.InertiaY - major) > InertiaTolerance * standing.InertiaY)
                continue;
            var axis = section.AxisOnLocalY ?? (section.InertiaY >= section.InertiaZ ? SectionAxis.X : SectionAxis.Y);
            return section with { Profile = reference, AxisOnLocalY = axis };
        }

        return null;
    }
}
