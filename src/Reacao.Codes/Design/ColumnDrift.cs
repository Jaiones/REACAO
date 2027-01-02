using System.Globalization;
using Reacao.Codes.Nbr;
using Reacao.Codes.Stability;
using Reacao.Codes.Trail;
using Reacao.Core.Model;

namespace Reacao.Codes.Design;

/// <summary>
/// Deslocamento horizontal do topo dos pilares de aço em relação à base, nas combinações de serviço (NBR 8800:2024, Anexo B,
/// Tabela B.1): H/300 com um pavimento; H/400 e h/500 entre pavimentos com dois ou mais. O n do topo pode vir do critério.
/// No nível da viga de rolamento, H/500, e até 40 mm no regime severo.
/// </summary>
public static class ColumnDrift
{
    /// <summary>Prumada de cada pilar: os nós de baixo para cima, e entre eles os que ficam em pavimento.</summary>
    internal sealed class Lines
    {
        private readonly Dictionary<int, IReadOnlyList<Node>> _nodes = new();
        private readonly IReadOnlyList<double> _levels;

        public Lines(StructuralModel model)
        {
            // Pavimento é onde há laje ou pano de carga na horizontal: a altura das barras (longarina, travessa, mesa de uma torre)
            // não serve, porque daria pavimentos a um galpão.
            _levels = model.Shells.Select(x => x.Nodes.Select(n => n.Z)).Concat(model.Plates.Select(x => x.Outline)
                .Concat(model.LoadPanels.Select(x => x.Outline)).Select(o => o.Select(v => v.Z)))
                .Where(z => z.Max() - z.Min() < 1e-3).Select(z => z.First()).Distinct().ToList();
            var columns = StoreyLevels.Columns(model).Select(m => (m.Id, Low: m.Start.Z < m.End.Z ? m.Start : m.End, High: m.Start.Z < m.End.Z ? m.End : m.Start)).ToList();
            var from = columns.ToLookup(c => c.Low.Id);
            var continued = new HashSet<int>();
            foreach (var first in columns.OrderBy(c => c.Low.Z))
            {
                if (!continued.Add(first.Id))
                    continue;
                var (line, ids, last) = (new List<Node> { first.Low, first.High }, new List<int> { first.Id }, first);
                while (from[last.High.Id].FirstOrDefault(c => !continued.Contains(c.Id) && Aligned(last.Low, last.High, c.High)) is { Id: > 0 } next)
                {
                    continued.Add(next.Id);
                    ids.Add(next.Id);
                    line.Add(next.High);
                    last = next;
                }

                foreach (var id in ids)
                    _nodes[id] = line;
            }
        }

        /// <summary>Base, nós nos pavimentos e topo da prumada da barra; nulo quando ela não é pilar.</summary>
        public (IReadOnlyList<Node> Nodes, IReadOnlyList<Node> Floors)? Of(int memberId) => _nodes.TryGetValue(memberId, out var line)
            ? (line, line.Skip(1).Where(n => _levels.Any(z => Math.Abs(z - n.Z) < 1e-3)).ToList()) : null;

        private static bool Aligned(Node a, Node b, Node c)
        {
            var (u, v) = ((X: b.X - a.X, Y: b.Y - a.Y, Z: b.Z - a.Z), (X: c.X - b.X, Y: c.Y - b.Y, Z: c.Z - b.Z));
            return (u.X * v.X + u.Y * v.Y + u.Z * v.Z) / Math.Sqrt((u.X * u.X + u.Y * u.Y + u.Z * u.Z) * (v.X * v.X + v.Y * v.Y + v.Z * v.Z)) > 0.999;
        }
    }

    /// <summary>
    /// Nós em que a viga de rolamento (flecha horizontal no critério, <see cref="DeflectionKeys.HorizontalRatio"/>) apoia no
    /// pilar, direto ou pelo consolo, e o maior n de L/n dela: 750 só no regime severo (Tabela B.1).
    /// </summary>
    public static Dictionary<int, double> CraneLevels(StructuralModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var runways = model.Members.Select(m => (M: m, N: model.EffectiveDesignOptions(m).TryGetValue(DeflectionKeys.HorizontalRatio, out var t)
            && double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0)).Where(x => x.N > 0).ToList();
        var levels = new Dictionary<int, double>();
        if (runways.Count == 0)
            return levels;
        void Add(int node, double n) => levels[node] = Math.Max(levels.GetValueOrDefault(node), n);
        foreach (var (m, n) in runways)
            foreach (var end in new[] { m.Start.Id, m.End.Id })
                Add(end, n);
        var ids = runways.Select(x => x.M.Id).ToHashSet();
        foreach (var m in model.Members.Where(m => !ids.Contains(m.Id) && Math.Abs(m.Start.Z - m.End.Z) < 0.5 * m.Length))
            foreach (var (a, b) in new[] { (m.Start.Id, m.End.Id), (m.End.Id, m.Start.Id) })
                if (runways.Where(x => x.M.Start.Id == a || x.M.End.Id == a).Select(x => x.N).DefaultIfEmpty(0).Max() is > 0 and var n)
                    Add(b, n);
        return levels;
    }

