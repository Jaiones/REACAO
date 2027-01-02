using System.Reflection;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Codes.Design;
using Reacao.Core.Diagnostics;
using Reacao.Core.Model;
using Reacao.Core.Preprocessing;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1934b => new(1934, 73, LoweredBeams, "vigas de concreto que recebem viga rebaixada: verifique de novo os estribos de suspensão (a conta supunha as faces de cima no mesmo nível)");

    // Vigas de concreto com posição diferente em altura num nó em comum.
    private static IEnumerable<EntityRef> LoweredBeams(StructuralModel m)
    {
        static double Top(Member x, Node n) => (x.Start.Id == n.Id ? x.StartPoint.Z + x.Placement!.AxisOffsets(x, x.Section.Bounds).Start.Z : x.EndPoint.Z + x.Placement!.AxisOffsets(x, x.Section.Bounds).End.Z)
            + (x.Section.Bounds!.ZMax - x.Section.Bounds.ZMin) / 2;
        return m.Members.Where(x => IsConcrete(x.Material) && m.EffectiveDesign(x).Role == MemberRole.Beam && x.Placement is not null && x.Section.Bounds is not null)
            .SelectMany(x => new[] { x.Start, x.End }.Select(n => (Node: n, Member: x))).GroupBy(p => p.Node.Id)
            .Where(g => g.Select(p => Math.Round(Top(p.Member, p.Node), 3)).Distinct().Skip(1).Any())
            .SelectMany(g => g.Select(p => p.Member.Id)).Distinct().Select(id => new EntityRef(EntityKind.Member, id));
    }
}
