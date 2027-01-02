using Reacao.Core.Diagnostics;
using Reacao.Core.Model;
using Reacao.Editor.Results;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1835a => new(1835, 68, m => m.Plates.Where(p => p.Kind == PlateKind.Slab && IsConcrete(p.Material) && SlabChecks.HasReentrantCorner(p)).Select(p => new EntityRef(EntityKind.Plate, p.Id)),
        "lajes em L, T ou U: calcule e verifique de novo e refaça as barras (sem viga no prolongamento do canto de dentro, a armadura de cima saía até 40 % menor com malha de 1 m)");
}
