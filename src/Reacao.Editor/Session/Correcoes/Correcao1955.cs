using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1955 => new(1955, 74, m => m.Plates.Where(p => p.Kind == PlateKind.Slab && p.System is null or { IsSolid: true } && IsConcrete(p.Material))
            .Select(p => new EntityRef(EntityKind.Plate, p.Id)),
        "lajes maciças e pré-lajes com barras acima de φ10: verifique de novo e refaça as barras e as folhas de laje (a área era a da altura útil de φ10, e a barra mais grossa fica mais para dentro: até uns 6 % de aço a menos)");
}
