using Reacao.Codes.Design;
using Reacao.Core.Model;

using Reacao.Editor.Results;

namespace Reacao.App.ViewModels.Panes;

/// <summary>
/// Esforços das combinações calculadas para o dimensionamento (roteiro 4.1b): a ponte entre o resultado do motor e a
/// fachada de normas (<see cref="IMemberDesigner"/>). As barras são as do modelo de análise (<see cref="ResultSet.Model"/>);
/// as seções são as dos diagramas, L/20 e as de mudança do carregamento (antes e logo depois).
/// </summary>
public sealed class ResultDesignForces : IDesignForces
{
    private readonly StructuralModel _model;
    private readonly Dictionary<string, Reacao.Solver.IResultState> _states;
    private readonly Dictionary<int, Member> _members;

    public ResultDesignForces(ResultSet set)
    {
        _model = set.Model ?? throw new ArgumentException("Resultado sem modelo de análise.", nameof(set));
        _members = _model.Members.ToDictionary(m => m.Id);
        var combinations = set.States.Where(s => s.Kind == ResultKind.Combination && s.State is not null).ToList();
        _states = combinations.ToDictionary(s => s.Name, s => s.State!);
        Combinations = combinations.Select(s => new DesignCombination(s.Name, IsUltimate(s.Name))).ToList();
    }

    public IReadOnlyList<DesignCombination> Combinations { get; }

    /// <summary>
    /// Último ou de serviço pelo tipo da combinação gerada; a escrita pelo usuário é de serviço só se o nome começar
    /// por "ELS", como na barra de resultados.
    /// </summary>
    private bool IsUltimate(string name) => _model.Combinations.FirstOrDefault(c => c.Name == name) is { } c && c.Kind != CombinationKind.User
        ? c.Kind is CombinationKind.UltimateNormal or CombinationKind.UltimateSpecial or CombinationKind.UltimateExceptional
        : !name.StartsWith("ELS", StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<SectionForces> Stations(int memberId, string combination)
    {
        if (!_states.TryGetValue(combination, out var state) || !_members.TryGetValue(memberId, out var member))
            return [];
        var length = member.Length;
        var xs = new SortedSet<double>(Enumerable.Range(0, ResultSampler.Divisions + 1).Select(i => length * i / ResultSampler.Divisions));
        foreach (var b in state.LoadBreakpoints(memberId))
        {
            if (b > 0 && b < length)
            {
                xs.Add(b);
                xs.Add(Math.Min(length, b + 1e-9 * length));
            }
        }

        return xs.Select(x => state.InternalForcesAt(memberId, x)).Select(f => new SectionForces(f.X, f.N, f.Vy, f.Vz, f.T, f.My, f.Mz)).ToList();
    }
}
