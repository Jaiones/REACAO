using System.Runtime.CompilerServices;
using Reacao.Catalogs.Profiles;
using Reacao.Core.Model;
using Reacao.Editor.Document;

namespace Reacao.Editor.Catalog;

/// <summary>
/// Perfis do usuário de um documento para a verificação, o desenho e as ligações: os do arquivo (formato 37) e os do
/// cadastro do computador que o arquivo não traz. <see cref="ProfileCatalogs.User"/> passa a valer só no fluxo atual,
/// então dois documentos calculados ao mesmo tempo (servidor MCP, Comparar cálculos) não trocam perfis de mesmo nome.
/// Os catálogos embutidos continuam na frente na busca, como antes.
/// </summary>
public static class ProfileScope
{
    private static readonly ConditionalWeakTable<IReadOnlyList<ProfileDefinition>, Cached> Catalogs = new();

    private sealed record Cached(int ComputerVersion, ProfileCatalog? Catalog);

    /// <summary>Catálogo do usuário que vale para o documento; nulo sem perfis.</summary>
    public static ProfileCatalog? CatalogFor(ModelDocument document)
    {
        var computer = UserProfileRegistry.Shared;
        var version = computer.Version;
        if (Catalogs.TryGetValue(document.ProfileDefinitions, out var c) && c.ComputerVersion == version)
            return c.Catalog;
        var own = document.ProfileDefinitions.Select(UserProfiles.FromDefinition).ToList();
        var all = own.Concat(computer.Profiles.Where(p => own.All(f => !string.Equals(f.Designation, p.Designation, StringComparison.OrdinalIgnoreCase)))).ToList();
        var catalog = all.Count == 0 ? null : UserProfiles.ToCatalog(all);
        Catalogs.AddOrUpdate(document.ProfileDefinitions, new Cached(version, catalog));
        return catalog;
    }

    /// <summary>Perfis do documento até o descarte (cálculo, verificação, relatório).</summary>
    public static IDisposable For(ModelDocument document) => ProfileCatalogs.UseUser(CatalogFor(document));

    /// <summary>
    /// Perfis gravados no modelo (formato 37) até o descarte; nulo sem perfis. Para quem só tem o modelo do resultado: a aba
    /// de verificação e a de ligações deixavam as barras desses perfis "sem catálogo" (347 de 1.023 no galpão IBLab).
    /// </summary>
    public static IDisposable? For(StructuralModel model) =>
        model.ProfileDefinitions is not { Count: > 0 } own ? null : For(new ModelDocument { ProfileDefinitions = [.. own] });

    /// <summary>Perfis do documento até o fim do pedido atual, sem descarte (ferramentas do servidor MCP).</summary>
    public static void Enter(ModelDocument document) => ProfileCatalogs.EnterUser(CatalogFor(document));
}
