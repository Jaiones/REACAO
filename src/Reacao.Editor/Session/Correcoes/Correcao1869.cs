using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1869 => new(1869, 72, m => m.Foundations.Where(f => f.Kind == FoundationKind.PileCap && m.DesignCriteria.Any(c => c.Options?.TryGetValue(Reacao.Codes.Concrete.ConcreteCriteriaKeys.PileStrutSpread, out var on) == true && on == "true")
            || m.Foundations.Any(g => g.LeverBeam is not null && g.LeverNode is { } inner && f.Columns.Any(c => c.Node == inner))).Select(f => new EntityRef(EntityKind.Node, f.Columns[0].Node)),
        "fundações de pilar interno de viga alavanca e blocos com a biela alargada até a armadura: verifique de novo (faltava metade do peso da viga no solo, e o alargamento da biela junto à estaca podia sair do bloco ou invadir o da estaca vizinha)");
}
