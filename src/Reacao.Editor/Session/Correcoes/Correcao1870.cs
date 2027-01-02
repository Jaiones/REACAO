using Reacao.Catalogs.Profiles;
using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    // Perfil formado a frio antes do #1870: na flexão composta (NBR 14762, 9.9) o M_Rd de cada combinação vinha do C_b da
    // combinação que governa a flexão pura; com força axial e diagrama uniforme, a interação saía até uns 30 % menor.
    private static Fix Correcao1870 => new(1870, 71, ColdFormedSteel,
        "barras de perfil formado a frio com força axial e flexão: a interação usava o C_b de outra combinação; verifique de novo");

    private static IEnumerable<EntityRef> ColdFormedSteel(StructuralModel m) => m.Members
        .Where(x => x.Material.Kind == MaterialKind.Steel && ProfileCatalogs.FindAll(x.Section.Name).FirstOrDefault()?.Shape.ToString().StartsWith("ColdFormed", StringComparison.Ordinal) == true)
        .Select(x => new EntityRef(EntityKind.Member, x.Id));
}
