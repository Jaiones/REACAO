using Reacao.Core.Model;

namespace Reacao.Codes.Stability;

/// <summary>Cotas dos pavimentos e pilares do modelo, para a estabilidade global e o deslocamento do topo dos pilares.</summary>
public static class StoreyLevels
{
    private const double Tolerance = 1e-3;

    /// <summary>Cotas a menos disto são o mesmo pavimento (m): banzos e montantes de uma tesoura, vigas em desnível.</summary>
    private const double MinStorey = 1.5;

    /// <summary>
    /// Cota da base e cotas dos pavimentos acima dela, de baixo para cima. Pavimento é onde há diafragma (casca plana)
    /// ou uma cota escolhida (nível do modelo) com nós. Sem nenhum dos dois, valem as cotas das barras horizontais que
    /// chegam a um pilar: as terças de um telhado, apoiadas nas tesouras e não nos pilares, não viram pavimento. Cotas a
    /// menos de <see cref="MinStorey"/> da de cima (banzo inferior e superior de uma treliça), escolhidas ou não, são um
    /// pavimento só, na de cima.
    /// </summary>
    public static (double Base, IReadOnlyList<double> Levels) Of(StructuralModel model)
    {
        var supported = model.Supports.Select(s => s.Node.Z).DefaultIfEmpty(model.Nodes.Select(n => n.Z).DefaultIfEmpty(0).Min());
        var z0 = supported.Min();
        bool HasNodes(double z) => model.Nodes.Any(n => Math.Abs(n.Z - z) < Tolerance);
        var chosen = model.Levels.Select(l => l.Elevation).Where(HasNodes)
            .Concat(model.Shells.Where(s => s.Nodes.All(n => Math.Abs(n.Z - s.Nodes[0].Z) < Tolerance)).Select(s => s.Nodes[0].Z))
            .Where(z => z > z0 + Tolerance).ToList();
        if (chosen.Count == 0)
        {
            var columnNodes = Columns(model).SelectMany(m => new[] { m.Start.Id, m.End.Id }).ToHashSet();
            chosen = model.Members.Where(m => Math.Abs(m.Start.Z - m.End.Z) < Tolerance && (columnNodes.Contains(m.Start.Id) || columnNodes.Contains(m.End.Id)))
                .Select(m => m.Start.Z).Where(z => z > z0 + Tolerance).ToList();
        }

        // Também nas cotas escolhidas: o nível no topo do pilar e o da cumeeira da treliça a 0,5 m dele não são dois andares
        // (o "andar" da treliça media a deformação dela, não o deslocamento lateral dos pilares, e dava B_2 recusado).
        chosen = chosen.OrderDescending().Aggregate(new List<double>(), (kept, z) =>
        {
            if (kept.Count == 0 || kept[^1] - z >= MinStorey)
                kept.Add(z);
            return kept;
        });

        var levels = new List<double>();
        foreach (var z in chosen.Order())
        {
            if (levels.Count == 0 || z - levels[^1] > Tolerance)
                levels.Add(z);
        }

        return (z0, levels);
    }

    /// <summary>Pilar: barra mais em pé que deitada (o eixo a menos de ~45° da vertical).</summary>
    private static bool Column(Member m) => Math.Abs(m.End.Z - m.Start.Z) > 0.7 * m.Length;

    /// <summary>
    /// Pilares do modelo: as barras em pé que sobem dos apoios, em cadeia, e as que nascem numa viga com pelo menos
    /// <see cref="MinStorey"/>. Montante de treliça não é pilar.
    /// </summary>
    public static IReadOnlyList<Member> Columns(StructuralModel model)
    {
        var columns = new List<Member>();
        var reached = model.Supports.Select(s => s.Node.Id).ToHashSet();
        foreach (var m in model.Members.Where(Column).OrderBy(m => Math.Min(m.Start.Z, m.End.Z)))
        {
            var (low, high) = m.Start.Z < m.End.Z ? (m.Start, m.End) : (m.End, m.Start);
            if (!reached.Contains(low.Id) && m.Length < MinStorey)
                continue;
            columns.Add(m);
            reached.Add(high.Id);
        }

        return columns;
    }
}
