using Reacao.Codes.Concrete;
using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1942 => new(1942, 74, m => m.Plates.Where(p => p.Kind == PlateKind.Slab && p.System is null or { IsSolid: true } or { Type: SlabType.Ribbed, TwoWay: true } && IsConcrete(p.Material)
                && (m.LoadCases.Any(c => c.PlateLineLoads.Any(l => l.Plate == p.Id && l.Value != 0)) || ConcreteMemberDesigner.FlangeNodes(m, p).Any()))
            .Select(p => new EntityRef(EntityKind.Plate, p.Id)),
        "lajes maciças e nervuradas em duas direções com parede ou força concentrada: verifique de novo e refaça as barras e as folhas de laje (com a parede a menos de uma casca da viga a cortante saía até 25 % menor, e a ancoragem das barras de baixo da nervurada só contava a carga uniforme)");
}
