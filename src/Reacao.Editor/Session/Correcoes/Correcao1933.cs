using Reacao.Codes.Concrete;
using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1933 => new(1933, 74, m => m.Members.Where(x => IsConcrete(x.Material) && m.EffectiveDesign(x).Role == MemberRole.Column && ConcreteMemberDesigner.IsComposite(x)).Select(x => new EntityRef(EntityKind.Member, x.Id)),
        "pilares em L, T ou U com lance de outra seção ou com outras barras em cima ou embaixo: verifique de novo e refaça as barras (a emenda entre os dois lances, NBR 6118:2023, 9.5.2 e 17.3.5.3.2, não era conferida)");
}
