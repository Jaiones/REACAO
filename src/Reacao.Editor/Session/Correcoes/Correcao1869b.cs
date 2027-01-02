using Reacao.Codes.Concrete;
using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1869b => new(1869, 72, m => m.Foundations.Where(f => f.Columns.Any(c => m.Members.Any(x => (x.Start.Id == c.Node || x.End.Id == c.Node) && ConcreteMemberDesigner.IsComposite(x)))
            || f.PileDiameter is { } d && f.Piles is { } p && p.SelectMany((a, i) => p.Skip(i + 1).Select(b => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y)))).Any(s => s < 3 * d - 1e-6))
            .Select(f => new EntityRef(EntityKind.Node, f.Columns[0].Node)),
        "fundações sob pilar em L, T ou U e blocos com estacas a menos de 3 diâmetros: verifique de novo e refaça as barras (o aço saía do retângulo em volta do pilar, menor que o preciso, e a força horizontal perdia menos apoio do solo que o devido)");
}
