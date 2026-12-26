using Reacao.Codes.Design;

namespace Reacao.Editor.Catalog;

/// <summary>
/// Guarda os esforços já lidos: os perfis da família pedem as mesmas seções, e a fonte (resultado do cálculo) não promete
/// ser segura entre threads, então só a primeira leitura de cada chave passa por ela, uma por vez.
/// </summary>
public sealed class CachedDesignForces(IDesignForces source) : IDesignForces
{
    private readonly object _gate = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(int, string), IReadOnlyList<SectionForces>> _stations = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(int, string), double?> _deflections = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(int, string, double), SectionForces?> _at = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(int, string), (double Z, double Y)?> _local = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(int, string, double), SectionForces?> _case = new();

    public IReadOnlyList<DesignCombination> Combinations => source.Combinations;

    public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
        _stations.TryGetValue((memberId, combination), out var v) ? v : Read(_stations, (memberId, combination), () => source.Stations(memberId, combination));

    public double? Deflection(int memberId, string combination) =>
        _deflections.TryGetValue((memberId, combination), out var v) ? v : Read(_deflections, (memberId, combination), () => source.Deflection(memberId, combination));

    public (double Z, double Y)? DeflectionLocal(int memberId, string combination) =>
        _local.TryGetValue((memberId, combination), out var v) ? v : Read(_local, (memberId, combination), () => source.DeflectionLocal(memberId, combination));

    public double DeflectionSpanFactor(int memberId) => source.DeflectionSpanFactor(memberId);

    public double CompositeStiffness(int memberId) => source.CompositeStiffness(memberId);

    // Sem NodeDisplacement: o topo do pilar depende da estrutura inteira, e trocar o perfil em teste não o muda sem nova análise.

    public SectionForces? CaseForcesAt(int memberId, string loadCase, double x) =>
        _case.TryGetValue((memberId, loadCase, x), out var v) ? v : Read(_case, (memberId, loadCase, x), () => source.CaseForcesAt(memberId, loadCase, x));

    public SectionForces? ForcesAt(int memberId, string combination, double x) =>
        _at.TryGetValue((memberId, combination, x), out var v) ? v : Read(_at, (memberId, combination, x), () => source.ForcesAt(memberId, combination, x));

    private TValue Read<TKey, TValue>(System.Collections.Concurrent.ConcurrentDictionary<TKey, TValue> cache, TKey key, Func<TValue> read)
        where TKey : notnull
    {
        lock (_gate)
            return cache.GetOrAdd(key, _ => read());
    }
}
