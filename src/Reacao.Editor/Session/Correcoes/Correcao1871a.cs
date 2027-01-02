using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1871a => new(1871, 71, m => m.Members.Where(x => IsConcrete(x.Material) && m.EffectiveDesign(x).Role == MemberRole.Column).Select(x => new EntityRef(EntityKind.Member, x.Id)),
        "pilares de concreto: verifique de novo e refaça as barras (o momento do topo entrava com a normal do pé, maior, e a fissuração da NBR 6118:2023, 17.3.3.2, não era conferida)");
}
