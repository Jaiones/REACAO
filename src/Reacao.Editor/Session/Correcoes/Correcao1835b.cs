using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1835b => new(1835, 68, m => m.Plates.Where(p => p.Kind == PlateKind.Slab && IsConcrete(p.Material) && p.Openings is { Count: > 0 }).Select(p => new EntityRef(EntityKind.Plate, p.Id)),
        "lajes com abertura perto de pilar sem viga: verifique a punção de novo (NBR 6118:2023, 19.5.2.6: a abertura não contava no pilar de borda e de canto, nem quando encostava no pilar)");
}
