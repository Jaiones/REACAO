using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    // Galpão gerado com mezanino antes do #1840: vigas e pilares do mezanino ("Mezanino · …") sem pano de piso, então sem
    // carga nenhuma além do próprio peso.
    private static Fix Correcao1840a => new(1840, 68, MezzanineWithoutFloor,
        "galpão gerado com mezanino: o mezanino não tinha carga de piso nem de uso; gere o galpão de novo (o piso passa a ter 1,0 kN/m² de peso e 5 kN/m² de uso, editáveis) ou lance as cargas do mezanino, e calcule e verifique de novo");

    private static IEnumerable<EntityRef> MezzanineWithoutFloor(StructuralModel m) =>
        m.LoadPanels.Any(p => p.Name == "Piso do mezanino") ? []
            : m.Members.Where(x => x.Criterion?.Name?.StartsWith("Mezanino · ", StringComparison.Ordinal) == true).Select(x => new EntityRef(EntityKind.Member, x.Id));
}
