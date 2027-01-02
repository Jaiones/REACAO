using Reacao.Catalogs.Profiles;
using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1883a => new(1883, 71,
        m => m.Members.Where(x => x.Section.Profile?.Arrangement is nameof(CompositeArrangement.FlangePlates) or nameof(CompositeArrangement.SidePlates) or nameof(CompositeArrangement.CapChannel))
            .Select(x => new EntityRef(EntityKind.Member, x.Id)),
        "barras de aço compostas com chapas ou com U na mesa: verifique de novo (a solda contínua que junta as peças não era verificada)");
}
