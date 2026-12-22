using Reacao.Catalogs.Profiles;
using Reacao.Core.Model;
using Reacao.Editor.Document;

namespace Reacao.Editor.Catalog;

/// <summary>Seções de aço ligadas ao catálogo ao abrir ou importar, e as que ficaram sem par (nomes distintos).</summary>
public sealed record CatalogLinkReport(IReadOnlyList<string> Linked, IReadOnlyList<string> Unmatched)
{
    public static readonly CatalogLinkReport None = new([], []);
}

/// <summary>
/// Liga ao catálogo as seções de aço do documento que não apontam para ele (<see cref="CatalogLink"/>): sem isso, arquivos
/// antigos e modelos importados não geram ligações nem trocam de perfil. Só barras de aço (ou de material sem tipo, dos arquivos antigos); concreto e madeira ficam.
/// </summary>
public static class CatalogLinks
{
    public static (ModelDocument Document, CatalogLinkReport Report) Link(ModelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var cache = new Dictionary<Section, Section?>();
        Section? Of(Section s) => cache.TryGetValue(s, out var v) ? v : cache[s] = CatalogLink.Linked(s);

        var members = document.Members;
        var linked = new SortedSet<string>(StringComparer.Ordinal);
        var unmatched = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var m in document.Members.Values.Where(m => m.Material.Kind is MaterialKind.Steel or MaterialKind.Unspecified))
        {
            var start = Of(m.Section);
            var end = m.SectionAtEnd is { } e ? Of(e) : null;
            foreach (var (before, after) in new[] { (m.Section, start), (m.SectionAtEnd, end) })
            {
                if (before is null || before.Profile is not null)
                    continue;
                (after is null ? unmatched : linked).Add(before.Name);
            }

            if (start is not null || end is not null)
                members = members.SetItem(m.Id, m.With(section: start, sectionProfile: end is null ? null : (end, m.SectionStations)));
        }

        return (document with { Members = members }, new CatalogLinkReport(linked.ToList(), unmatched.ToList()));
    }
}
