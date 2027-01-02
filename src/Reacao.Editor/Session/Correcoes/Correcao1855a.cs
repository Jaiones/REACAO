using Reacao.Codes.Concrete;
using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1855a => new(1855, 68, m => m.Members.Where(x => IsConcrete(x.Material) && m.EffectiveDesign(x).Role == MemberRole.Column && ConcreteMemberDesigner.IsComposite(x)).Select(x => new EntityRef(EntityKind.Member, x.Id)),
        "pilares em L, T ou U: verifique de novo, com a altura das fundações deles, e refaça as barras (a ancoragem na fundação, na viga em que nascem e no topo, NBR 6118:2023, 9.4.2, não era conferida)");
}
