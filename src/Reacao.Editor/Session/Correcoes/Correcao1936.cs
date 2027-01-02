using Reacao.Codes.Concrete;
using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1936 => new(1936, 74, m => m.Plates.Where(p => p.Kind == PlateKind.Slab && p.System is null or { IsSolid: true } && IsConcrete(p.Material)
                && (m.LoadCases.Any(c => c.PlateLineLoads.Any(l => l.Plate == p.Id && l.Value != 0)) || ConcreteMemberDesigner.FlangeNodes(m, p).Any()))
            .Select(p => new EntityRef(EntityKind.Plate, p.Id)),
        "lajes maciças com parede ou força concentrada: verifique de novo e refaça as barras e as folhas de laje (perto do apoio, a cortante saía até 28 % menor e a ancoragem da barra de baixo só contava a carga uniforme)");
}
