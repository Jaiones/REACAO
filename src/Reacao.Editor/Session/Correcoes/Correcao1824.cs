using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1824 => new(1824, 68, RaisedWindPanels, "paredes de vento acima da cobertura (caixa d'água, casa de máquinas, platibanda em panos curtos): gere o vento de novo e verifique (o volume elevado ficava sem força ou com ela contra o vento, NBR 6123:2023, Tabela 6; a platibanda em panos mais estreitos que altos ficava sem vento)");

    // Panos de vento verticais que começam na cota da cobertura ou acima dela (a regra do gerador para platibanda e lanternim).
    private static IEnumerable<EntityRef> RaisedWindPanels(StructuralModel m)
    {
        if (m.Wind is null) return [];
        var chosen = m.LoadPanels.Where(p => m.Wind.Panels?.Contains(p.Id) != false && p.Outline.Count >= 3).ToList();
        var roofs = chosen.Where(p => Math.Abs(PlaneGeometry.Normal(p.Outline).Z) >= 0.05).ToList();
        if (roofs.Count == 0) return [];
        var roofBase = roofs.Min(p => p.Outline.Min(v => v.Z));
        return chosen.Where(p => Math.Abs(PlaneGeometry.Normal(p.Outline).Z) < 0.05 && p.Outline.Min(v => v.Z) >= roofBase - 1e-6)
            .Select(p => new EntityRef(EntityKind.Panel, p.Id));
    }
}
