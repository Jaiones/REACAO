using Reacao.Catalogs.Profiles;
using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1891c => new(1891, 71, m => m.Members.Where(x => x.Section.Profile?.Connection is nameof(CompositeConnection.Welded)).Select(x => new EntityRef(EntityKind.Member, x.Id)),
        "barras de aço compostas soldadas com torção: verifique de novo (no caixão a tensão da torção saía menor que a real, e nas abertas faltava o empenamento)");
}
