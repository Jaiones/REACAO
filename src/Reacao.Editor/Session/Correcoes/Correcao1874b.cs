using Reacao.Core.Diagnostics;
using Reacao.Core.Model;
using Reacao.Codes.Concrete;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1874b => new(1874, 71, m => m.Plates.Where(p => p.System is { Type: SlabType.Ribbed or SlabType.Lattice or SlabType.PrecastJoist } && ConcreteMemberDesigner.FlangeNodes(m, p).Any())
            .Select(p => new EntityRef(EntityKind.Plate, p.Id)),
        "lajes nervuradas ou de vigota com força concentrada na mesa: confira a mesa à mão (ela não é verificada sob a força, e não havia aviso)");
}
