using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1818 => new(1818, 68, m => m.Plates.Count < 2 ? [] : m.Plates.Where(p => p.Kind == PlateKind.Wall).Select(p => new EntityRef(EntityKind.Plate, p.Id)),
        "paredes que encontram laje ou outra parede: calcule e verifique de novo (a parede desenhada depois da laje e fora das linhas da malha ficava solta dela, sem aviso: numa laje de 10 × 6 m sobre três paredes, a do meio levava 0 de 600 kN)");
}
