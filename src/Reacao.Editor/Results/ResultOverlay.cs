using Reacao.Editor.Scene;
using Reacao.Solver;

namespace Reacao.Editor.Results;

/// <summary>Esforço mostrado nos diagramas das barras (eixos locais, convenção de <see cref="InternalForces"/>).</summary>
public enum DiagramQuantity
{
    None,
    N,
    Vy,
    Vz,
    T,
    My,
    Mz,
}

/// <summary>Diagrama de uma barra no mundo: eixo, curva (máximos na envoltória) e, na envoltória, a curva dos mínimos.</summary>
public sealed record DiagramShape(int MemberId, IReadOnlyList<Vec3> Base, IReadOnlyList<Vec3> Curve, IReadOnlyList<Vec3>? Lower,
    IReadOnlyList<(Vec3 At, double Value)> Labels)
{
    /// <summary>Valores da curva (máximos na envoltória), na mesma ordem dos pontos.</summary>
    public IReadOnlyList<double> Values { get; init; } = [];

    /// <summary>Valores da curva dos mínimos (só na envoltória).</summary>
    public IReadOnlyList<double>? LowerValues { get; init; }
}

/// <summary>Deformada de uma barra: eixo original (para a faixa da vista) e os pontos deslocados (ampliados).</summary>
public sealed record DeformedLine(int MemberId, Vec3 Start, Vec3 End, IReadOnlyList<Vec3> Points)
{
    /// <summary>Deslocamento real (m, sem o fator de exagero) em cada ponto, para a escala de cores e a sonda.</summary>
    public IReadOnlyList<Vec3> Displacements { get; init; } = [];
}

/// <summary>Reação de um apoio: força e momento (eixos globais).</summary>
/// <param name="MinForce">Na envoltória, o mínimo de cada componente (o arrancamento, por exemplo); nulo num estado só.</param>
/// <param name="MinMoment">Na envoltória, o mínimo de cada componente do momento; nulo num estado só.</param>
public sealed record ReactionShape(int NodeId, Vec3 At, Vec3 Force, Vec3 Moment, Vec3? MinForce = null, Vec3? MinMoment = null);

/// <summary>O que desenhar por cima do modelo para um estado de resultados, no mundo (a projeção é do FrameBuilder).</summary>
public sealed record ResultOverlay
{
    public IReadOnlyList<DeformedLine> Deformed { get; init; } = [];

    public IReadOnlyList<DiagramShape> Diagrams { get; init; } = [];

    public IReadOnlyList<ReactionShape> Reactions { get; init; } = [];

    /// <summary>Unidade do esforço dos diagramas ("kN" ou "kN·m").</summary>
    public string Unit { get; init; } = "";

    /// <summary>Maior deslocamento |u| da deformada (m): o topo da escala de cores.</summary>
    public double MaxDisplacement { get; init; }

    /// <summary>Mapa de cores das cascas (7.1c); nulo sem mapa.</summary>
    public ShellMap? Map { get; init; }
}

/// <summary>Valor extremo de um esforço no modelo.</summary>
public readonly record struct Extreme(double Value, int MemberId, double X, Vec3 At);

/// <summary>
/// Amostragem dos resultados para a tela: deformada pela linha elástica do motor (<c>DeflectionAt</c>), diagramas
/// pelos esforços em pontos da barra (<c>InternalForcesAt</c>), reações dos apoios e extremos. Os fatores de escala
/// são só de desenho (deformada a ~6 % e diagramas a ~8 % do tamanho do modelo).
/// </summary>
public static class ResultSampler
{
    public const int Divisions = 20;

    public static double Value(InternalForces f, DiagramQuantity q) => q switch
    {
        DiagramQuantity.N => f.N,
        DiagramQuantity.Vy => f.Vy,
        DiagramQuantity.Vz => f.Vz,
        DiagramQuantity.T => f.T,
        DiagramQuantity.My => f.My,
        DiagramQuantity.Mz => f.Mz,
        _ => 0,
    };

    public static string UnitOf(DiagramQuantity q) => q is DiagramQuantity.My or DiagramQuantity.Mz or DiagramQuantity.T ? "kN·m" : "kN";

