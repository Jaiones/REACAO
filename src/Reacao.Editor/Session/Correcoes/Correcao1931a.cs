using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1931a => new(1931, 74, m => m.Plates.Where(p => p.Kind == PlateKind.Slab && p.Tendons is { Count: > 0 } && IsConcrete(p.Material))
            .Select(p => new EntityRef(EntityKind.Plate, p.Id)),
        "lajes protendidas: verifique de novo e refaça as barras e as folhas de laje (a força cortante sem estribos, NBR 6118:2023, 19.4.1, e a espessura mínima não eram verificadas, o momento na face do apoio saía baixo e o balanço com menos de 19 cm não levava o γn)");
}