    /// <summary>n de H_p/n no nível da viga de rolamento (Tabela B.1).</summary>
    public const double CraneRatio = 500;

    /// <summary>Teto do deslocamento no nível da viga (m): 40 mm no regime severo, que é o de L/750 na horizontal; sem teto nos outros.</summary>
    public static double CraneCap(double horizontalRatio) => horizontalRatio >= 750 ? 0.040 : double.PositiveInfinity;

    internal static IEnumerable<MemberCheck> Check(StructuralModel model, Member m, IDesignForces forces, Lines lines, IReadOnlyDictionary<int, double>? cranes = null)
    {
        if (model.EffectiveDesign(m).Role != MemberRole.Column || lines.Of(m.Id) is not var (nodes, floors))
            yield break;
        var several = floors.Count > 1;
        var n = model.EffectiveDesignOptions(m).TryGetValue(DeflectionKeys.ColumnTopRatio, out var text)
            && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var own) && own > 0 ? own : several ? 400 : 300;
        // B.2.3/B.2.4: galpão com fechamento metálico é estado-limite reversível, e vale a combinação frequente; a rara só a
        // pedido (alvenaria). Sem combinação marcada como frequente (combinações digitadas), ficam todas as de serviço.
        var rare = model.EffectiveDesignOptions(m).TryGetValue(DeflectionKeys.ColumnTopRare, out var rt) && bool.TryParse(rt, out var rv) && rv;
        var frequent = model.Combinations.Where(c => c.Kind == CombinationKind.ServiceFrequent).Select(c => c.Name).ToHashSet();
        var service = forces.Combinations.Where(c => !c.Ultimate).Select(c => c.Name).ToList();
        if (!rare && service.Any(frequent.Contains))
            service = service.Where(frequent.Contains).ToList();
        if (Make("nbr8800.pilar.topo", "Deslocamento do topo do pilar", "H", [(nodes[0], nodes[^1])], n) is { } top)
            yield return top;
        if (several && Make("nbr8800.pilar.pavimento", "Deslocamento entre pavimentos", "h", floors.Prepend(nodes[0]).Zip(floors).ToList(), 500) is { } storey)
            yield return storey;
        var levels = nodes.Skip(1).Where(x => cranes?.ContainsKey(x.Id) == true).ToList();
        if (levels.Count > 0 && Make("nbr8800.pilar.ponte", "Deslocamento do pilar no nível da viga de rolamento", "H_p", levels.Select(x => (nodes[0], x)).ToList(), CraneRatio,
            CraneCap(levels.Max(x => cranes![x.Id]))) is { } crane)
            yield return crane;

        MemberCheck? Make(string id, string title, string height, IReadOnlyList<(Node Low, Node High)> pairs, double ratio, double cap = double.PositiveInfinity)
        {
            var worst = (Combination: string.Empty, D: 0.0, H: 0.0, U: -1.0);
            foreach (var c in service)
                foreach (var (low, high) in pairs)
                    if (forces.NodeDisplacement(low.Id, c) is { } a && forces.NodeDisplacement(high.Id, c) is { } b && high.Z - low.Z is > 0 and var h)
                    {
                        var d = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
                        var u = d / Math.Min(h / ratio, cap);
                        if (u > worst.U)
                            worst = (c, d, h, u);
                    }

            if (worst.U < 0)
                return null;
            var reference = Nbr8800.Ref("Anexo B", "Tabela B.1");
            return new MemberCheck(id, title, reference, worst.Combination, m.Length / 2, worst.U, new CalcStep
            {
                Id = id,
                Title = title,
                Formula = double.IsFinite(cap) ? $"δ ≤ δ_lim, δ_lim = {height}/n ≤ 40 mm" : $"δ ≤ δ_lim, δ_lim = {height}/n",
                Symbols =
                [
                    new TrailSymbol("δ", worst.D, "m", "deslocamento horizontal do nó de cima em relação ao de baixo (resultante de x e y)"),
                    new TrailSymbol(height, worst.H, "m", height switch { "H" => "altura do pilar, da base ao topo", "h" => "altura do andar", _ => "da base do pilar à viga de rolamento" }),
                    new TrailSymbol("n", ratio, "", height == "h" ? "entre pavimentos" : height == "H_p" ? "nível da viga de rolamento" : several ? "dois ou mais pavimentos, ou o n do critério" : "um pavimento, ou o n do critério"),
                    new TrailSymbol("δ_lim", Math.Min(worst.H / ratio, cap), "m", "deslocamento limite"),
                ],
                Value = worst.D,
                Unit = "m",
                Norm = reference,
                Verdict = new TrailVerdict(worst.U <= 1, worst.U),
            });
        }
    }
}
