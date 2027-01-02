using Reacao.Codes.Design;
using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1854d => new(1854, 68,
        m => m.Members.Where(x => m.EffectiveDesignOptions(x).ContainsKey(DeflectionKeys.HorizontalRatio)).Select(x => new EntityRef(EntityKind.Member, x.Id)),
        "pilares de aço com viga de rolamento: verifique de novo (o deslocamento no nível da viga, H/500 e 40 mm no regime severo, não era conferido)");
}
