using Reacao.Catalogs.Profiles;
using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    // Cantoneira e Z de pórtico fletiam nos eixos da seção: flecha 1,5 a 2,4 vezes menor que a real.
    private static Fix Correcao1892 => new(1892, 73, SkewFrames1892,
        "barras de pórtico em cantoneira ou Z: calcule e verifique de novo (flexão nos eixos principais, flecha maior)");

    private static IEnumerable<EntityRef> SkewFrames1892(StructuralModel m) => m.Members
        .Where(x => x.Behavior == MemberBehavior.Frame && x.Design?.Role != MemberRole.Purlin
            && (x.Section.Profile?.Designation ?? x.Section.Name) is { } name
            && ProfileCatalogs.FindAll(name).FirstOrDefault()?.Section.Properties is { } p && Math.Abs(p.Ixy) > 1e-3 * (p.Ix + p.Iy))
        .Select(x => new EntityRef(EntityKind.Member, x.Id));
}
