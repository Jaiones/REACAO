using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Results;

/// <summary>
/// Vigas na linha de um contraventamento com as duas pontas no mesmo diafragma rígido: o diafragma iguala o deslocamento
/// das pontas no plano, a normal sai nula e a força que a viga recolhe do piso e entrega à diagonal não aparece nem na
/// barra nem na ligação (Tamboli, 3. ed., cap. 7, forças de transferência). <see cref="CollectorForces"/> a calcula pelo
/// equilíbrio dos nós nas vigas de aço, e a mensagem diz quais são.
/// </summary>
internal static class HiddenCollectors
{
    public static IEnumerable<ResultMessage> Check(StructuralModel model)
    {
        foreach (var g in Lines(model).GroupBy(l => l.Diaphragm))
        {
            var nodes = g.Key.Nodes.Select(n => n.Id).ToHashSet();
            var beams = g.SelectMany(l => l.Beams).Where(m => nodes.Contains(m.Start.Id) && nodes.Contains(m.End.Id)).DistinctBy(m => m.Id).OrderBy(m => m.Id).ToList();
            foreach (var computed in new[] { true, false })
            {
                var ids = beams.Where(m => CollectorForces.Applies(m) == computed).Select(m => m.Id).ToList();
                if (ids.Count == 0)
                    continue;
                var list = $"({string.Join(", ", ids.Take(10))}{(ids.Count > 10 ? "…" : "")})";
                yield return new ResultMessage(computed ? MessageSeverity.Note : MessageSeverity.Warning, "COLETOR_NO_DIAFRAGMA", computed
                    ? $"Diafragma \"{g.Key.Name}\": as vigas na linha do contraventamento {list} recolhem a força horizontal do piso e a entregam às diagonais. O diafragma rígido esconde essa força no diagrama; "
                        + "a verificação das barras e das ligações a soma à normal, pelo equilíbrio dos nós e com a laje entregando por igual ao longo da linha."
                    : $"Diafragma \"{g.Key.Name}\": as vigas na linha do contraventamento {list} saem sem força normal, porque o diafragma rígido prende as duas pontas. "
                        + "Elas recolhem a força horizontal do piso e a entregam às diagonais: confira a viga e as ligações dela com essa força (no máximo, a diferença entre as componentes horizontais das diagonais de baixo e de cima do piso).",
                    [.. ids.Select(EntityRef.Member)]);
            }
        }
    }

    /// <summary>
    /// Por diafragma e linha em planta com diagonal vertical chegando ao piso (ponto e direção horizontal unitária), as vigas da
    /// linha na cota do piso. O cálculo divide a viga em nós que não são do diafragma, e por isso vale a cota.
    /// </summary>
    public static IEnumerable<(RigidDiaphragm Diaphragm, double X, double Y, double Ux, double Uy, List<Member> Beams)> Lines(StructuralModel model)
    {
        if (model.Diaphragms.Count == 0)
            yield break;
        var braces = model.Members.Where(m => IsBrace(model, m)).ToList();
        foreach (var d in model.Diaphragms)
        {
            var nodes = d.Nodes.Select(n => n.Id).ToHashSet();
            var levels = d.Nodes.Select(n => n.Z).ToList();
            var (low, high) = (levels.Min() - Reach, levels.Max() + Reach);
            var lines = new List<(double X, double Y, double Ux, double Uy)>();
            // O pé da diagonal de cima pode ficar num nó do pilar logo acima do piso (folga do gusset), fora do diafragma.
            foreach (var m in braces.Where(m => Inside(m.Start) != Inside(m.End)))
            {
                var (dx, dy) = (m.End.X - m.Start.X, m.End.Y - m.Start.Y);
                if (Math.Sqrt(dx * dx + dy * dy) is var h && h > 0.05 * m.Length
                    && !lines.Any(l => On(l, m.Start) && On(l, m.End)))
                    lines.Add((m.Start.X, m.Start.Y, dx / h, dy / h));
            }

            foreach (var l in lines)
            {
                var beams = model.Members.Where(m => Level(m.Start) && Level(m.End) && On(l, m.Start) && On(l, m.End)).ToList();
                if (beams.Any(m => nodes.Contains(m.Start.Id) || nodes.Contains(m.End.Id)))
                    yield return (d, l.X, l.Y, l.Ux, l.Uy, beams);
            }

            bool Level(Node n) => nodes.Contains(n.Id) || n.Z > low + Reach - 1e-3 && n.Z < high - Reach + 1e-3;
            bool Inside(Node n) => nodes.Contains(n.Id) || n.Z > low && n.Z < high && d.Nodes.Any(o => Math.Abs(o.X - n.X) < 1e-3 && Math.Abs(o.Y - n.Y) < 1e-3);
        }
    }

    private const double Reach = 0.3;

    public static bool IsBrace(StructuralModel model, Member m) => model.EffectiveDesign(m).Role is MemberRole.Brace or MemberRole.Tie
        || m.Behavior == MemberBehavior.Truss || m.AxialLimit == AxialLimit.TensionOnly;

    private static bool On((double X, double Y, double Ux, double Uy) line, Node n) =>
        Math.Abs((n.X - line.X) * line.Uy - (n.Y - line.Y) * line.Ux) < 0.01;
}
