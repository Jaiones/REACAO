using Reacao.Core.Model;

namespace Reacao.Solver;

/// <summary>Resultado de uma análise estática (linear ou de 2ª ordem) para um caso de carga.</summary>
public sealed class AnalysisResult
{
    private readonly IReadOnlyDictionary<int, NodeDisplacement> _displacements;
    private readonly IReadOnlyDictionary<int, SupportReaction> _reactions;
    private readonly IReadOnlyDictionary<int, MemberEndForces> _endForces;
    private readonly IReadOnlyDictionary<int, LocalLoadSet> _loads;
    private readonly IReadOnlyDictionary<int, Resultant> _foundationReactions;
    private readonly StructuralModel _model;

    internal AnalysisResult(
        string loadCaseName,
        IReadOnlyDictionary<int, NodeDisplacement> displacements,
        IReadOnlyDictionary<int, SupportReaction> reactions,
        IReadOnlyDictionary<int, MemberEndForces> endForces,
        IReadOnlyDictionary<int, LocalLoadSet> loads,
        IReadOnlyDictionary<int, Resultant> foundationReactions,
        StructuralModel model,
        EquilibriumCheck equilibrium,
        IReadOnlyList<string> notes)
    {
        LoadCaseName = loadCaseName;
        _displacements = displacements;
        _reactions = reactions;
        _endForces = endForces;
        _loads = loads;
        _foundationReactions = foundationReactions;
        _model = model;
        Equilibrium = equilibrium;
        Notes = notes;
    }

    /// <summary>Cópia do resultado com outra lista de observações.</summary>
    internal AnalysisResult WithNotes(IReadOnlyList<string> notes) => new(
        LoadCaseName, _displacements, _reactions, _endForces, _loads, _foundationReactions, _model, Equilibrium, notes)
    {
        SecondOrder = SecondOrder,
        NodeForces = NodeForces,
        ConnectionJumps = ConnectionJumps,
        ShellResults = ShellResults,
    };

    internal IReadOnlyDictionary<int, ShellForces> ShellResults { get; init; } = new Dictionary<int, ShellForces>();

    /// <summary>Esforços no centro de um elemento de casca, nos eixos locais dele.</summary>
    public ShellForces Shell(int shellId) => ShellResults[shellId];

    /// <summary>Forças que os nós exercem sobre cada barra (12 valores, eixos globais, aplicadas nos nós).</summary>
    internal IReadOnlyDictionary<int, double[]> NodeForces { get; init; } = new Dictionary<int, double[]>();

    /// <summary>Deslocamento relativo nas ligações (lado da barra menos lado do nó), em eixos locais, por barra.</summary>
    internal IReadOnlyDictionary<int, double[]> ConnectionJumps { get; init; } = new Dictionary<int, double[]>();

    /// <summary>
    /// Análise de 2ª ordem: esforço normal usado na rigidez geométrica e deslocamentos locais das extremidades de
    /// cada barra, para incluir o momento N·δ nos esforços ao longo da barra.
    /// </summary>
    internal IReadOnlyDictionary<int, (double Axial, double[] Ends)>? SecondOrder { get; init; }

    public string LoadCaseName { get; }

    /// <summary>Conferência Σ cargas + Σ reações = 0 (forças e momentos em torno da origem).</summary>
    public EquilibriumCheck Equilibrium { get; }

    /// <summary>Avisos do modelo e observações do cálculo.</summary>
    public IReadOnlyList<string> Notes { get; }

    public IEnumerable<NodeDisplacement> Displacements => _displacements.Values;
    public IEnumerable<SupportReaction> Reactions => _reactions.Values;
    public IEnumerable<MemberEndForces> EndForces => _endForces.Values;

    public NodeDisplacement Displacement(int nodeId) => _displacements[nodeId];

    public SupportReaction Reaction(int nodeId) => _reactions[nodeId];

    public MemberEndForces MemberEnd(int memberId) => _endForces[memberId];

    /// <summary>
    /// Resultante da reação da base elástica sobre a barra (eixos globais, momentos em torno da origem).
    /// Nula para barras sem base elástica. Já está incluída nas reações da conferência de equilíbrio.
    /// </summary>
    public Resultant FoundationReaction(int memberId) =>
        _foundationReactions.TryGetValue(memberId, out var r) ? r : new Resultant(0, 0, 0, 0, 0, 0);

    /// <summary>
    /// Esforços internos a uma distância <paramref name="x"/> da extremidade inicial da barra
    /// (convenção em <see cref="InternalForces"/>), pelo equilíbrio do trecho entre a extremidade inicial e a seção.
    /// Numa seção com carga ou momento concentrado, devolve o valor imediatamente antes da carga.
    /// Em barra sobre base elástica, a reação da base entra como carga distribuída, linear entre 33 pontos da barra.
    /// </summary>
    public InternalForces InternalForcesAt(int memberId, double x)
    {
        var m = _model.GetMember(memberId);
        if (x < 0 || x > m.Length * (1 + 1e-12))
        {
            throw new ArgumentOutOfRangeException(nameof(x), "A seção precisa estar dentro da barra.");
        }

        var e = _endForces[memberId];
        var b = _loads.TryGetValue(memberId, out var loads) ? loads.Before(x) : new double[6];

        // Resultante de tudo que atua à esquerda da seção, com momentos em relação à seção:
        // (−x, 0, 0) × F_I = (0, x·Fz, −x·Fy).
        var fx = e.FxI + b[0];
        var fy = e.FyI + b[1];
        var fz = e.FzI + b[2];
        var mx = e.MxI + b[3];
        var my = e.MyI + x * e.FzI + b[4];
        var mz = e.MzI - x * e.FyI + b[5];
        if (SecondOrder is not null && SecondOrder.TryGetValue(memberId, out var second))
        {
            // 2ª ordem: o esforço normal ganha braço com o deslocamento transversal da seção em relação à
            // extremidade inicial. A deformada entre as extremidades é a cúbica das funções de forma.
            var (dv, dw) = Deflection(second.Ends, m.Length, x);
            my += second.Axial * dw;
            mz -= second.Axial * dv;
        }

        return new InternalForces(x, -fx, fy, fz, -mx, my, -mz);
    }

