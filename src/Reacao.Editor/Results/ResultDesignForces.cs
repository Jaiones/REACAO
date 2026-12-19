using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Results;

/// <summary>
/// Esforços das combinações calculadas para o dimensionamento (roteiro 4.1b): a ponte entre o resultado do motor e a
/// fachada de normas (<see cref="IMemberDesigner"/>). As barras são as do modelo de análise (<see cref="ResultSet.Model"/>);
/// as seções são as dos diagramas, L/20 e as de mudança do carregamento (antes e logo depois).
/// </summary>
public sealed class ResultDesignForces : IDesignForces
{
    private readonly StructuralModel _model;
    private readonly Dictionary<string, ResultState> _states;
    private readonly Dictionary<int, Member> _members;

    public ResultDesignForces(ResultSet set)
    {
        _model = set.Model ?? throw new ArgumentException("Resultado sem modelo de análise.", nameof(set));
        _members = _model.Members.ToDictionary(m => m.Id);
        var combinations = set.States.Where(s => s.Kind == ResultKind.Combination && s.State is not null).ToList();
        _states = combinations.ToDictionary(s => s.Name);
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
        if (!_states.TryGetValue(combination, out var result) || !_members.TryGetValue(memberId, out var member))
            return [];
        var state = result.State!;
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

    /// <summary>Esforços numa posição qualquer da barra, para os pontos do Cb (NBR 8800, 5.4.2.3).</summary>
    public SectionForces? ForcesAt(int memberId, string combination, double x)
    {
        if (!_states.TryGetValue(combination, out var result) || !_members.ContainsKey(memberId))
            return null;
        var f = result.State!.InternalForcesAt(memberId, x);
        return new SectionForces(f.X, f.N, f.Vy, f.Vz, f.T, f.My, f.Mz);
    }

    /// <summary>
    /// Maior flecha (m) em relação à reta entre as pontas da barra ou, quando ela está num grupo de flecha em cadeia,
    /// entre as pontas do grupo: deslocamento menos o da corda no mesmo ponto, sem a parcela ao longo da corda.
    /// Amostra a linha elástica em L/20 de cada barra.
    /// </summary>
    public double? Deflection(int memberId, string combination)
    {
        if (!_states.TryGetValue(combination, out var result) || !_members.TryGetValue(memberId, out var member))
            return null;
        var chain = _model.DeflectionGroupOf(memberId)?.Members.Select(id => _members.GetValueOrDefault(id)).ToList();
        var members = chain is not null && chain.All(m => m is not null) ? chain! : [member];
        var ends = members.SelectMany(m => new[] { m!.Start, m.End }).GroupBy(n => n.Id).Where(g => g.Count() == 1).Select(g => g.First()).ToList();
        if (ends.Count != 2)
        {
            members = [member]; // grupo que não forma cadeia: mede só a barra
            ends = [member.Start, member.End];
        }

        var a = new Vec3(ends[0].X, ends[0].Y, ends[0].Z);
        var b = new Vec3(ends[1].X, ends[1].Y, ends[1].Z);
        var ua = NodeDisplacement(result, ends[0].Id);
        var ub = NodeDisplacement(result, ends[1].Id);
        if (ua is null || ub is null)
            return null;
        var axis = b - a;
        var span2 = Vec3.Dot(axis, axis);
        var max = 0.0;
        foreach (var m in members)
        {
            var start = new Vec3(m!.Start.X, m.Start.Y, m.Start.Z);
            var dir = new Vec3(m.End.X, m.End.Y, m.End.Z) - start;
            for (var i = 0; i <= ResultSampler.Divisions; i++)
            {
                var t = (double)i / ResultSampler.Divisions;
                if (ResultSampler.DisplacementAt(result, m.Id, t * m.Length) is not { } u)
                    return null;
                var along = Vec3.Dot(start + dir * t - a, axis) / span2;
                var d = u - (ua.Value * (1 - along) + ub.Value * along);
                d -= axis * (Vec3.Dot(d, axis) / span2);
                max = Math.Max(max, d.Length);
            }
        }

        return max;
    }

    private static Vec3? NodeDisplacement(ResultState result, int nodeId)
    {
        try
        {
            var u = result.State!.Displacement(nodeId);
            return new Vec3(u.Ux, u.Uy, u.Uz);
        }
        catch (KeyNotFoundException)
        {
            return null;
        }
    }
}
