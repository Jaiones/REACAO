using Reacao.Codes.Concrete;
using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1900 => new(1900, 72, m => m.Plates.Where(p => p.System is { Type: SlabType.Ribbed }
                && (ConcreteMemberDesigner.FlangeNodes(m, p).Any() || (m.LoadCases.Any(c => c.PlateLineLoads.Any(l => l.Plate == p.Id)) && ConcreteMemberDesigner.RibbedFlange(m, p) is not null)))
            .Select(p => new EntityRef(EntityKind.Plate, p.Id)),
        "lajes nervuradas com parede ou força concentrada na mesa: verifique de novo e refaça as barras (a mesa não era calculada com essas cargas, e a malha dela pode aumentar)");
}