    /// <summary>
    /// Maior e menor valor de cada esforço ao longo da barra, com a seção onde ocorrem. Procura nas seções de carga
    /// concentrada (antes e depois), nas extremidades e, entre elas, numa malha fina refinada por interpolação
    /// parabólica (o momento sob carga distribuída linear é um polinômio de 3º grau em cada trecho).
    /// </summary>
    public (InternalForces Max, InternalForces Min, IReadOnlyDictionary<string, (double X, double Value)> MaxAt,
        IReadOnlyDictionary<string, (double X, double Value)> MinAt) Extremes(int memberId, int divisions = 200)
    {
        var length = _model.GetMember(memberId).Length;
        var stations = new SortedSet<double>();
        for (var i = 0; i <= divisions; i++)
        {
            stations.Add(length * i / divisions);
        }

        if (_loads.TryGetValue(memberId, out var loads))
        {
            foreach (var b in loads.Breakpoints)
            {
                if (b > 0 && b < length)
                {
                    stations.Add(b);
                    stations.Add(Math.Min(length, b + 1e-9 * length));
                }
            }
        }

        var xs = stations.ToArray();
        var samples = xs.Select(x => InternalForcesAt(memberId, x)).ToArray();
        string[] names = { "N", "Vy", "Vz", "T", "My", "Mz" };
        Func<InternalForces, double>[] pick = { f => f.N, f => f.Vy, f => f.Vz, f => f.T, f => f.My, f => f.Mz };
        var maxAt = new Dictionary<string, (double, double)>();
        var minAt = new Dictionary<string, (double, double)>();
        for (var c = 0; c < 6; c++)
        {
            var best = (X: xs[0], Value: pick[c](samples[0]));
            var worst = best;
            for (var i = 0; i < xs.Length; i++)
            {
                var v = pick[c](samples[i]);
                if (v > best.Value) best = (xs[i], v);
                if (v < worst.Value) worst = (xs[i], v);
                if (i == 0 || i == xs.Length - 1)
                {
                    continue;
                }

                // Vértice da parábola pelos três pontos vizinhos.
                double x0 = xs[i - 1], x1 = xs[i], x2 = xs[i + 1];
                double y0 = pick[c](samples[i - 1]), y2 = pick[c](samples[i + 1]);
                var denominator = (x0 - x1) * (x0 - x2) * (x1 - x2);
                if (denominator == 0)
                {
                    continue;
                }

                var a = (x2 * (v - y0) + x1 * (y0 - y2) + x0 * (y2 - v)) / denominator;
                var b = (x2 * x2 * (y0 - v) + x1 * x1 * (y2 - y0) + x0 * x0 * (v - y2)) / denominator;
                if (a == 0)
                {
                    continue;
                }

                var vertex = -b / (2 * a);
                if (vertex > x0 && vertex < x2)
                {
                    var value = pick[c](InternalForcesAt(memberId, vertex));
                    if (value > best.Value) best = (vertex, value);
                    if (value < worst.Value) worst = (vertex, value);
                }
            }

            maxAt[names[c]] = best;
            minAt[names[c]] = worst;
        }

        InternalForces Pack(Dictionary<string, (double X, double Value)> d) => new(
            double.NaN, d["N"].Value, d["Vy"].Value, d["Vz"].Value, d["T"].Value, d["My"].Value, d["Mz"].Value);
        return (Pack(maxAt), Pack(minAt), maxAt, minAt);
    }

    /// <summary>
    /// Deslocamentos transversais locais da seção em relação à extremidade inicial (interpolação cúbica de Hermite
    /// com v′ = θz e w′ = −θy).
    /// </summary>
    private static (double V, double W) Deflection(double[] d, double length, double x)
    {
        var t = x / length;
        var h2 = length * (t - 2 * t * t + t * t * t);
        var h3 = 3 * t * t - 2 * t * t * t;
        var h4 = length * (t * t * t - t * t);
        var v = h2 * d[5] + h3 * (d[7] - d[1]) + h4 * d[11];
        var w = -h2 * d[4] + h3 * (d[8] - d[2]) - h4 * d[10];
        return (v, w);
    }

    /// <summary>Diagrama com <paramref name="divisions"/> + 1 seções igualmente espaçadas.</summary>
    public IReadOnlyList<InternalForces> Diagram(int memberId, int divisions = 20)
    {
        var length = _model.GetMember(memberId).Length;
        return Enumerable.Range(0, divisions + 1)
            .Select(i => InternalForcesAt(memberId, length * i / divisions))
            .ToList();
    }
}
