using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1893b => new(1893, 71, WideBeamsUnderFineMesh,
        "vigas largas com a borda da laje na face: calcule e verifique de novo a laje, as vigas e os pilares (com malha menor que a largura da viga, a borda ficava solta dela, sem aviso)");

    // Vigas mais largas que a malha de uma laje na mesma cota.
    private static IEnumerable<EntityRef> WideBeamsUnderFineMesh(StructuralModel m) => m.Members.Where(x => x.Behavior == MemberBehavior.Frame && !Upright(x) && x.Section.Bounds is { } box
        && m.Plates.Any(p => p.Kind == PlateKind.Slab && p.MeshSize < box.YMax - box.YMin && Math.Abs(p.Outline[0].Z - x.StartPoint.Z) < 0.01)).Select(x => new EntityRef(EntityKind.Member, x.Id));
}
