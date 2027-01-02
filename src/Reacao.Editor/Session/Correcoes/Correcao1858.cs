using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    // Tesoura treliçada do galpão gerada antes do #1858: o banzo inferior, preso fora do plano só nas escoras (nós alternados),
    // era verificado com o comprimento do painel, metade do real.
    private static Fix Correcao1858 => new(1858, 71, LooseChordNode,
        "banzo de treliça com nó solto fora do plano: o comprimento de flambagem fora do plano era o do painel; gere o galpão de novo ou grave nele a distância entre escoras, e verifique de novo");

    // Banzo (viga) de treliça plana com uma ponta num nó em que todas as barras ficam no plano, sem apoio nessa direção, e sem
    // comprimento de flambagem gravado no eixo fora do plano. O pilar contínuo conta como contenção.
    private static IEnumerable<EntityRef> LooseChordNode(StructuralModel m)
    {
        var at = m.Members.SelectMany(x => new[] { (x.Start.Id, x), (x.End.Id, x) }).ToLookup(t => t.Item1, t => t.x);
        var supports = m.Supports.ToDictionary(s => s.Node.Id);
        static double[] Dir(Member x)
        {
            var v = new[] { x.End.X - x.Start.X, x.End.Y - x.Start.Y, x.End.Z - x.Start.Z };
            var l = Math.Sqrt(v.Sum(c => c * c));
            return [v[0] / l, v[1] / l, v[2] / l];
        }
        foreach (var x in m.Members.Where(x => m.EffectiveDesign(x).Role == MemberRole.Beam && m.PieceOf(x.Id) is null))
        {
            var u = Dir(x);
            var e = x.LocalAxes();
            var design = m.EffectiveDesign(x);
            foreach (var node in new[] { x.Start, x.End })
            {
                var others = at[node.Id].Where(o => o.Id != x.Id).ToList();
                if (others.Count < 2 || !others.Any(o => m.EffectiveDesign(o).Role == MemberRole.Brace) || others.Any(o => m.EffectiveDesign(o).Role == MemberRole.Column))
                    continue;
                var v = others.Select(Dir).FirstOrDefault(d => Math.Abs(d[0] * u[0] + d[1] * u[1] + d[2] * u[2]) < 0.99);
                if (v is null)
                    continue;
                double[] n = [u[1] * v[2] - u[2] * v[1], u[2] * v[0] - u[0] * v[2], u[0] * v[1] - u[1] * v[0]];
                var ln = Math.Sqrt(n.Sum(c => c * c));
                n = [n[0] / ln, n[1] / ln, n[2] / ln];
                if (others.Any(o => Math.Abs(Dir(o).Zip(n, (a, b) => a * b).Sum()) > 0.05)
                    || supports.TryGetValue(node.Id, out var s) && Enumerable.Range(0, 3).Any(i => s.Fixes[i] && Math.Abs(n[i]) > 0.5))
                    continue;
                var outOfPlaneIsY = Math.Abs(e[1, 0] * n[0] + e[1, 1] * n[1] + e[1, 2] * n[2]) >= Math.Abs(e[2, 0] * n[0] + e[2, 1] * n[1] + e[2, 2] * n[2]);
                if ((outOfPlaneIsY ? design.BucklingZ : design.BucklingY)?.Length is null)
                {
                    yield return new EntityRef(EntityKind.Member, x.Id);
                    break;
                }
            }
        }
    }
}
