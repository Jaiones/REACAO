using Reacao.Core.Model;

namespace Reacao.Solver;

/// <summary>Resultado de uma análise estática linear para um caso de carga.</summary>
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

        return new InternalForces(x, -fx, fy, fz, -mx, my, -mz);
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
