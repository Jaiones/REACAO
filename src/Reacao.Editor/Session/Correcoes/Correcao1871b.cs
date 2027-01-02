using Reacao.Codes.Concrete;
using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1871b => new(1871, 71, m => Footings(m).Where(r => m.Members.Any(x => ConcreteMemberDesigner.IsComposite(x) && (r == new EntityRef(EntityKind.Node, x.Start.Id) || r == new EntityRef(EntityKind.Node, x.End.Id)))),
        "fundações sob pilar em L, T ou U: confira à mão a biela e a punção junto ao pilar (o programa usava o retângulo que o envolve e não avisava)");
}
