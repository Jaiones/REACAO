using Reacao.Codes.Stability;
using Reacao.Core.Model;
using Reacao.Solver;

namespace Reacao.Editor.Results;

/// <summary>
/// Estabilidade do prédio ao giro em planta. O γz e o B2 só olham os deslocamentos em X e Y: prédio com as paredes e os
/// núcleos perto do centro pode ser rígido nas duas direções e mole à rotação (Wight e MacGregor, Reinforced Concrete, 6ª ed.,
/// 12-9, p. 627).
/// </summary>
public static class TwistStability
{
    private const double Tolerance = 1e-3;

    /// <summary>
    /// Fator crítico da carga vertical para o giro: α = ΣF·u / Σ(N·Δu²/h), com u o deslocamento por torques nos pavimentos rígidos,
    /// que crescem com a altura, e N a força vertical de cada pilar ou parede no andar. Num andar só é o inverso do Q_T de
    /// MacGregor (eq. 12-52); em vários, o quociente de Rayleigh da forma girada. A 2ª ordem multiplica o giro por
    /// 1/(1 − 1/α). Nulo sem pavimento rígido (laje ou diafragma) ou sem carga vertical.
    /// shortcut: a forma é só a do torque; quando o giro se acopla à translação, o modo real pode ter α um pouco menor.
    /// </summary>
    public static double? CriticalFactor(StructuralModel model, IResultState gravity, LinearStaticAnalysis.FactorCache? factors = null)
    {
        var (z0, all) = StoreyLevels.Of(model);
        bool At(Node n, double z) => Math.Abs(n.Z - z) < Tolerance;
        var levels = all.Where(z => model.Shells.Any(s => s.Nodes.All(n => At(n, z))) || model.Diaphragms.Any(d => d.Nodes.Any(n => At(n, z)))).ToList();
        if (levels.Count == 0)
            return null;

        // Trechos em pé que levam a carga: pilares e, nas paredes de cascas, cada nó de baixo com o de cima dele.
        var struts = new List<(Node Low, Node High, double Compression)>();
        foreach (var m in StoreyLevels.Columns(model).Where(m => Math.Max(m.Start.Z, m.End.Z) < levels[^1] + Tolerance))
        {
            var (low, high) = m.Start.Z < m.End.Z ? (m.Start, m.End) : (m.End, m.Start);
            struts.Add((low, high, -gravity.InternalForcesAt(m.Id, m.Length / 2).N));
        }

        foreach (var s in model.Shells.Where(s => s.Nodes.Max(n => n.Z) is var top && top - s.Nodes.Min(n => n.Z) > Tolerance && top < levels[^1] + Tolerance))
            foreach (var low in s.Nodes)
                if (s.Nodes.FirstOrDefault(n => n.Z > low.Z + Tolerance && Math.Abs(n.X - low.X) + Math.Abs(n.Y - low.Y) < Tolerance) is { } high
                    && Vertical(gravity, low, s) is { } force)
                    struts.Add((low, high, force));

        var twist = new LoadCase("giro em planta");
        var ends = struts.SelectMany(s => new[] { s.Low, s.High }).DistinctBy(n => n.Id).ToList();
        var forces = new List<(int Node, double Fx, double Fy)>();
        foreach (var z in levels)
        {
            var nodes = ends.Where(n => At(n, z)).ToList();
            if (nodes.Count < 2)
                continue;
            var (cx, cy) = (nodes.Average(n => n.X), nodes.Average(n => n.Y));
            foreach (var n in nodes)
            {
                var (fx, fy) = (-(z - z0) * (n.Y - cy), (z - z0) * (n.X - cx));
                twist.Add(new NodalLoad(n, Fx: fx, Fy: fy));
                forces.Add((n.Id, fx, fy));
            }
        }

        if (forces.Count == 0)
            return null;
        var result = LinearStaticAnalysis.Run(model, twist, factors);
        var work = forces.Sum(f => result.Displacement(f.Node) is var d ? f.Fx * d.Ux + f.Fy * d.Uy : 0);
        var second = struts.Sum(s =>
        {
            var (a, b) = (result.Displacement(s.Low.Id), result.Displacement(s.High.Id));
            var (dx, dy) = (b.Ux - a.Ux, b.Uy - a.Uy);
            return s.Compression * (dx * dx + dy * dy) / (s.High.Z - s.Low.Z);
        });
        return work > 0 && second > 0 ? work / second : null;
    }

    private static double? Vertical(IResultState state, Node node, ShellElement shell) => state switch
    {
        AnalysisResult a => a.SectionCut([node], [shell]).Fz,
        CombinedResult c => c.SectionCut([node], [shell]).Fz,
        _ => null,
    };
}
