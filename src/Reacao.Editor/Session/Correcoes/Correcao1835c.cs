using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1835c => new(1835, 68, m => m.Plates.Where(p => p.System is { Type: SlabType.Ribbed or SlabType.Lattice or SlabType.PrecastJoist, IsOneWay: true }).Select(p => new EntityRef(EntityKind.Plate, p.Id)),
        "lajes nervuradas de uma direção, treliçadas e de vigota: verifique de novo e refaça as barras (a tração no plano da laje não entrava na armadura, na cortante nem na fissura das nervuras)");
}
