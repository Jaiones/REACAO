using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    // Galpão gerado antes do #1840: os panos da cobertura ("Cobertura…") não recebiam o peso das telhas em caso permanente nenhum.
    private static Fix Correcao1840b => new(1840, 68, RoofWithoutSheeting,
        "galpão gerado: o peso das telhas da cobertura e do fechamento não entrava no cálculo; gere o galpão de novo (caso \"G telhas e fechamento\") ou lance o peso das telhas nos panos, e calcule e verifique de novo");

    private static IEnumerable<EntityRef> RoofWithoutSheeting(StructuralModel m)
    {
        var loaded = m.LoadCases.Where(c => c.Nature == LoadNature.Permanent).SelectMany(c => c.PanelLoads).Select(l => l.Panel).ToHashSet();
        return m.LoadPanels.Where(p => p.Name?.StartsWith("Cobertura", StringComparison.Ordinal) == true && !loaded.Contains(p.Id))
            .Select(p => new EntityRef(EntityKind.Panel, p.Id));
    }
}
