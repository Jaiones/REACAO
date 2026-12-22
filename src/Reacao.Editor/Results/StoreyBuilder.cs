using Reacao.Codes.Stability;
using Reacao.Core.Model;
using Reacao.Solver;

namespace Reacao.Editor.Results;

/// <summary>Pavimentos e andares de uma combinação numa direção, montados para a estabilidade global (4.4d).</summary>
/// <param name="Storeys">Pavimentos para o γz, de baixo para cima.</param>
/// <param name="Drifts">Andares para o B2, de baixo para cima.</param>
/// <param name="Height">Altura total acima da base (m).</param>
/// <param name="TopDisplacement">Deslocamento médio do último pavimento (m).</param>
/// <param name="VerticalLoad">Carga vertical total, a compressão do primeiro andar (kN).</param>
/// <param name="HorizontalForce">Força horizontal total, o cortante do primeiro andar (kN).</param>
public sealed record StoreyInput(
    IReadOnlyList<StoreyData> Storeys,
    IReadOnlyList<StoreyDrift> Drifts,
    double Height,
    double TopDisplacement,
    double VerticalLoad,
    double HorizontalForce);

/// <summary>
/// Monta os pavimentos e andares de <see cref="GlobalStability"/> a partir do modelo de análise e de um resultado linear.
/// Os pavimentos vêm de <see cref="Levels"/> (diafragma, nível escolhido ou barra horizontal ligada a pilar). O
/// andar acima de um pavimento é cortado nos nós desse pavimento (<see cref="AnalysisResult.SectionCut"/>): o que passa
/// pelo corte é a compressão ΣN_Sd e o cortante ΣH_Sd do andar, e a carga e a força de cada pavimento são a diferença
/// entre o andar de baixo e o de cima. O deslocamento do pavimento é a média dos nós dele.
/// </summary>
public static class StoreyBuilder
{
    private const double Tolerance = 1e-3;

    /// <summary>
    /// Cota da base e cotas dos pavimentos acima dela, de baixo para cima. Pavimento é onde há diafragma (casca plana)
    /// ou uma cota escolhida (nível do modelo) com nós. Sem nenhum dos dois, valem as cotas das barras horizontais que
    /// chegam a um pilar: as terças de um telhado, apoiadas nas tesouras e não nos pilares, não viram pavimento.
    /// </summary>
    public static (double Base, IReadOnlyList<double> Levels) Levels(StructuralModel model)
    {
        var supported = model.Supports.Select(s => s.Node.Z).DefaultIfEmpty(model.Nodes.Select(n => n.Z).DefaultIfEmpty(0).Min());
        var z0 = supported.Min();
        bool HasNodes(double z) => model.Nodes.Any(n => Math.Abs(n.Z - z) < Tolerance);
        var chosen = model.Levels.Select(l => l.Elevation).Where(HasNodes)
            .Concat(model.Shells.Where(s => s.Nodes.All(n => Math.Abs(n.Z - s.Nodes[0].Z) < Tolerance)).Select(s => s.Nodes[0].Z))
            .Where(z => z > z0 + Tolerance).ToList();
        if (chosen.Count == 0)
        {
            bool Column(Member m) => Math.Abs(m.End.Z - m.Start.Z) > 0.7 * m.Length;
            var columnNodes = model.Members.Where(Column).SelectMany(m => new[] { m.Start.Id, m.End.Id }).ToHashSet();
            chosen = model.Members.Where(m => Math.Abs(m.Start.Z - m.End.Z) < Tolerance && (columnNodes.Contains(m.Start.Id) || columnNodes.Contains(m.End.Id)))
                .Select(m => m.Start.Z).Where(z => z > z0 + Tolerance).ToList();
        }

        var levels = new List<double>();
        foreach (var z in chosen.Order())
        {
            if (levels.Count == 0 || z - levels[^1] > Tolerance)
                levels.Add(z);
        }

        return (z0, levels);
    }

