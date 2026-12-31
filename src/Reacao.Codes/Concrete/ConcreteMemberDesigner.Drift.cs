using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

public sealed partial class ConcreteMemberDesigner
{
    /// <summary>
    /// Deslocamento horizontal da prumada pelo vento na combinação frequente (NBR 6118:2023, Tabela 13.3, efeito nas paredes): H/1700 da
    /// base ao topo, na prumada que sai da fundação, e Hi/850 entre pavimentos. Só a parcela do vento conta, com o fator dela em cada
    /// combinação frequente; sem combinação frequente com vento, cada caso de vento entra com ψ1 = 0,30, o da tabela.
    /// </summary>
    /// <remarks>shortcut: a parcela do vento vem do caso de carga, em 1ª ordem; se o P-Delta pesar no serviço, ler a combinação.</remarks>
    private static IEnumerable<MemberCheck> WindDrift(StructuralModel model, Member m, IDesignForces forces, ColumnDrift.Lines lines)
    {
        if (lines.Of(m.Id) is not var (nodes, floors))
            yield break;
        var winds = model.Combinations.Where(c => c.Kind == CombinationKind.ServiceFrequent)
            .Select(c => (c.Name, Terms: c.Terms.Where(t => t.Case.Nature == LoadNature.Wind && t.Factor != 0).Select(t => (t.Case.Name, t.Factor)).ToList()))
            .Where(c => c.Terms.Count > 0).ToList();
        if (winds.Count == 0)
            winds = [.. model.LoadCases.Where(c => c.Nature == LoadNature.Wind).Select(c => ($"0,30·{c.Name}", new List<(string, double)> { (c.Name, 0.30) }))];
        if (winds.Count == 0)
            yield break;

        var foot = nodes[0].Id;
        if ((model.Supports.Any(s => s.Node.Id == foot) || model.Foundations.Any(f => f.Columns.Any(c => c.Node == foot)))
            && Make("DESLOCAMENTO_TOPO", "Deslocamento horizontal do topo do pilar pelo vento", "H", [(nodes[0], nodes[^1])], 1700) is { } top)
            yield return top;
        if (floors.Count > 0 && Make("DESLOCAMENTO_PAVIMENTO", "Deslocamento horizontal entre pavimentos pelo vento", "Hi", [.. floors.Prepend(nodes[0]).Zip(floors)], 850) is { } storey)
            yield return storey;

        MemberCheck? Make(string id, string title, string height, IReadOnlyList<(Node Low, Node High)> pairs, double ratio)
        {
            (string Combination, double D, double H)? worst = null;
            foreach (var (name, terms) in winds)
                foreach (var (low, high) in pairs)
                {
                    var (x, y, known) = (0.0, 0.0, true);
                    foreach (var (loadCase, factor) in terms)
                        if (forces.CaseNodeDisplacement(low.Id, loadCase) is { } a && forces.CaseNodeDisplacement(high.Id, loadCase) is { } b)
                            (x, y) = (x + factor * (b.X - a.X), y + factor * (b.Y - a.Y));
                        else
                            known = false;
                    if (known && Math.Sqrt(x * x + y * y) is var d && (worst is not { } w || d / (high.Z - low.Z) > w.D / w.H))
                        worst = (name, d, high.Z - low.Z);
                }

            if (worst is not var (combination, value, h))
                return null;
            var u = value * ratio / h;
            return new MemberCheck(id, title, Norm with { Item = "13.3 e Tabela 13.3" }, combination, m.Length / 2, u,
                Step(id, title, $"δ ≤ {height}/{ratio:0}", u,
                    Sym("δ", value, "m", "deslocamento do nó de cima em relação ao de baixo, só pela parcela do vento (resultante de x e y)"),
                    Sym(height, h, "m", height == "H" ? "altura da prumada, da base ao topo" : "desnível entre os pavimentos"),
                    Sym("δlim", h / ratio, "m", "deslocamento limite")));
        }
    }
}
