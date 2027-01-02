using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    // Prédio de aço gerado com steel deck antes do #1831: viga mista do gerador ("Prédio · …") sem a laje lançada, então o peso
    // do concreto e da fôrma não entrava em caso nenhum.
    private static Fix Correcao1831 => new(1831, 68, GeneratedDeckWithoutSlab,
        "prédio de aço gerado com laje de steel deck: o peso da laje não entrava no cálculo; gere o prédio de novo (a laje passa a ser lançada) ou ponha o peso da laje nos panos de piso, e calcule e verifique de novo");

    private static IEnumerable<EntityRef> GeneratedDeckWithoutSlab(StructuralModel m) =>
        m.Plates.Any(p => p.System is { Type: SlabType.SteelDeck }) ? []
            : m.Members.Where(x => x.Criterion?.Name?.StartsWith("Prédio · ", StringComparison.Ordinal) == true
                && m.EffectiveDesignOptions(x).ContainsKey("composite.slab.thickness")).Select(x => new EntityRef(EntityKind.Member, x.Id));
}
