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
/// entre o andar de baixo e o de cima. O deslocamento do pavimento é a média dos nós dele quando o pavimento é rígido
/// (laje plana ou diafragma); sem isso, o maior entre os topos de pilar, e o do andar o maior entre os pilares.
/// </summary>
public static class StoreyBuilder
{
    private const double Tolerance = 1e-3;

    /// <summary>Pilares com a coordenada perpendicular à direção estudada a menos disto são do mesmo pórtico (m).</summary>
    private const double FrameTolerance = 0.05;

    /// <summary>Cotas a menos disto são o mesmo pavimento (m): banzos e montantes de uma tesoura, vigas em desnível.</summary>
    private const double MinStorey = 1.5;

    /// <summary>
    /// Cota da base e cotas dos pavimentos acima dela, de baixo para cima. Pavimento é onde há diafragma (casca plana)
    /// ou uma cota escolhida (nível do modelo) com nós. Sem nenhum dos dois, valem as cotas das barras horizontais que
    /// chegam a um pilar: as terças de um telhado, apoiadas nas tesouras e não nos pilares, não viram pavimento. Cotas a
    /// menos de <see cref="MinStorey"/> da de cima (banzo inferior e superior de uma treliça) são um pavimento só, na de cima.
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
            var columnNodes = Columns(model).SelectMany(m => new[] { m.Start.Id, m.End.Id }).ToHashSet();
            chosen = model.Members.Where(m => Math.Abs(m.Start.Z - m.End.Z) < Tolerance && (columnNodes.Contains(m.Start.Id) || columnNodes.Contains(m.End.Id)))
                .Select(m => m.Start.Z).Where(z => z > z0 + Tolerance).ToList();
            chosen = chosen.OrderDescending().Aggregate(new List<double>(), (kept, z) =>
            {
                if (kept.Count == 0 || kept[^1] - z >= MinStorey)
                    kept.Add(z);
                return kept;
            });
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
                if (Across(state, m, zb, inside: true) is { } g)
                    r = new Resultant(r.Fx + g[0], r.Fy + g[1], r.Fz + g[2], r.Mx, r.My, r.Mz);
            }

            // Pórtico: o andar não tem diagonal (barra inclinada que nasce no pavimento de baixo); senão, contraventado.
            var braced = members.Any(m => Math.Min(m.Start.Z, m.End.Z) < zb + Tolerance && Inclined(m));
            cuts.Add((r.Fz, axis == 0 ? -r.Fx : -r.Fy, !braced));
        }

        // Força horizontal que é só resíduo numérico da soma (combinação sem vento nessa direção) não conta.
        var sign = Math.Abs(cuts[0].H) > 1e-8 * Math.Max(1, Math.Abs(cuts[0].N)) ? Math.Sign(cuts[0].H) : 0;
        if (sign == 0)
            return null;
        // Pavimento rígido (laje plana ou diafragma): os nós andam juntos e vale a média. Sem ele (cobertura de galpão,
        // pórticos soltos) cada pórtico anda o seu: a média dos nós subestimaria o deslocamento do pórtico mais flexível
        // e daria γz e B2 contra a segurança; vale o maior deslocamento entre os topos de pilar da cota.
        var columns = Columns(model);
        bool Rigid(double z) =>
            model.Shells.Any(sh => sh.Nodes.All(n => Math.Abs(n.Z - z) < Tolerance))
            || model.Diaphragms.Any(d => d.Nodes.Any(n => Math.Abs(n.Z - z) < Tolerance));
        List<Node> Tops(double z) => columns.Select(m => m.Start.Z > m.End.Z ? m.Start : m.End)
            .Where(n => Math.Abs(n.Z - z) < Tolerance).DistinctBy(n => n.Id).ToList();
        double Level(double z)
        {
            var nodes = model.Nodes.Where(n => Math.Abs(n.Z - z) < Tolerance).ToList();
            var tops = Rigid(z) ? [] : Tops(z);
            return tops.Count > 0
                ? tops.Max(n => sign * Translation(state, n.Id, axis))
                : nodes.Select(n => Translation(state, n.Id, axis)).DefaultIfEmpty(0).Average() * sign;
        }

        // Deslocamento do eixo do pilar na cota z, descendo pelos pilares a partir do topo (interpolado no trecho que
        // atravessa a cota sem nó).
        double? Foot(Node top, double z)
        {
            var node = top;
            while (node.Z > z + Tolerance)
            {
                var m = columns.FirstOrDefault(c => (c.Start.Id == node.Id && c.End.Z < node.Z - Tolerance) || (c.End.Id == node.Id && c.Start.Z < node.Z - Tolerance));
                if (m is null)
                    return null;
                var lower = m.Start.Id == node.Id ? m.End : m.Start;
                if (lower.Z < z - Tolerance)
                {
                    var t = (node.Z - z) / (node.Z - lower.Z);
                    return (1 - t) * Translation(state, node.Id, axis) + t * Translation(state, lower.Id, axis);
                }

                node = lower;
            }

            return Translation(state, node.Id, axis);
        }

        double Drift(int i)
        {
            var mean = Level(below[i + 1]) - Level(below[i]);
            if (Rigid(below[i + 1]))
                return mean;
            var each = Tops(below[i + 1]).Select(n => Foot(n, below[i]) is { } foot ? sign * (Translation(state, n.Id, axis) - foot) : (double?)null)
                .Where(d => d is not null).Select(d => d!.Value).DefaultIfEmpty(mean).Max();
            return Math.Max(mean, each);
        }

        // Sem pavimento rígido, um B2 por pórtico (pilares na mesma coordenada perpendicular à direção estudada): Δh é a
        // média dos topos do pórtico (o maior topo pegaria a abertura do pórtico pela carga vertical, que não é
        // deslocabilidade) e ΣN_Sd e ΣH_Sd são só dos pilares e diagonais dele; governa o maior B2. Com as somas do
        // galpão inteiro, um pórtico mais carregado que os outros sairia contra a segurança (conferido com a 2ª ordem
        // do OpenSees num galpão de 5 pórticos: até 1,5% da razão u₂/u₁).
        double Perpendicular(Node node) => axis == 0 ? node.Y : node.X;
        var frames = columns.Where(c => Math.Abs(Perpendicular(c.Start) - Perpendicular(c.End)) < FrameTolerance)
            .Select(c => Perpendicular(c.Start)).Order().Aggregate(new List<double>(), (list, y) =>
            {
                if (list.Count == 0 || y - list[^1] > FrameTolerance)
                    list.Add(y);
                return list;
            });
        var lower = columns.Select(c => c.Start.Z < c.End.Z ? c.Start.Id : c.End.Id).ToHashSet();
        var lineTops = columns.Select(c => c.Start.Z > c.End.Z ? c.Start : c.End).Where(n => !lower.Contains(n.Id)).DistinctBy(n => n.Id).ToList();
        // Compressão e cortante (com o sinal da direção) que passam pelo corte na cota zb só pelas barras do pórtico y.
        (double N, double H, List<Member> Crossing) FrameCut(double y, double zb)
        {
            bool InFrame(Member m) => Math.Abs(Perpendicular(m.Start) - y) < FrameTolerance && Math.Abs(Perpendicular(m.End) - y) < FrameTolerance;
            var crossing = model.Members.Where(m => InFrame(m) && Math.Min(m.Start.Z, m.End.Z) < zb + Tolerance && Math.Max(m.Start.Z, m.End.Z) > zb + Tolerance).ToList();
            double fz = 0, fh = 0;
            foreach (var m in crossing)
            {
                if (Across(state, m, zb, inside: false) is not { } g)
                    continue;
                fz += g[2];
                fh += axis == 0 ? -g[0] : -g[1];
            }

            return (fz, sign * fh, crossing);
        }

        List<StoreyDrift> FrameDrifts(int i, double storeyShear)
        {
            var (zb, zt) = (below[i], below[i + 1]);
            var result = new List<StoreyDrift>();
            foreach (var y in frames)
            {
                var (fz, fh, crossing) = FrameCut(y, zb);

                // Cada linha de pilares do pórtico que vai do corte até o pavimento de cima (também a que passa por ele
                // sem nó), descida a partir do topo dela.
                var each = lineTops.Where(t => t.Z > zt - Tolerance && Math.Abs(Perpendicular(t) - y) < FrameTolerance)
                    .Select(t => Foot(t, zt) is { } top && Foot(t, zb) is { } foot ? sign * (top - foot) : (double?)null)
                    .Where(d => d is not null).Select(d => d!.Value).ToList();
                // Pórtico que quase não leva cortante no andar (o vento é de outro pórtico) fica de fora: dividir por ΣH ≈ 0
                // daria um B2 sem sentido.
                if (each.Count == 0 || !(fh > 0.01 * Math.Abs(storeyShear)))
                    continue;
                var braced = crossing.Any(m => Math.Min(m.Start.Z, m.End.Z) < zb + Tolerance && Inclined(m));
                result.Add(new StoreyDrift(zt - zb, Math.Max(0, each.Average()), Math.Max(0, fz), fh, braced ? 0 : Math.Max(0, fz)));
            }

            return result;
        }

        // γz por pórtico, com a mesma ideia do B2: sem nenhum pavimento rígido, cada pórtico tem as cargas, as forças e o
        // deslocamento médio dos seus topos, e vale o de maior ΔM/M₁. Com as somas do galpão e o maior topo, um pórtico
        // bem mais carregado que os outros escaparia (contra a segurança). Nulo com algum pavimento rígido ou sem pórtico.
        (List<StoreyData> Storeys, double Top)? FrameGammaZ()
        {
            if (below.Skip(1).Any(Rigid))
                return null;
            (List<StoreyData>, double)? best = null;
            var worst = double.NegativeInfinity;
            var total = levels.Select((z, i) => sign * (cuts[i].H - (i + 1 < cuts.Count ? cuts[i + 1].H : 0)) * (z - z0)).Sum();
            foreach (var y in frames)
            {
                var lines = lineTops.Where(t => Math.Abs(Perpendicular(t) - y) < FrameTolerance).ToList();
                double? U(double z)
                {
                    var at = lines.Where(t => t.Z > z - Tolerance).Select(t => Foot(t, z)).ToList();
                    return at.Count > 0 && at.All(v => v is not null) ? sign * at.Average(v => v!.Value) : null;
                }

                var cut = below.Take(levels.Count).Select(z => FrameCut(y, z)).ToList();
                var list = new List<StoreyData>();
                for (var i = 0; i < levels.Count; i++)
                {
                    if (U(levels[i]) is not { } ui)
                        break;
                    var (nAbove, hAbove) = i + 1 < cut.Count ? (cut[i + 1].N, cut[i + 1].H) : (0, 0);
                    list.Add(new StoreyData(levels[i] - z0, cut[i].N - nAbove, cut[i].H - hAbove, ui));
                }

                var m1 = list.Sum(st => st.HorizontalForce * st.Elevation);
                if (list.Count < levels.Count || !(m1 > 0.01 * total))
                    continue;
                var ratio = list.Sum(st => st.VerticalLoad * st.Displacement) / m1;
                if (ratio > worst)
                    (worst, best) = (ratio, (list, list[^1].Displacement));
            }

            return best;
        }

        var u = below.Select(Level).ToList();
        var storeys = new List<StoreyData>();
        var drifts = new List<StoreyDrift>();
        for (var i = 0; i < levels.Count; i++)
        {
            var (n, h, frame) = cuts[i];
            var (nAbove, hAbove) = i + 1 < cuts.Count ? (cuts[i + 1].N, cuts[i + 1].H) : (0, 0);
            storeys.Add(new StoreyData(levels[i] - z0, n - nAbove, sign * (h - hAbove), u[i + 1]));
            // Andar sem cortante (os pavimentos das terças numa cobertura inclinada, com o vento na outra direção) não tem
            // B2 (C.2.3 divide por ΣH_Sd): fica de fora da classificação.
            var own = Rigid(below[i + 1]) ? [] : FrameDrifts(i, h);
            if (own.Count > 0)
                drifts.AddRange(own);
            else if (sign * h > 1e-8 * Math.Max(1, Math.Abs(n)))
                drifts.Add(new StoreyDrift(below[i + 1] - below[i], Math.Max(0, Drift(i)), Math.Max(0, n), sign * h, frame ? Math.Max(0, n) : 0));
        }

        if (FrameGammaZ() is { } governing)
            return new StoreyInput(governing.Storeys, drifts, levels[^1] - z0, governing.Top, cuts[0].N, sign * cuts[0].H);
        return new StoreyInput(storeys, drifts, levels[^1] - z0, u[^1], cuts[0].N, sign * cuts[0].H);
    }

    /// <summary>
    /// Força global que a parte da barra abaixo da cota <paramref name="z"/> faz na parte de cima, pelo esforço interno.
    /// Com <paramref name="inside"/>, só corte estritamente dentro do trecho deformável; senão também nas pontas.
    /// </summary>
    private static double[]? Across(IResultState state, Member m, double z, bool inside)
    {
        var (a, b) = (m.StartPoint, m.EndPoint);
        var t = (z - a.Z) / (b.Z - a.Z);
        if (inside ? t is <= 0 or >= 1 : t is < -1e-9 or > 1 + 1e-9)
            return null; // shortcut: corte dentro do trecho rígido fica de fora; tratar se aparecer barra com offset vertical
        var f = state.InternalForcesAt(m.Id, Math.Clamp(t, 0, 1) * m.Length);
        var axes = m.LocalAxes();
        // Força da parte inicial sobre a final, em eixos locais (normal positiva = tração).
        double[] local = [-f.N, f.Vy, f.Vz];
        var up = b.Z > a.Z ? 1.0 : -1.0;
        return [.. Enumerable.Range(0, 3).Select(j => up * (local[0] * axes[0, j] + local[1] * axes[1, j] + local[2] * axes[2, j]))];
    }

    /// <summary>Pilar: barra mais em pé que deitada (o eixo a menos de ~45° da vertical).</summary>
    private static bool Column(Member m) => Math.Abs(m.End.Z - m.Start.Z) > 0.7 * m.Length;

    /// <summary>
    /// Pilares do modelo: as barras em pé que sobem dos apoios, em cadeia, e as que nascem numa viga com pelo menos
    /// <see cref="MinStorey"/>. Montante de treliça não é pilar.
    /// </summary>
    private static List<Member> Columns(StructuralModel model)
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
