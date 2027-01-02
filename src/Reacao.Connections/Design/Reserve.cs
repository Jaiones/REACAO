using Reacao.Codes.Design;

namespace Reacao.Connections.Design;

/// <summary>
/// Esforços com 3 % a mais para dimensionar a base e a chapa de apoio da terça: a rigidez das ligações geradas entra no cálculo
/// seguinte e muda o momento do pé do pilar em 1 a 2 % (galpão de duas naves) e a cortante da longarina (vão de 25 m), e a
/// ligação escolhida no limite passava a reprovar.
/// </summary>
internal sealed class Reserve(IDesignForces inner) : IDesignForces
{
    internal const double Factor = 1.03;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(int, string), IReadOnlyList<SectionForces>> _stations = new();

    public IReadOnlyList<DesignCombination> Combinations => inner.Combinations;

    public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => _stations.GetOrAdd((memberId, combination),
        k => [.. inner.Stations(k.Item1, k.Item2).Select(f => new SectionForces(f.X, Factor * f.N, Factor * f.Vy, Factor * f.Vz, Factor * f.T, Factor * f.My, Factor * f.Mz))]);
}
