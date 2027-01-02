using Reacao.Codes.Concrete;
using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1896 => new(1896, 72, m => m.Foundations.Where(f => f.Kind is FoundationKind.EdgeFooting or FoundationKind.CombinedFooting
            && f.Columns.Any(c => m.Members.Any(x => (x.Start.Id == c.Node || x.End.Id == c.Node) && ConcreteMemberDesigner.IsComposite(x))))
            .Select(f => new EntityRef(EntityKind.Node, f.Columns[0].Node)),
        "sapatas de divisa e associadas sob pilar em L, T ou U: confira a folga da divisa, verifique de novo e refaça as barras (o aço saía do retângulo em volta do pilar, e a excentricidade não contava a posição real do nó)");
}
