using Reacao.Core.Model;

namespace Reacao.Solver.Frame2D;

/// <summary>Resultado de uma análise estática linear para um caso de carga.</summary>
public sealed class AnalysisResult
{
    private readonly IReadOnlyDictionary<int, NodeDisplacement> _displacements;
    private readonly IReadOnlyDictionary<int, SupportReaction> _reactions;
    private readonly IReadOnlyDictionary<int, MemberEndForces> _endForces;
    private readonly IReadOnlyDictionary<int, LocalMemberLoads> _loads;
    private readonly StructuralModel _model;

    internal AnalysisResult(
        string loadCaseName,
        IReadOnlyDictionary<int, NodeDisplacement> displacements,
        IReadOnlyDictionary<int, SupportReaction> reactions,
        IReadOnlyDictionary<int, MemberEndForces> endForces,
        IReadOnlyDictionary<int, LocalMemberLoads> loads,
        StructuralModel model,
        EquilibriumCheck equilibrium,
        IReadOnlyList<string> notes)
    {
        LoadCaseName = loadCaseName;
        _displacements = displacements;
        _reactions = reactions;
        _endForces = endForces;
        _loads = loads;
        _model = model;
        Equilibrium = equilibrium;
        Notes = notes;
    }

    public string LoadCaseName { get; }

    /// <summary>Conferência Σ cargas + Σ reações = 0.</summary>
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
    /// Esforços internos N, V e M a uma distância <paramref name="x"/> do nó inicial
    /// (convenção de engenharia, ver <see cref="InternalForces"/>).
    /// Calculados pelo equilíbrio do trecho entre o nó inicial e a seção.
    /// </summary>
    public InternalForces InternalForcesAt(int memberId, double x)
    {
        var m = _model.GetMember(memberId);
        if (x < 0 || x > m.Length * (1 + 1e-12))
        {
            throw new ArgumentOutOfRangeException(nameof(x), "A seção precisa estar dentro da barra.");
        }

        var e = _endForces[memberId];
        var loads = _loads.TryGetValue(memberId, out var l) ? l : null;
        var qx = loads?.Qx ?? 0;
        var qy = loads?.Qy ?? 0;

        var n = -e.Ni - qx * x;
        var v = e.Vi + qy * x;
        var mo = -e.Mi + e.Vi * x + qy * x * x / 2;

        if (loads is not null)
        {
            foreach (var (a, px, py) in loads.PointLoads)
            {
                if (a < x)
                {
                    n -= px;
                    v += py;
                    mo += py * (x - a);
                }
            }
        }

        return new InternalForces(x, n, v, mo);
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
