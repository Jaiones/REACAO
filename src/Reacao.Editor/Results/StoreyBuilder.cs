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

    /// <summary>Cota da base e cotas dos pavimentos (<see cref="StoreyLevels.Of"/>).</summary>
    public static (double Base, IReadOnlyList<double> Levels) Levels(StructuralModel model) => StoreyLevels.Of(model);

    private sealed record Section(List<Node> Nodes, List<Member> Members, List<ShellElement> Shells, List<Member> Through, bool Frame);

    // Apoios do primeiro andar, também os acima da base mais funda (fundações em cotas diferentes): o corte do primeiro
    // andar passa por todos eles, senão só o pilar mais fundo entra em ΣN e ΣH e o γz, o B2 e o α saem errados.
    private static HashSet<int> LowSupports(StructuralModel model, IReadOnlyList<double> levels) =>
        model.Supports.Select(sp => sp.Node).Where(n => n.Z < levels[0] - Tolerance).Select(n => n.Id).ToHashSet();

    // O corte na base de cada andar; nulo quando algum não tem nó.
    private static List<Section>? Sections(StructuralModel model, IReadOnlyList<double> below, IReadOnlyList<double> levels)
    {
        var supportedIds = LowSupports(model, levels);
        var sections = new List<Section>();
        for (var i = 0; i < levels.Count; i++)
        {
            var zb = below[i];
            var cutNodes = model.Nodes.Where(n => Math.Abs(n.Z - zb) < Tolerance || i == 0 && supportedIds.Contains(n.Id)).ToList();
            // O andar e tudo acima dele, sem as barras e cascas deitadas no próprio pavimento de baixo.
            var members = model.Members.Where(m => Math.Min(m.Start.Z, m.End.Z) > zb - Tolerance && Math.Max(m.Start.Z, m.End.Z) > zb + Tolerance).ToList();
            var shells = model.Shells.Where(s => s.Nodes.All(n => n.Z > zb - Tolerance) && s.Nodes.Any(n => n.Z > zb + Tolerance)).ToList();
            if (cutNodes.Count == 0)
                return null;
            // Barras que atravessam o pavimento sem nó nele (pilar do galpão que passa pelo mezanino): a força que a parte
            // de baixo faz na de cima sai do esforço interno na cota do corte.
            var through = model.Members.Where(m => Math.Min(m.Start.Z, m.End.Z) < zb - Tolerance && Math.Max(m.Start.Z, m.End.Z) > zb + Tolerance).ToList();
            // Pórtico: o andar não tem diagonal (barra inclinada que nasce no pavimento de baixo); senão, contraventado.
            var braced = members.Any(m => Math.Min(m.Start.Z, m.End.Z) < zb + Tolerance && Inclined(m));
            // No corte só conta o que toca um nó dele: pedir as forças nodais do resto obrigava a recuperar, em cada combinação
            // P-Delta, todas as cascas e barras acima do pavimento (69 s na estabilidade de uma casa com 1 484 combinações).
            var cut = cutNodes.Select(n => n.Id).ToHashSet();
            sections.Add(new(cutNodes, [.. members.Where(m => cut.Contains(m.Start.Id) || cut.Contains(m.End.Id))],
                [.. shells.Where(s => s.Nodes.Any(n => cut.Contains(n.Id)))], through, !braced));
        }

        return sections;
    }

    // Força que passa pelo corte para o que está acima dele; nulo com resultado de outro motor.
    private static Resultant? Through(IResultState state, Section section, double z)
    {
        // As forças do estado de 1ª ordem são as da combinação.
        if (state is FirstOrderState first)
            state = first.Combined;
        Resultant r;
        try
        {
            r = state switch
            {
                AnalysisResult a => a.SectionCut(section.Nodes, section.Shells, section.Members),
                CombinedResult c => c.SectionCut(section.Nodes, section.Shells, section.Members),
                _ => throw new NotSupportedException(),
            };
        }
        catch (NotSupportedException)
        {
            return null;
        }

        foreach (var m in section.Through)
        {
            if (Across(state, m, z, inside: true) is { } g)
                r = new Resultant(r.Fx + g[0], r.Fy + g[1], r.Fz + g[2], r.Mx, r.My, r.Mz);
        }

        return r;
    }

    /// <summary>
    /// Carga vertical que entra em cada pavimento, de baixo para cima (kN): a força no corte da base do andar menos a do andar
    /// de cima, com o peso dos pilares do andar no pavimento de cima deles. Nulo sem pavimentos ou com resultado de outro motor.
    /// </summary>
    public static Func<IResultState, IReadOnlyList<double>?> VerticalLoads(StructuralModel model)
    {
        var (z0, levels) = Levels(model);
        var below = new[] { z0 }.Concat(levels).ToList();
        if (levels.Count == 0 || Sections(model, below, levels) is not { } sections)
            return _ => null;
        return state =>
        {
            var cuts = sections.Select((s, i) => Through(state, s, below[i])?.Fz).ToList();
            return cuts.Any(c => c is null) ? null : cuts.Select((c, i) => c!.Value - (i + 1 < cuts.Count ? cuts[i + 1]!.Value : 0)).ToList();
        };
    }

    /// <summary>
    /// Dados da combinação na direção global X (<paramref name="axis"/> = 0) ou Y (1), com o sentido trocado quando a
    /// força horizontal total é negativa (o γz e o B2 pedem forças positivas). Nulo sem pavimentos, sem força horizontal
    /// nessa direção ou com resultado de outro motor.
    /// </summary>
    public static StoreyInput? Build(StructuralModel model, IResultState state, int axis) => For(model, axis)(state);

    /// <summary>
    /// <see cref="Build"/> para muitas combinações do mesmo modelo: o que só depende da geometria (cortes, pilares e
    /// pórticos) é achado uma vez (um galpão com ponte rolante tem milhares de combinações). Pode ser chamada por várias
    /// threads e vale enquanto o modelo não mudar.
    /// </summary>
    public static Func<IResultState, StoreyInput?> For(StructuralModel model, int axis)
    {
        var (z0, levels) = Levels(model);
        if (levels.Count == 0)
            return _ => null;
        var below = new[] { z0 }.Concat(levels).ToList();
        if (Sections(model, below, levels) is not { } sections)
            return _ => null;
        var supportedIds = LowSupports(model, levels);

        // Pavimento rígido (laje plana ou diafragma): os nós andam juntos e vale a média. Sem ele (cobertura de galpão,
        // pórticos soltos) cada pórtico anda o seu: a média dos nós subestimaria o deslocamento do pórtico mais flexível
        // e daria γz e B2 contra a segurança; vale o maior deslocamento entre os topos de pilar da cota.
        var columns = StoreyLevels.Columns(model);
        var rigid = below.ToDictionary(z => z, z =>
            model.Shells.Any(sh => sh.Nodes.All(n => Math.Abs(n.Z - z) < Tolerance))
            || model.Diaphragms.Any(d => d.Nodes.Any(n => Math.Abs(n.Z - z) < Tolerance)));
        bool Rigid(double z) => rigid[z];
        var tops = below.ToDictionary(z => z, z => columns.Select(m => m.Start.Z > m.End.Z ? m.Start : m.End)
            .Where(n => Math.Abs(n.Z - z) < Tolerance).DistinctBy(n => n.Id).ToList());
        var nodesAt = below.ToDictionary(z => z, z => model.Nodes.Where(n => Math.Abs(n.Z - z) < Tolerance).ToList());
        // O pilar que desce de cada nó.
        var down = new Dictionary<int, Member>();
        foreach (var c in columns)
        {
            if (c.End.Z < c.Start.Z - Tolerance)
                down.TryAdd(c.Start.Id, c);
            if (c.Start.Z < c.End.Z - Tolerance)
                down.TryAdd(c.End.Id, c);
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
        var linesOf = frames.ToDictionary(y => y, y => lineTops.Where(t => Math.Abs(Perpendicular(t) - y) < FrameTolerance).ToList());
        var crossingAt = new Dictionary<(double, double), (List<Member> Members, bool Braced)>();
        foreach (var y in frames)
        {
            bool InFrame(Member m) => Math.Abs(Perpendicular(m.Start) - y) < FrameTolerance && Math.Abs(Perpendicular(m.End) - y) < FrameTolerance;
            foreach (var zb in below.Take(levels.Count))
            {
                var crossing = model.Members.Where(m => InFrame(m) && Math.Max(m.Start.Z, m.End.Z) > Math.Min(m.Start.Z, m.End.Z) + Tolerance
                    && (Math.Min(m.Start.Z, m.End.Z) < zb + Tolerance && Math.Max(m.Start.Z, m.End.Z) > zb + Tolerance
                        || zb == z0 && supportedIds.Contains((m.Start.Z < m.End.Z ? m.Start : m.End).Id))).ToList();
                crossingAt[(y, zb)] = (crossing, crossing.Any(m => Math.Min(m.Start.Z, m.End.Z) < zb + Tolerance && Inclined(m)));
            }
        }

        return Combination;

        StoreyInput? Combination(IResultState state)
        {
            var cuts = new List<(double N, double H, bool Frame)>();
            var across = 0.0;
            for (var i = 0; i < levels.Count; i++)
            {
                if (Through(state, sections[i], below[i]) is not { } r)
                    return null;
                cuts.Add((r.Fz, axis == 0 ? -r.Fx : -r.Fy, sections[i].Frame));
                if (i == 0)
                    across = axis == 0 ? r.Fy : r.Fx;
            }

            // Força horizontal que é só resíduo numérico da soma (combinação sem vento nessa direção) não conta: perto da
            // carga vertical ou da força na outra direção (o vento por faixas a 0° deixava 3·10⁻⁴ kN em Y contra 51 kN em X,
            // e o B2 recusava o andar "contra a força" pelo deslocamento de 3 μm).
            var sign = Math.Abs(cuts[0].H) > Math.Max(1e-8 * Math.Max(1, Math.Abs(cuts[0].N)), 1e-4 * Math.Abs(across)) ? Math.Sign(cuts[0].H) : 0;
            if (sign == 0)
                return null;
            double Level(double z) => !Rigid(z) && tops[z].Count > 0
                ? tops[z].Max(n => sign * Translation(state, n.Id, axis))
                : nodesAt[z].Select(n => Translation(state, n.Id, axis)).DefaultIfEmpty(0).Average() * sign;

            // Deslocamento do eixo do pilar na cota z, descendo pelos pilares a partir do topo (interpolado no trecho que
            // atravessa a cota sem nó).
            double? Foot(Node top, double z)
            {
                var node = top;
                while (node.Z > z + Tolerance)
                {
                    if (!down.TryGetValue(node.Id, out var m))
                        return supportedIds.Contains(node.Id) ? Translation(state, node.Id, axis) : null;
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
                var each = tops[below[i + 1]].Select(n => Foot(n, below[i]) is { } foot ? sign * (Translation(state, n.Id, axis) - foot) : (double?)null)
                    .Where(d => d is not null).Select(d => d!.Value).DefaultIfEmpty(mean).Max();
                return Math.Max(mean, each);
            }

            // Compressão e cortante (com o sinal da direção) que passam pelo corte na cota zb só pelas barras do pórtico y.
            (double N, double H, bool Braced) FrameCut(double y, double zb)
            {
                var (crossing, braced) = crossingAt[(y, zb)];
                double fz = 0, fh = 0;
                foreach (var m in crossing)
                {
                    // A barra que sobe de um apoio acima da base é cortada no pé.
                    if (Across(state, m, Math.Max(zb, Math.Min(m.StartPoint.Z, m.EndPoint.Z)), inside: false) is not { } g)
                        continue;
                    fz += g[2];
                    fh += axis == 0 ? -g[0] : -g[1];
                }

                return (fz, sign * fh, braced);
            }

            List<StoreyDrift> FrameDrifts(int i, double storeyShear)
            {
                var (zb, zt) = (below[i], below[i + 1]);
                var result = new List<StoreyDrift>();
                foreach (var y in frames)
                {
                    var (fz, fh, braced) = FrameCut(y, zb);

                    // Cada linha de pilares do pórtico que vai do corte até o pavimento de cima (também a que passa por ele
                    // sem nó), descida a partir do topo dela.
                    var each = linesOf[y].Where(t => t.Z > zt - Tolerance)
                        .Select(t => Foot(t, zt) is { } top && Foot(t, zb) is { } foot ? sign * (top - foot) : (double?)null)
                        .Where(d => d is not null).Select(d => d!.Value).ToList();
                    // Pórtico que quase não leva cortante no andar (o vento é de outro pórtico) fica de fora: dividir por ΣH ≈ 0
                    // daria um B2 sem sentido.
                    if (each.Count == 0 || !(fh > 0.01 * Math.Abs(storeyShear)))
                        continue;
                    result.Add(new StoreyDrift(zt - zb, each.Average(), Math.Max(0, fz), fh, braced ? 0 : Math.Max(0, fz)));
                }

                // Um pórtico para trás (torção) não governa e fica com Δh = 0; todos para trás é a carga vertical dominando a
                // 1ª ordem: o Δh negativo segue e a Sway recusa com o motivo, em vez de B2 = 1.
                return result.Count > 0 && result.All(d => d.Drift < -1e-9) ? result
                    : [.. result.Select(d => d with { Drift = Math.Max(0, d.Drift) })];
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
                    double? U(double z)
                    {
                        var at = linesOf[y].Where(t => t.Z > z - Tolerance).Select(t => Foot(t, z)).ToList();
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
                    // Deslocamento do andar contra a força (carga vertical dominando a 1ª ordem) não vira Δh = 0 e B2 = 1:
                    // a Sway recusa com o motivo, como o γz.
                    drifts.Add(new StoreyDrift(below[i + 1] - below[i], Drift(i) is var d && d > -1e-9 ? Math.Max(0, d) : d, Math.Max(0, n), sign * h, frame ? Math.Max(0, n) : 0));
            }

            if (FrameGammaZ() is { } governing)
                return new StoreyInput(governing.Storeys, drifts, levels[^1] - z0, governing.Top, cuts[0].N, sign * cuts[0].H);
            return new StoreyInput(storeys, drifts, levels[^1] - z0, u[^1], cuts[0].N, sign * cuts[0].H);
        }
    }

    /// <summary>
    /// Como <see cref="For(StructuralModel, int)"/>, para as combinações de um resultado, pelo nome e pelo estado. Com P-Delta
    /// (<see cref="ResultSet.SecondOrder"/>) o deslocamento da combinação já é de 2ª ordem, e o γz (NBR 6118, 15.5.3), o α e
    /// o B2 (NBR 8800, C.2.3) pedem o de 1ª: pavimentos e andares saem da soma dos casos lineares com os fatores da
    /// combinação (as forças seguem as da combinação), e cada andar leva também o deslocamento de 2ª ordem, para a razão
    /// u₂/u₁ medida (4.10.4.8). Sem algum caso nos resultados, fica como antes.
    /// </summary>
    public static Func<string, IResultState, StoreyInput?> For(ResultSet set, int axis)
    {
        ArgumentNullException.ThrowIfNull(set);
        if (set.Model is not { } model)
            return (_, _) => null;
        var build = For(model, axis);
        if (set.SecondOrder != true)
            return (_, state) => build(state);
        var cases = FirstOrderCases.GetValue(set, s => new(s));
        var combinations = model.Combinations.GroupBy(c => c.Name).ToDictionary(g => g.Key, g => g.First());
        var oneWay = AnalysisRunner.OneWay(model);
        return (name, state) =>
        {
            var second = build(state);
            if (second is null || !combinations.TryGetValue(name, out var c))
                return second;
            // Tirante que afrouxa não se soma: o caso isolado cai em mecanismo, e o B2 saía do deslocamento de 2ª ordem (1,91 no
            // prédio de vãos de 12 m, com u₂/u₁ abaixo de 1,10). A 1ª ordem dessas é a combinação inteira, resolvida como caso único.
            if (oneWay)
                return cases.Whole(name) is { } whole ? With(new FirstOrderState(state, [(whole, 1.0)])) : second;
            if (c.Terms.Select(t => cases.Of(model, t.Case)).ToList() is var terms && terms.Any(t => t is null))
                return second;
            return With(new FirstOrderState(state, [.. terms.Zip(c.Terms, (r, t) => (r!, t.Factor))]));

            StoreyInput With(FirstOrderState linear)
            {
                var first = build(linear);
                // As forças são as mesmas, e os andares também: a contagem diferente só viria de um estado sem forças.
                if (first is null || first.Drifts.Count != second.Drifts.Count)
                    return second;
                return first with { Drifts = [.. first.Drifts.Zip(second.Drifts, (a, b) => a with { SecondOrderDrift = b.Drift })] };
            }
        };
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ResultSet, CaseStates> FirstOrderCases = new();

    // Estado linear de cada caso do resultado, pelo nome. Os casos que só existem dentro das combinações (as forças nocionais
    // da imperfeição, "Imperfeição X (...)") são resolvidos uma vez por resultado, com uma fatoração só.
    // shortcut: com efeito construtivo, vale o caso guardado (o das etapas), não a diferença que o P-Delta soma.
    private sealed class CaseStates(ResultSet set)
    {
        private readonly Dictionary<string, IResultState> _stored = set.States.Where(s => s.Kind == ResultKind.Case && s.State is not null)
            .GroupBy(s => s.Name).ToDictionary(g => g.Key, g => g.First().State!);
        // Com a rigidez reduzida nas últimas, o u₁ da razão também é o do modelo reduzido (limites 1,13 e 1,55).
        private readonly Dictionary<string, LoadCase>? _reduced = set.Reduced?.Combinations.SelectMany(c => c.Terms).Select(t => t.Case)
            .GroupBy(c => c.Name).ToDictionary(g => g.Key, g => g.First());
        private readonly System.Collections.Concurrent.ConcurrentDictionary<LoadCase, Lazy<IResultState?>> _solved = new(ReferenceEqualityComparer.Instance);
        private readonly LinearStaticAnalysis.FactorCache _factors = new();

        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<IResultState?>> _whole = new(StringComparer.Ordinal);
        private readonly StructuralModel _model = set.Reduced ?? set.Model!;

        /// <summary>A combinação em 1ª ordem como caso único; nula se ela não tem solução.</summary>
        public IResultState? Whole(string combination) => _whole.GetOrAdd(combination, name => new(() =>
        {
            try
            {
                var c = _model.Combinations.First(c => c.Name == name);
                var r = CombinationAnalysis.RunAsSingleCase(_model, c, _factors);
                CombinationAnalysis.ShareCaseLoads(r, c);
                return r;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                return null;
            }
        })).Value;

        public IResultState? Of(StructuralModel model, LoadCase loadCase) =>
            _reduced is null && _stored.TryGetValue(loadCase.Name, out var s) ? s
            : _solved.GetOrAdd(loadCase, lc => new(() =>
            {
                try
                {
                    return _reduced is null ? LinearStaticAnalysis.Run(model, lc, _factors) : LinearStaticAnalysis.Run(set.Reduced!, _reduced[lc.Name], _factors);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    return null;
                }
            })).Value;
    }

    // Deslocamentos de 1ª ordem (soma dos casos com os fatores) e forças do estado da combinação.
    private sealed class FirstOrderState(IResultState combined, (IResultState State, double Factor)[] terms) : IResultState
    {
        public IResultState Combined => combined;

        public NodeDisplacement Displacement(int nodeId)
        {
            double ux = 0, uy = 0, uz = 0, rx = 0, ry = 0, rz = 0;
            foreach (var (state, f) in terms)
            {
                var d = state.Displacement(nodeId);
                (ux, uy, uz, rx, ry, rz) = (ux + f * d.Ux, uy + f * d.Uy, uz + f * d.Uz, rx + f * d.Rx, ry + f * d.Ry, rz + f * d.Rz);
            }

            return new NodeDisplacement(nodeId, ux, uy, uz, rx, ry, rz);
        }

        public SupportReaction Reaction(int nodeId) => combined.Reaction(nodeId);

        public InternalForces InternalForcesAt(int memberId, double x) => combined.InternalForcesAt(memberId, x);

        public ShellForces Shell(int shellId) => combined.Shell(shellId);
    }

    /// <summary>
    /// Carga vertical característica do primeiro andar para o α (NBR 6118, 15.5.2, N_k): a de cálculo
    /// (<see cref="StoreyInput.VerticalLoad"/>) vezes a razão entre a soma das reações verticais dos casos da combinação, cada
    /// um com fator 1, e a da combinação. Sem os casos nos resultados, a de cálculo (a favor da segurança).
    /// </summary>
    public static double CharacteristicVerticalLoad(StructuralModel model, StoreyInput input, string combination, IResultState combined,
        IReadOnlyDictionary<string, IResultState> cases)
    {
        var supports = model.Supports.Select(sp => sp.Node.Id).Distinct().ToList();
        double Vertical(IResultState state) => supports.Sum(id => state.Reaction(id).Fz);
        if (model.Combinations.FirstOrDefault(c => c.Name == combination) is not { } c || c.Terms.Any(t => !cases.ContainsKey(t.Case.Name)))
            return input.VerticalLoad;
        var design = Vertical(combined);
        var characteristic = c.Terms.Where(t => t.Factor > 0).Sum(t => Vertical(cases[t.Case.Name]));
        return design > 0 && characteristic > 0 ? input.VerticalLoad * Math.Min(1, characteristic / design) : input.VerticalLoad;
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
