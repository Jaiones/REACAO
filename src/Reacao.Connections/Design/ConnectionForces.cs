using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>Esforços de uma barra da ligação, na ponta que fica no nó, numa combinação.</summary>
/// <param name="Member">Barra.</param>
/// <param name="Combination">Combinação última.</param>
/// <param name="Forces">Os seis esforços na ponta, nos eixos locais e na convenção de sinais da barra.</param>
public sealed record MemberEndForces(int Member, string Combination, SectionForces Forces);

/// <summary>Como reduzir a lista de combinações de cada barra (ADR 0161).</summary>
public enum ForceFilter
{
    /// <summary>As combinações que dão o máximo e o mínimo de cada um dos seis esforços (padrão).</summary>
    Extremes,

    /// <summary>As combinações em que algum esforço passa da fração dada do maior valor absoluto dele.</summary>
    Fraction,

    /// <summary>Todas as combinações últimas.</summary>
    All,
}

/// <summary>
/// Esforços automáticos da ligação (roteiro 8.7a, ADR 0161): de todas as combinações últimas da análise, os seis
/// esforços na ponta de cada barra da ligação que chega ao nó, com um filtro para não levar combinações que não governam.
/// </summary>
public static class ConnectionForces
{
    /// <summary>
    /// Os esforços nas pontas das barras da ligação (barra apoiada e barra de apoio, a que chegar ao nó), em ordem de
    /// barra e depois de combinação.
    /// </summary>
    /// <param name="fraction">Para <see cref="ForceFilter.Fraction"/>: de 0 a 1.</param>
    public static IReadOnlyList<MemberEndForces> At(StructuralModel model, IDesignForces forces, SteelConnection c, ForceFilter filter = ForceFilter.Extremes, double fraction = 0.8)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(forces);
        ArgumentNullException.ThrowIfNull(c);
        if (!(fraction is >= 0 and <= 1))
        {
            throw new ArgumentOutOfRangeException(nameof(fraction), "A fração vai de 0 a 1.");
        }

        var ultimate = forces.Combinations.Where(x => x.Ultimate).Select(x => x.Name).ToList();
        var result = new List<MemberEndForces>();
        foreach (var id in new[] { c.SupportedMember, c.SupportingMember }.Distinct().Order())
        {
            var m = model.Members.FirstOrDefault(x => x.Id == id);
            if (m is null || (m.Start.Id != c.Node && m.End.Id != c.Node))
            {
                continue;
            }

            var ends = ultimate
                .Select(name => (Name: name, Stations: forces.Stations(id, name)))
                .Where(x => x.Stations.Count > 0)
                .Select(x => new MemberEndForces(id, x.Name, m.Start.Id == c.Node ? x.Stations[0] : x.Stations[^1]))
                .ToList();
            result.AddRange(Filter(ends, filter, fraction));
        }

        return result;
    }

    private static readonly Func<SectionForces, double>[] Components =
    {
        f => f.N, f => f.Vy, f => f.Vz, f => f.T, f => f.My, f => f.Mz,
    };

    private static IEnumerable<MemberEndForces> Filter(List<MemberEndForces> ends, ForceFilter filter, double fraction)
    {
        if (filter == ForceFilter.All || ends.Count == 0)
        {
            return ends;
        }

        var keep = new HashSet<MemberEndForces>();
        foreach (var get in Components)
        {
            if (filter == ForceFilter.Extremes)
            {
                keep.Add(ends.MaxBy(e => get(e.Forces))!);
                keep.Add(ends.MinBy(e => get(e.Forces))!);
            }
            else
            {
                var max = ends.Max(e => Math.Abs(get(e.Forces)));
                keep.UnionWith(ends.Where(e => max > 0 && Math.Abs(get(e.Forces)) >= fraction * max));
            }
        }

        return ends.Where(keep.Contains);
    }
}