    /// <summary>
    /// Dados da combinação na direção global X (<paramref name="axis"/> = 0) ou Y (1), com o sentido trocado quando a
    /// força horizontal total é negativa (o γz e o B2 pedem forças positivas). Nulo sem pavimentos, sem força horizontal
    /// nessa direção ou com resultado de outro motor.
    /// </summary>
    public static StoreyInput? Build(StructuralModel model, IResultState state, int axis)
    {
        var (z0, levels) = Levels(model);
        if (levels.Count == 0)
            return null;
        var cuts = new List<(double N, double H, bool Frame)>();
        var below = new[] { z0 }.Concat(levels).ToList();
        for (var i = 0; i < levels.Count; i++)
        {
            var zb = below[i];
            var cutNodes = model.Nodes.Where(n => Math.Abs(n.Z - zb) < Tolerance).ToList();
            // O andar e tudo acima dele, sem as barras e cascas deitadas no próprio pavimento de baixo.
            var members = model.Members.Where(m => Math.Min(m.Start.Z, m.End.Z) > zb - Tolerance && Math.Max(m.Start.Z, m.End.Z) > zb + Tolerance).ToList();
            var shells = model.Shells.Where(s => s.Nodes.All(n => n.Z > zb - Tolerance) && s.Nodes.Any(n => n.Z > zb + Tolerance)).ToList();
            if (cutNodes.Count == 0)
                return null;
            Resultant r;
            try
            {
                r = state switch
                {
                    AnalysisResult a => a.SectionCut(cutNodes, shells, members),
                    CombinedResult c => c.SectionCut(cutNodes, shells, members),
                    _ => throw new NotSupportedException(),
                };
            }
            catch (NotSupportedException)
            {
                return null;
            }

            // Barras que atravessam o pavimento sem nó nele (pilar do galpão que passa pelo mezanino): a força que a parte
            // de baixo faz na de cima sai do esforço interno na cota do corte.
            foreach (var m in model.Members.Where(m => Math.Min(m.Start.Z, m.End.Z) < zb - Tolerance && Math.Max(m.Start.Z, m.End.Z) > zb + Tolerance))
            {
                var (a, b) = (m.StartPoint, m.EndPoint);
                var t = (zb - a.Z) / (b.Z - a.Z);
                if (t is <= 0 or >= 1)
                    continue; // shortcut: corte dentro do trecho rígido fica de fora; tratar se aparecer barra com offset vertical
                var f = state.InternalForcesAt(m.Id, t * m.Length);
                var axes = m.LocalAxes();
                // Força da parte inicial sobre a final, em eixos locais (normal positiva = tração).
                double[] local = [-f.N, f.Vy, f.Vz];
                var up = b.Z > a.Z ? 1.0 : -1.0;
                double G(int j) => up * (local[0] * axes[0, j] + local[1] * axes[1, j] + local[2] * axes[2, j]);
                r = new Resultant(r.Fx + G(0), r.Fy + G(1), r.Fz + G(2), r.Mx, r.My, r.Mz);
            }

            // Pórtico: o andar não tem diagonal (barra inclinada que nasce no pavimento de baixo); senão, contraventado.
            var braced = members.Any(m => Math.Min(m.Start.Z, m.End.Z) < zb + Tolerance && Inclined(m));
            cuts.Add((r.Fz, axis == 0 ? -r.Fx : -r.Fy, !braced));
        }

        // Força horizontal que é só resíduo numérico da soma (combinação sem vento nessa direção) não conta.
        var sign = Math.Abs(cuts[0].H) > 1e-8 * Math.Max(1, Math.Abs(cuts[0].N)) ? Math.Sign(cuts[0].H) : 0;
        if (sign == 0)
            return null;
        var u = below.Select(z => model.Nodes.Where(n => Math.Abs(n.Z - z) < Tolerance)
            .Select(n => Translation(state, n.Id, axis)).DefaultIfEmpty(0).Average() * sign).ToList();
        var storeys = new List<StoreyData>();
        var drifts = new List<StoreyDrift>();
        for (var i = 0; i < levels.Count; i++)
        {
            var (n, h, frame) = cuts[i];
            var (nAbove, hAbove) = i + 1 < cuts.Count ? (cuts[i + 1].N, cuts[i + 1].H) : (0, 0);
            storeys.Add(new StoreyData(levels[i] - z0, n - nAbove, sign * (h - hAbove), u[i + 1]));
            // Andar sem cortante (os pavimentos das terças numa cobertura inclinada, com o vento na outra direção) não tem
            // B2 (C.2.3 divide por ΣH_Sd): fica de fora da classificação.
            if (sign * h > 1e-8 * Math.Max(1, Math.Abs(n)))
                drifts.Add(new StoreyDrift(below[i + 1] - below[i], Math.Max(0, u[i + 1] - u[i]), Math.Max(0, n), sign * h, frame ? Math.Max(0, n) : 0));
        }

        return new StoreyInput(storeys, drifts, levels[^1] - z0, u[^1], cuts[0].N, sign * cuts[0].H);
    }

    private static bool Inclined(Member m)
    {
        var cos = Math.Abs(m.EndPoint.Z - m.StartPoint.Z) / m.Length;
        return cos is > 0.05 and < 0.95;
    }

    private static double Translation(IResultState state, int nodeId, int axis)
    {
        var d = state.Displacement(nodeId);
        return axis == 0 ? d.Ux : d.Uy;
    }
}
