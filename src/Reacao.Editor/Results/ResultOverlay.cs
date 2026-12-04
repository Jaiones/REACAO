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
public sealed record ReactionShape(int NodeId, Vec3 At, Vec3 Force, Vec3 Moment);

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

        foreach (var m in scene.Members)
        {
            var length = (m.End - m.Start).Length;
            foreach (var t in new[] { 0.25, 0.5, 0.75 })
            {
                try
                {
                    if (DeflectionAt(s, m.Id, length * t) is { } u)
                        max = Math.Max(max, u.Length);
                }
                catch (Exception e) when (e is KeyNotFoundException or ArgumentException or InvalidOperationException)
                {
                }
            }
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
        if (state.State is not { } s)
            return null;
        try
        {
            return DeflectionAt(s, memberId, x);
        }
        catch (Exception e) when (e is KeyNotFoundException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    private static Vec3? DeflectionAt(IResultState s, int memberId, double x) => s switch
    {
        AnalysisResult r => Of(r.DeflectionAt(memberId, x)),
        CombinedResult r => Of(r.DeflectionAt(memberId, x)),
        _ => null,
    };

    private static Vec3 Of(MemberPointDisplacement p) => new(p.Ux, p.Uy, p.Uz);

    /// <summary>Monta o desenho do estado: deformada (fator dado; zero = sem deformada), diagrama e reações.</summary>
    public static ResultOverlay Build(SceneModel scene, ResultState state, double deformedScale, DiagramQuantity quantity, bool reactions,
        double diagramScale = double.NaN)
    {
        var deformed = new List<DeformedLine>();
        if (deformedScale > 0 && state.State is { } s)
        {
            foreach (var m in scene.Members)
            {
                var length = (m.End - m.Start).Length;
                // 21 pontos por barra: a cor muda ao longo da barra sem degraus visíveis.
                const int n = DeformedSamples;
                var pts = new List<Vec3>(n + 1);
                var us = new List<Vec3>(n + 1);
                for (var i = 0; i <= n; i++)
                {
                    var x = length * i / n;
                    try
                    {
                        var u = DeflectionAt(s, m.Id, x) ?? Vec3.Zero;
                        pts.Add(m.Start + (m.End - m.Start) * ((double)i / n) + u * deformedScale);
                        us.Add(u);
                    }
                    catch (Exception e) when (e is KeyNotFoundException or ArgumentException or InvalidOperationException)
                    {
                        pts.Clear();
                        us.Clear();
                        break;
                    }
                }

                if (pts.Count > 1)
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

    /// <summary>Amostra o esforço de todas as barras: (barra, posições, máximos, mínimos).</summary>
    public static IReadOnlyList<(SceneMember Member, double[] X, double[] Max, double[] Min)> Sample(SceneModel scene, ResultState state, DiagramQuantity q)
    {
        var list = new List<(SceneMember, double[], double[], double[])>();
        foreach (var m in scene.Members)
        {
            var length = (m.End - m.Start).Length;
            var xs = new double[Divisions + 1];
            var max = new double[Divisions + 1];
            var min = new double[Divisions + 1];
            var ok = true;
            for (var i = 0; i <= Divisions; i++)
            {
                xs[i] = length * i / Divisions;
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
            if (Math.Abs(max[top]) >= peak * 0.05)
                labels.Add((upper[top], max[top]));
            if (state.IsEnvelope)
            {
                var low = Enumerable.Range(0, xs.Length).OrderBy(i => min[i]).First();
                if (min[low] < 0 && Math.Abs(min[low]) >= peak * 0.05)
                    labels.Add((lower![low], min[low]));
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
                var r = state.Envelope is { } env ? env.Reaction(s.NodeId).Max : state.State!.Reaction(s.NodeId);
                list.Add(new ReactionShape(s.NodeId, s.Position, new Vec3(r.Fx, r.Fy, r.Fz), new Vec3(r.Mx, r.My, r.Mz)));
            }
            catch (KeyNotFoundException)
            {
            }
        }

        return list;
    }

    /// <summary>Máximo e mínimo do esforço no modelo, com a barra e a posição (para a ferramenta Extremos).</summary>
    public static (Extreme Max, Extreme Min)? Extremes(SceneModel scene, ResultState state, DiagramQuantity q)
    {
        Extreme? max = null, min = null;
        foreach (var (m, xs, hi, lo) in Sample(scene, state, q))
        {
            var axis = (m.End - m.Start).Normalized();
            for (var i = 0; i < xs.Length; i++)
            {
                if (max is null || hi[i] > max.Value.Value)
                    max = new Extreme(hi[i], m.Id, xs[i], m.Start + axis * xs[i]);
                if (min is null || lo[i] < min.Value.Value)
                    min = new Extreme(lo[i], m.Id, xs[i], m.Start + axis * xs[i]);
            }
        }

        return max is null ? null : (max.Value, min!.Value);
    }
}
