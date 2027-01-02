using Reacao.Codes.Design;

namespace Reacao.Editor.Catalog;

/// <summary>
/// Guarda os esforços já lidos: os perfis da família pedem as mesmas seções. A fonte é lida de várias threads, como na
/// verificação (<see cref="IMemberDesigner"/>); duas podem ler a mesma chave ao mesmo tempo, com o mesmo resultado.
/// </summary>
public sealed class CachedDesignForces(IDesignForces source) : IDesignForces
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(int, string), IReadOnlyList<SectionForces>> _stations = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(int, string), double?> _deflections = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(int, string, double), SectionForces?> _at = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(int, string), (double Z, double Y)?> _local = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(int, string, double), SectionForces?> _case = new();

    /// <summary>
    /// Solta os esforços e as seções lidas: com 12 mil combinações são alguns GB, e a variável de quem os leu segue viva até o fim
    /// do método. Depois disto não serve mais para leitura.
    /// </summary>
    public void Release()
    {
        source = null!;
        _stations.Clear();
        _deflections.Clear();
        _at.Clear();
        _local.Clear();
        _case.Clear();
    }

    public object Analysis => source.Analysis;

    public IReadOnlyList<DesignCombination> Combinations => source.Combinations;

    public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
        _stations.GetOrAdd((memberId, combination), static (k, s) => s.Stations(k.Item1, k.Item2), source);

    public double? Deflection(int memberId, string combination) =>
        _deflections.GetOrAdd((memberId, combination), static (k, s) => s.Deflection(k.Item1, k.Item2), source);

    public (double Z, double Y)? DeflectionLocal(int memberId, string combination) =>
        _local.GetOrAdd((memberId, combination), static (k, s) => s.DeflectionLocal(k.Item1, k.Item2), source);

    public double DeflectionSpanFactor(int memberId) => source.DeflectionSpanFactor(memberId);

    public IReadOnlyList<(int Member, double Length, bool Along)>? DeflectionSpan(int memberId) => source.DeflectionSpan(memberId);

    public double CompositeStiffness(int memberId) => source.CompositeStiffness(memberId);

    // Sem NodeDisplacement: o topo do pilar depende da estrutura inteira, e trocar o perfil em teste não o muda sem nova análise.

    public SectionForces? CaseForcesAt(int memberId, string loadCase, double x) =>
        _case.GetOrAdd((memberId, loadCase, x), static (k, s) => s.CaseForcesAt(k.Item1, k.Item2, k.Item3), source);

    public SectionForces? ForcesAt(int memberId, string combination, double x) =>
        _at.GetOrAdd((memberId, combination, x), static (k, s) => s.ForcesAt(k.Item1, k.Item2, k.Item3), source);
}