    /// <summary>
    /// Direção em que o valor positivo é desenhado. Momentos do lado tracionado: My positivo traciona −z local, então
    /// vai para −z; Mz positivo traciona −y, vai para −y. Cortantes e normal: no sentido do eixo local.
    /// </summary>
    public static Vec3 PlotDirection(SceneMember m, DiagramQuantity q) => q switch
    {
        DiagramQuantity.My => -m.LocalZ,
        DiagramQuantity.Mz => -m.LocalY,
        DiagramQuantity.Vy => m.LocalY,
        _ => m.LocalZ,
    };

    private static double Size(SceneModel scene) => Math.Max(scene.Bounds.IsEmpty ? 1 : scene.Bounds.Size.Length, 1e-6);

    /// <summary>Esforços na posição x (m) da barra; na envoltória, máximos e mínimos.</summary>
    public static (InternalForces Max, InternalForces Min)? ForcesAt(ResultState state, int memberId, double x)
    {
        try
        {
            (memberId, x) = state.Locate(memberId, x);
            if (state.Envelope is { } env)
                return env.InternalForcesAt(memberId, x);
            var f = state.State!.InternalForcesAt(memberId, x);
            return (f, f);
        }
        catch (Exception e) when (e is KeyNotFoundException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>
    /// Maior deslocamento de translação (m) entre os nós e os pontos de um quarto, do meio e de três quartos das
    /// barras, para a escala automática da deformada (numa viga biapoiada os nós não se movem).
    /// </summary>
    public static double MaxTranslation(SceneModel scene, ResultState state)
    {
        if (state.State is not { } s)
            return 0;
        var max = 0.0;
        foreach (var n in scene.Nodes)
        {
            try
            {
                var d = s.Displacement(n.Id);
                max = Math.Max(max, Math.Sqrt(d.Ux * d.Ux + d.Uy * d.Uy + d.Uz * d.Uz));
            }
            catch (KeyNotFoundException)
            {
            }
        }

        WarmElasticLines(scene, state);
        foreach (var m in scene.Members)
        {
            if (Displacements(state, m.Id, (m.End - m.Start).Length) is not { } us)
                continue;
            foreach (var i in new[] { DeformedSamples / 4, DeformedSamples / 2, 3 * DeformedSamples / 4 })
                max = Math.Max(max, us[i].Length);
        }

        return max;
    }

    /// <summary>Fator de ampliação que leva o maior deslocamento a ~6 % do tamanho do modelo.</summary>
    public static double AutoDeformedScale(SceneModel scene, ResultState state)
    {
        var u = MaxTranslation(scene, state);
        return u > 1e-12 ? 0.06 * Size(scene) / u : 1;
    }

    /// <summary>Pontos da deformada por barra (divisões + 1).</summary>
    public const int DeformedSamples = 20;

    /// <summary>Deslocamento global (m) num ponto da barra, a x metros do início; nulo sem resultado.</summary>
    public static Vec3? DisplacementAt(ResultState state, int memberId, double x)
    {
        if (state.State is null)
            return null;
        try
        {
            return DeflectionAt(state, memberId, x);
        }
        catch (Exception e) when (e is KeyNotFoundException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    private static Vec3? DeflectionAt(ResultState state, int memberId, double x)
    {
        (memberId, x) = state.Locate(memberId, x);
        return DeflectionAt(state.State!, memberId, x);
    }

    private static Vec3? DeflectionAt(IResultState s, int memberId, double x) => s switch
    {
        AnalysisResult r => Of(r.DeflectionAt(memberId, x)),
        CombinedResult r => Of(r.DeflectionAt(memberId, x)),
        ModeShapeState m => m.At(memberId, x) is var (ux, uy, uz) ? new Vec3(ux, uy, uz) : null,
        _ => null,
    };

    private static Vec3 Of(MemberPointDisplacement p) => new(p.Ux, p.Uy, p.Uz);

    // A linha elástica custa centenas de avaliações de esforço por ponto e não depende do fator de exagero, do
    // diagrama nem das reações: fica guardada por estado (some com ele) para não ser refeita a cada opção da tela.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IResultState,
        System.Collections.Concurrent.ConcurrentDictionary<(int, double), Vec3[]?>> ElasticLines = new();

    /// <summary>Deslocamentos reais (m) nos <see cref="DeformedSamples"/> + 1 pontos da barra; nulo sem resultado.</summary>
    internal static Vec3[]? Displacements(ResultState state, int memberId, double length) =>
        ElasticLines.GetOrCreateValue(state.State!).GetOrAdd((memberId, length), _ => ElasticLine(state, memberId, length));

    /// <summary>O mesmo de <see cref="Displacements"/>, sem guardar (a verificação passa por milhares de combinações uma vez só).</summary>
    internal static Vec3[]? ElasticLine(ResultState state, int memberId, double length)
    {
        if (state.State is null)
            return null;
        var us = new Vec3[DeformedSamples + 1];
        try
        {
            // Os pontos de cada trecho calculado de uma vez (a integral até a ponta do trecho sai uma vez só).
            // A posição cresce ao longo da barra: os pontos de um trecho são seguidos.
            var located = new (int Member, double X)[DeformedSamples + 1];
            for (var i = 0; i < located.Length; i++)
                located[i] = state.Locate(memberId, length * i / DeformedSamples);
            for (int from = 0, to; from < located.Length; from = to)
            {
                var piece = located[from].Member;
                for (to = from + 1; to < located.Length && located[to].Member == piece; to++)
                {
                }

                var xs = new double[to - from];
                for (var i = from; i < to; i++)
                    xs[i - from] = located[i].X;
                IReadOnlyList<MemberPointDisplacement>? along = state.State switch
                {
                    AnalysisResult r => r.DeflectionsAlong(piece, xs),
                    CombinedResult r => r.DeflectionsAlong(piece, xs),
                    _ => null,
                };
                for (var i = from; i < to; i++)
                    us[i] = along is not null ? Of(along[i - from]) : DeflectionAt(state.State!, piece, located[i].X) ?? Vec3.Zero;
            }
        }
        catch (Exception e) when (e is KeyNotFoundException or ArgumentException or InvalidOperationException)
        {
            return null;
        }

        return us;
    }

    /// <summary>
    /// Calcula de uma vez, em paralelo, as linhas elásticas que faltam do estado: barra a barra, a primeira vista de um caso
    /// num modelo com milhares de barras travava a janela por segundos. As contas só leem o resultado.
    /// </summary>
    private static void WarmElasticLines(SceneModel scene, ResultState state)
    {
        if (state.State is not { } s)
            return;
        var cache = ElasticLines.GetOrCreateValue(s);
        var missing = scene.Members.Where(m => !cache.ContainsKey((m.Id, (m.End - m.Start).Length))).ToList();
        if (missing.Count > 1)
            Parallel.ForEach(missing, m => Displacements(state, m.Id, (m.End - m.Start).Length));
    }

    /// <summary>Monta o desenho do estado: deformada (fator dado; zero = sem deformada), diagrama e reações.</summary>
    public static ResultOverlay Build(SceneModel scene, ResultState state, double deformedScale, DiagramQuantity quantity, bool reactions,
        double diagramScale = double.NaN)
    {
        var deformed = new List<DeformedLine>();
        if (deformedScale != 0 && state.State is { } s)
        {
            WarmElasticLines(scene, state);
            foreach (var m in scene.Members)
            {
                // 21 pontos por barra: a cor muda ao longo da barra sem degraus visíveis.
                const int n = DeformedSamples;
                if (Displacements(state, m.Id, (m.End - m.Start).Length) is not { } us)
                    continue;
                var pts = new Vec3[n + 1];
                for (var i = 0; i <= n; i++)
                    pts[i] = m.Start + (m.End - m.Start) * ((double)i / n) + us[i] * deformedScale;
                deformed.Add(new DeformedLine(m.Id, m.Start, m.End, pts) { Displacements = us });
            }
        }

        var diagrams = quantity == DiagramQuantity.None ? [] : Diagrams(scene, state, quantity, diagramScale);
        var reactionShapes = reactions ? Reactions(scene, state) : [];
        var maxU = deformed.SelectMany(d => d.Displacements).Select(u => u.Length).DefaultIfEmpty(0).Max();
        return new ResultOverlay
        {
            Deformed = deformed, Diagrams = diagrams, Reactions = reactionShapes, Unit = UnitOf(quantity), MaxDisplacement = maxU,
        };
    }

    /// <summary>
    /// Seções lidas na barra (m): as igualmente espaçadas e as de mudança do carregamento (antes e logo depois), onde
    /// caem o pico do momento sob carga concentrada e o salto do cortante.
    /// </summary>
    public static double[] Stations(ResultState state, SceneMember m)
    {
        var length = (m.End - m.Start).Length;
        var stations = new SortedSet<double>(Enumerable.Range(0, Divisions + 1).Select(i => length * i / Divisions));
        foreach (var b in state.LoadBreakpoints(m.Id))
        {
            if (b > 0 && b < length)
            {
                stations.Add(b);
                stations.Add(Math.Min(length, b + 1e-9 * length));
            }
        }

        return stations.ToArray();
    }

    /// <summary>Amostra o esforço de todas as barras: (barra, posições, máximos, mínimos).</summary>
    public static IReadOnlyList<(SceneMember Member, double[] X, double[] Max, double[] Min)> Sample(SceneModel scene, ResultState state, DiagramQuantity q)
    {
        var list = new List<(SceneMember, double[], double[], double[])>();
        foreach (var m in scene.Members)
        {
            var xs = Stations(state, m);
            var max = new double[xs.Length];
            var min = new double[xs.Length];
            var ok = true;
            for (var i = 0; i < xs.Length; i++)
            {
                if (ForcesAt(state, m.Id, xs[i]) is not { } f)
                {
                    ok = false;
                    break;
                }

                max[i] = Value(f.Max, q);
                min[i] = Value(f.Min, q);
            }

            if (ok)
                list.Add((m, xs, max, min));
        }

        return list;
    }

    private static IReadOnlyList<DiagramShape> Diagrams(SceneModel scene, ResultState state, DiagramQuantity q, double scale)
    {
        var samples = Sample(scene, state, q);
        var peak = samples.SelectMany(s => s.Max.Concat(s.Min)).Select(Math.Abs).DefaultIfEmpty(0).Max();
        if (double.IsNaN(scale))
            scale = peak > 1e-12 ? 0.08 * Size(scene) / peak : 0;
        var shapes = new List<DiagramShape>();
        foreach (var (m, xs, max, min) in samples)
        {
            var axis = (m.End - m.Start).Normalized();
            var dir = PlotDirection(m, q);
            var baseLine = xs.Select(x => m.Start + axis * x).ToList();
            var upper = baseLine.Select((p, i) => p + dir * (max[i] * scale)).ToList();
            var lower = state.IsEnvelope ? baseLine.Select((p, i) => p + dir * (min[i] * scale)).ToList() : null;

            // Um rótulo por barra, no maior valor absoluto, e só se ele for relevante (≥ 5 % do maior do modelo),
            // para o desenho não virar uma nuvem de números; a sonda dá o valor em qualquer ponto.
            var labels = new List<(Vec3, double)>();
            var top = Enumerable.Range(0, xs.Length).OrderByDescending(i => Math.Abs(max[i])).First();
            var (xTop, vTop) = Refine(state, m.Id, q, xs, max, top, upper: true, (v, best) => Math.Abs(v) > Math.Abs(best));
            if (Math.Abs(vTop) >= peak * 0.05)
                labels.Add((m.Start + axis * xTop + dir * (vTop * scale), vTop));
            if (state.IsEnvelope)
            {
                var low = Enumerable.Range(0, xs.Length).OrderBy(i => min[i]).First();
                var (xLow, vLow) = Refine(state, m.Id, q, xs, min, low, upper: false, (v, best) => v < best);
                if (vLow < 0 && Math.Abs(vLow) >= peak * 0.05)
                    labels.Add((m.Start + axis * xLow + dir * (vLow * scale), vLow));
            }

            shapes.Add(new DiagramShape(m.Id, baseLine, upper, lower, labels) { Values = max, LowerValues = state.IsEnvelope ? min : null });
        }

        return shapes;
    }

    private static IReadOnlyList<ReactionShape> Reactions(SceneModel scene, ResultState state)
    {
        var list = new List<ReactionShape>();
        foreach (var s in scene.Supports)
        {
            try
            {
                if (state.Envelope is { } env)
                {
                    var (hi, lo) = env.Reaction(s.NodeId);
                    list.Add(new ReactionShape(s.NodeId, s.Position, new Vec3(hi.Fx, hi.Fy, hi.Fz), new Vec3(hi.Mx, hi.My, hi.Mz),
                        new Vec3(lo.Fx, lo.Fy, lo.Fz), new Vec3(lo.Mx, lo.My, lo.Mz)));
                }
                else
                {
                    var r = state.State!.Reaction(s.NodeId);
                    list.Add(new ReactionShape(s.NodeId, s.Position, new Vec3(r.Fx, r.Fy, r.Fz), new Vec3(r.Mx, r.My, r.Mz)));
                }
            }
            catch (KeyNotFoundException)
            {
            }
        }

        return list;
    }

    /// <summary>
    /// Pico entre seções da malha: vértice da parábola pelas seções vizinhas de <paramref name="i"/>, lido de novo no
    /// motor e aceito só se for melhor que a seção. Sob carga distribuída parcial o vértice cai, em geral, fora da malha
    /// (até q·L²/3200 abaixo); vale para caso, combinação e envoltória, como <c>AnalysisResult.Extremes</c> do motor.
    /// </summary>
    private static (double X, double Value) Refine(ResultState state, int memberId, DiagramQuantity q, double[] xs, double[] ys, int i,
        bool upper, Func<double, double, bool> better)
    {
        var best = (X: xs[i], Value: ys[i]);
        if (i == 0 || i == xs.Length - 1)
            return best;
        double x0 = xs[i - 1], x1 = xs[i], x2 = xs[i + 1], y0 = ys[i - 1], y1 = ys[i], y2 = ys[i + 1];
        var denominator = (x0 - x1) * (x0 - x2) * (x1 - x2);
        if (denominator == 0)
            return best;
        var a = (x2 * (y1 - y0) + x1 * (y0 - y2) + x0 * (y2 - y1)) / denominator;
        var b = (x2 * x2 * (y0 - y1) + x1 * x1 * (y2 - y0) + x0 * x0 * (y1 - y2)) / denominator;
        if (a == 0)
            return best;
        var vertex = -b / (2 * a);
        if (vertex <= x0 || vertex >= x2 || ForcesAt(state, memberId, vertex) is not { } f)
            return best;
        var v = Value(upper ? f.Max : f.Min, q);
        return better(v, best.Value) ? (vertex, v) : best;
    }

    /// <summary>Máximo e mínimo do esforço no modelo, com a barra e a posição (para a ferramenta Extremos).</summary>
    public static (Extreme Max, Extreme Min)? Extremes(SceneModel scene, ResultState state, DiagramQuantity q)
    {
        Extreme? max = null, min = null;
        foreach (var (m, xs, hi, lo) in Sample(scene, state, q))
        {
            var axis = (m.End - m.Start).Normalized();
            var (xHi, vHi) = Refine(state, m.Id, q, xs, hi, Array.IndexOf(hi, hi.Max()), upper: true, (v, best) => v > best);
            var (xLo, vLo) = Refine(state, m.Id, q, xs, lo, Array.IndexOf(lo, lo.Min()), upper: false, (v, best) => v < best);
            if (max is null || vHi > max.Value.Value)
                max = new Extreme(vHi, m.Id, xHi, m.Start + axis * xHi);
            if (min is null || vLo < min.Value.Value)
                min = new Extreme(vLo, m.Id, xLo, m.Start + axis * xLo);
        }

        return max is null ? null : (max.Value, min!.Value);
    }
}
