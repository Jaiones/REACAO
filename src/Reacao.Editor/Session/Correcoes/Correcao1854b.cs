using Reacao.Codes.Design;
using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1854b => new(1854, 68,
        m => m.Members.Where(x => m.EffectiveDesignOptions(x).ContainsKey(FatigueKeys.Category)).Select(x => new EntityRef(EntityKind.Member, x.Id)),
        "vigas de rolamento com fadiga: verifique de novo (a tensão máxima com as ações permanentes não era comparada com 0,66·f_y)");
}
