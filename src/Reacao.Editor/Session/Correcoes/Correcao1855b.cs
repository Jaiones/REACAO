using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1855b => new(1855, 68, m => m.Members.Where(x => IsConcrete(x.Material) && m.EffectiveDesign(x).Role == MemberRole.Column && x.Section.Name.StartsWith("Ret", StringComparison.Ordinal)
            && x.Section.Bounds is { } s && Math.Max(s.YMax - s.YMin, s.ZMax - s.ZMin) >= 5 * Math.Min(s.YMax - s.YMin, s.ZMax - s.ZMin) - 1e-9).Select(x => new EntityRef(EntityKind.Member, x.Id)),
        "pilares-parede retangulares: verifique de novo e refaça as barras (a faixa mais comprimida não contava o momento mínimo no plano, NBR 6118:2023, 11.3.3.4.3, nem o maior momento no meio do lance ou com o topo livre)");
}
