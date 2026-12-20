using Reacao.Core.Model;
using Reacao.Solver;

namespace Reacao.Editor.Results;

/// <summary>Pavimento para o sismo: cota absoluta e o peso de cada nó somado a ele (kN).</summary>
public sealed record SeismicFloor(double Z, IReadOnlyList<(Node Node, double Weight)> Nodes)
{
    public double Weight => Nodes.Sum(n => n.Weight);
}

/// <summary>
/// Pavimentos e pesos do modelo para as forças horizontais equivalentes da NBR 15421 (7.2b) e os casos de carga que
/// aplicam essas forças nos nós. Pavimentos pelas cotas de <see cref="StoreyBuilder.Levels"/>; peso de cada nó pelas massas da
/// modal (<see cref="MassSource.FromLoads"/>; sem massas configuradas, os casos permanentes), somado ao pavimento de cota
/// mais próxima. Nós abaixo da metade do primeiro andar ficam com a base.
/// </summary>
public static class SeismicLevels
{
    /// <summary>Excentricidade acidental de 9.4.2: 5 % da dimensão do pavimento perpendicular à direção das forças.</summary>
    public const double AccidentalEccentricity = 0.05;

    /// <summary>
    /// Cota da base e pavimentos acima dela, de baixo para cima. Com <paramref name="keep"/> (os nós do documento), o peso
    /// de um nó da malha das cascas passa ao nó guardado mais próximo no mesmo pavimento, para as cargas caírem em nós
    /// que existem no documento.
    /// </summary>
    public static (double Base, IReadOnlyList<SeismicFloor> Floors) Build(StructuralModel model, IReadOnlySet<int>? keep = null)
    {
        var (z0, levels) = StoreyBuilder.Levels(model);
        var nodes = levels.Select(_ => new List<(Node, double)>()).ToList();
        if (levels.Count == 0)
            return (z0, []);
        var modal = model.Analysis.Modal;
        var loads = modal.MassFromLoads.Count > 0
            ? modal.MassFromLoads.Select(t => (t.Case, t.Factor))
            : model.LoadCases.Where(c => c.Nature == LoadNature.Permanent).Select(c => (c, 1.0));
        foreach (var m in MassSource.FromLoads(model, loads, modal.Gravity))
        {
            var z = m.Node.Z;
            if (z <= z0 + 1e-3)
                continue; // na base: vai direto ao apoio
            var i = Enumerable.Range(0, levels.Count).MinBy(k => Math.Abs(levels[k] - z));
            if (i > 0 || z >= (z0 + levels[0]) / 2)
                nodes[i].Add((m.Node, m.Mass * modal.Gravity));
        }

        if (keep is not null)
        {
            for (var k = 0; k < levels.Count; k++)
            {
                var candidates = model.Nodes.Where(n => keep.Contains(n.Id) && Math.Abs(n.Z - levels[k]) < 1e-3).ToList();
                if (candidates.Count == 0)
                    continue;
                nodes[k] = nodes[k]
                    .Select(n => keep.Contains(n.Item1.Id) ? n : (candidates.MinBy(c => Distance(c, n.Item1))!, n.Item2))
                    .GroupBy(n => n.Item1.Id).Select(g => (g.First().Item1, g.Sum(n => n.Item2))).ToList();
            }
        }

        return (z0, levels.Select((z, k) => new SeismicFloor(z, nodes[k])).ToList());
    }

    private static double Distance(Node a, Node b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2) + Math.Pow(a.Z - b.Z, 2));

    /// <summary>
    /// Caso de carga com a força <paramref name="forces"/>[k] de cada pavimento na direção global X (<paramref name="axis"/>
    /// = 0) ou Y (1), repartida pelos nós na proporção do peso (todos iguais num pavimento sem peso), mais a torção
    /// acidental M = ±e·F_k em torno do centro de massa do pavimento (9.4.2), feita por forças na mesma direção que crescem
    /// com a distância ao centro: ΔF_i = M·w_i·(p_i − p_c)/Σ w_j·(p_j − p_c)². A soma das forças continua F_k.
    /// </summary>
    public static LoadCase Case(string name, IReadOnlyList<SeismicFloor> floors, IReadOnlyList<double> forces, int axis, int torsionSign,
        string description)
    {
        if (floors.Count != forces.Count)
            throw new ArgumentException("Uma força por pavimento.", nameof(forces));
        var lc = new LoadCase(name) { Nature = LoadNature.Seismic, Description = description };
        for (var k = 0; k < floors.Count; k++)
        {
            var f = floors[k];
            if (f.Nodes.Count == 0 || forces[k] == 0)
                continue;
            var w = f.Nodes.Select(n => f.Weight > 0 ? n.Weight : 1.0).ToList();
            var total = w.Sum();
            double P(Node n) => axis == 0 ? n.Y : n.X;
            var pc = f.Nodes.Select((n, i) => w[i] * P(n.Node)).Sum() / total;
            var j = f.Nodes.Select((n, i) => w[i] * Math.Pow(P(n.Node) - pc, 2)).Sum();
            var width = f.Nodes.Max(n => P(n.Node)) - f.Nodes.Min(n => P(n.Node));
            var moment = torsionSign * AccidentalEccentricity * width * forces[k];
            for (var i = 0; i < f.Nodes.Count; i++)
            {
                var force = forces[k] * w[i] / total + (j > 0 ? moment * w[i] * (P(f.Nodes[i].Node) - pc) / j : 0);
                lc.Add(axis == 0 ? new NodalLoad(f.Nodes[i].Node, Fx: force) : new NodalLoad(f.Nodes[i].Node, Fy: force));
            }
        }

        return lc;
    }
}
