using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>Esforços de uma barra da ligação, na ponta que fica no nó, numa combinação.</summary>
/// <param name="Member">Barra.</param>
/// <param name="Combination">Combinação última.</param>
/// <param name="Forces">Os seis esforços na ponta, nos eixos locais e na convenção de sinais da barra.</param>
/// <param name="After">
/// Só na barra de apoio que passa pelo nó sem terminar nele (pilar contínuo): <paramref name="Forces"/> é a seção logo
/// antes do nó e esta, logo depois, no sentido da barra. A diferença é o que a ligação transfere à barra (equilíbrio do nó).
/// </param>
public sealed record MemberEndForces(int Member, string Combination, SectionForces Forces, SectionForces? After = null);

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
    /// barra e depois de combinação. A barra de apoio que passa pelo nó sem terminar nele (pilar contínuo) vem com as
    /// seções logo antes e logo depois do nó (<see cref="MemberEndForces.After"/>), lidas por
    /// <see cref="IDesignForces.ForcesAt"/>; uma fonte sem essa leitura deixa a barra de fora.
    /// </summary>
    /// <param name="fraction">Para <see cref="ForceFilter.Fraction"/>: de 0 a 1.</param>
    /// <param name="minimum">Valor mínimo (kN ou kN·m), como no filtro do fluxo de referência: um esforço cujo maior valor
    /// absoluto não chega a ele não escolhe combinação, e na fração só entram valores a partir dele.</param>
    public static IReadOnlyList<MemberEndForces> At(StructuralModel model, IDesignForces forces, SteelConnection c, ForceFilter filter = ForceFilter.Extremes, double fraction = 0.8,
        double minimum = 0)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(forces);
        ArgumentNullException.ThrowIfNull(c);
        if (!(fraction is >= 0 and <= 1))
        {
            throw new ArgumentOutOfRangeException(nameof(fraction), "A fração vai de 0 a 1.");
        }

        if (!(minimum >= 0))
        {
            throw new ArgumentOutOfRangeException(nameof(minimum), "O valor mínimo não pode ser negativo.");
        }

        var ultimate = forces.Combinations.Where(x => x.Ultimate).Select(x => x.Name).ToList();
        var result = new List<MemberEndForces>();
        foreach (var id in new[] { c.SupportedMember, c.SupportingMember }.Distinct().Order())
        {
            var m = model.Members.FirstOrDefault(x => x.Id == id);
            if (m is null)
            {
                continue;
            }

            if (m.Start.Id != c.Node && m.End.Id != c.Node)
            {
                if (id == c.SupportingMember && Through(model, m, c.Node) is { } x)
                {
                    result.AddRange(Filter(ultimate
                        .Select(name => (Name: name, Before: forces.ForcesAt(id, name, x), After: forces.ForcesAt(id, name, x + Step)))
                        .Where(f => f.Before is not null && f.After is not null)
                        .Select(f => new MemberEndForces(id, f.Name, f.Before!, f.After)).ToList(), filter, fraction, minimum));
                }

                continue;
            }

            var ends = ultimate
                .Select(name => (Name: name, Stations: forces.Stations(id, name)))
                .Where(x => x.Stations.Count > 0)
                .Select(x => new MemberEndForces(id, x.Name, m.Start.Id == c.Node ? x.Stations[0] : x.Stations[^1]))
                .ToList();
            result.AddRange(Filter(ends, filter, fraction, minimum));
        }

        return result;
    }

    /// <summary>Distância (m) da seção logo depois do nó, na barra contínua.</summary>
    private const double Step = 1e-6;

    /// <summary>Posição (m) do nó ao longo da barra, quando ele cai no eixo entre as pontas; nulo se não cai.</summary>
    private static double? Through(StructuralModel model, Member m, int nodeId)
    {
        if (model.Nodes.FirstOrDefault(n => n.Id == nodeId) is not { } n)
        {
            return null;
        }

        double dx = m.End.X - m.Start.X, dy = m.End.Y - m.Start.Y, dz = m.End.Z - m.Start.Z;
        double px = n.X - m.Start.X, py = n.Y - m.Start.Y, pz = n.Z - m.Start.Z;
        var length = m.Length;
        var x = (px * dx + py * dy + pz * dz) / length;
        double ox = px - dx * x / length, oy = py - dy * x / length, oz = pz - dz * x / length;
        return x > Step && x < length - Step && Math.Sqrt(ox * ox + oy * oy + oz * oz) < 1e-6 ? x : null;
    }

    private static readonly Func<SectionForces, double>[] Components =
    {
        f => f.N, f => f.Vy, f => f.Vz, f => f.T, f => f.My, f => f.Mz,
    };

    private static IEnumerable<MemberEndForces> Filter(List<MemberEndForces> ends, ForceFilter filter, double fraction, double minimum)
    {
        if (filter == ForceFilter.All || ends.Count == 0)
        {
            return ends;
        }

        var keep = new HashSet<MemberEndForces>();
        foreach (var component in Components)
        {
            // Na barra contínua valem as duas seções, antes e depois do nó.
            foreach (var get in new Func<MemberEndForces, double>[] { e => component(e.Forces), e => component(e.After ?? e.Forces) })
            {
                var max = ends.Max(e => Math.Abs(get(e)));
                if (minimum > 0 && max < minimum)
                {
                    continue;
                }

                if (filter == ForceFilter.Extremes)
                {
                    keep.Add(ends.MaxBy(get)!);
                    keep.Add(ends.MinBy(get)!);
                }
                else
                {
                    keep.UnionWith(ends.Where(e => max > 0 && Math.Abs(get(e)) >= Math.Max(fraction * max, minimum)));
                }
            }
        }

        return ends.Where(keep.Contains);
    }
}
