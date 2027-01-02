using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1931b => new(1931, 74, m => m.Plates.Where(p => p.Kind == PlateKind.Slab && p.System is null or { Type: SlabType.Solid } && IsConcrete(p.Material) && p.Thickness < 0.19 - 1e-9
                && Results.SlabChecks.Overhangs(m, p).Any(o => Results.SlabChecks.SupportedEdges(m, p with { Outline = o }).Count > 1))
            .Select(p => new EntityRef(EntityKind.Plate, p.Id)),
        "lajes maciças estreitas em balanço com vigas também nas pontas curtas e menos de 19 cm: verifique de novo e refaça as barras e as folhas de laje (os esforços não levavam o γn da NBR 6118:2023, Tabela 13.2, de até 1,45)");
}
