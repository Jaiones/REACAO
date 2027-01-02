using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1893a => new(1893, 71, m => m.Members.Where(x => IsConcrete(x.Material) && m.EffectiveDesign(x).Role != MemberRole.Column).Select(x => new EntityRef(EntityKind.Member, x.Id)),
        "vigas de concreto: verifique de novo a fissuração e a flecha (a conta usava barras escolhidas à parte, a cobrimento + 1,5 cm, e não as adotadas ou gravadas em camadas, e a tração da viga não entrava na fissura, NBR 6118:2023, 17.3.3.2)");
}
