using Reacao.Codes.Design;
using Reacao.Connections.Model;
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
public sealed record MemberEndForces(int Member, string Combination, SectionForces Forces, SectionForces? After = null)
{
    /// <summary>
    /// Na base de pilar, a força global que as outras barras aplicam perto do pé, no próprio nó (altura 0) ou num nó até
    /// duas alturas do perfil acima: já está em <see cref="Forces"/>, mas não desce pelo pilar (<see cref="MemberLoad.Feet"/>).
    /// </summary>
    public IReadOnlyList<(double Height, Vector3 Force)> Feet { get; init; } = [];
}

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
    /// Os esforços nas pontas das barras da ligação (barra apoiada, as adicionais e barra de apoio, a que chegar ao nó), em ordem de
    /// barra e depois de combinação. A barra de apoio que passa pelo nó sem terminar nele (pilar contínuo) vem com as
    /// seções logo antes e logo depois do nó (<see cref="MemberEndForces.After"/>), lidas por
    /// <see cref="IDesignForces.ForcesAt"/>; uma fonte sem essa leitura deixa a barra de fora. Na ligação com a fundação
    /// (base de pilar) os esforços são os de todas as barras do nó (<see cref="AtSupport"/>).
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
        var carried = Carried(model, c);
        foreach (var id in new[] { c.SupportedMember, c.SupportingMember }.Concat(Others(model, c)).Distinct().Order())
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

            result.AddRange(Filter(c.SupportingMember == 0 ? AtSupport(model, forces, m, c.Node)
                : ultimate.Select(name => End(forces, m, c.Node, name) is { } end ? id == c.SupportedMember ? Plus(model, forces, m, c.Node, end, carried) : end : null).OfType<MemberEndForces>().ToList(),
                filter, fraction, minimum));
        }

        return result;
    }

    /// <summary>
    /// O que a base de <paramref name="column"/> passa à fundação, nos eixos locais e sinais da ponta dela: a soma das
    /// forças e momentos de todas as barras do nó (a diagonal presa no pé do pilar entra), nas combinações últimas. Ficam
    /// de fora as barras que não são de aço (viga baldrame, que apoia direto no bloco) e as que têm a própria base.
    /// </summary>
    public static List<MemberEndForces> AtSupport(StructuralModel model, IDesignForces forces, Member column, int node)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(forces);
        ArgumentNullException.ThrowIfNull(column);
        var based = model.Connections.Where(c => c.Node == node && c.SupportingMember == 0).Select(c => c.SupportedMember).ToHashSet();
        var others = model.Members.Where(m => m.Id != column.Id && (m.Start.Id == node || m.End.Id == node)
            && m.Material.Kind is MaterialKind.Steel or MaterialKind.Unspecified && !based.Contains(m.Id)).ToList();
        var result = new List<MemberEndForces>();
        var segments = Segments(model, column, node);
        foreach (var name in forces.Combinations.Where(c => c.Ultimate).Select(c => c.Name))
        {
            if (End(forces, column, node, name) is not { } own)
            {
                continue;
            }

            var f = Plus(model, forces, column, node, own, others).Forces;

            // Cada trecho do pilar aplica menos que o de baixo: a diferença entrou no nó entre os dois.
            var feet = new List<(double, Vector3)>();
            var below = ConnectionFem.At(model, node, own with { Forces = f }).Force;
            foreach (var (member, at, height) in segments)
            {
                if (End(forces, member, at, name) is { } end && ConnectionFem.At(model, at, end).Force is var above && (below - above).Length > 0.01)
                {
                    feet.Add((height, below - above));
                    below = above;
                }
            }

            result.Add(own with { Forces = f, Feet = feet });
        }

        return result;
    }

    /// <summary>
    /// As barras presas na própria viga no nó (diagonal com a cartela soldada na viga, barra redonda que fura a alma dela):
    /// a força delas entra na viga e passa ao apoio pela ligação da viga, somada à da ponta. Vazio na emenda e na base.
    /// </summary>
    /// <remarks>shortcut: um nível só (a barra presa numa barra presa na viga não soma); descer a cadeia se aparecer um caso.</remarks>
    internal static IReadOnlyList<Member> Carried(StructuralModel model, SteelConnection c)
    {
        if (c.SupportingMember == 0 || c is SpliceConnection || model.Members.FirstOrDefault(m => m.Id == c.SupportedMember) is not { } beam)
        {
            return [];
        }

        var ids = model.Connections.Where(x => x.Node == c.Node && x.Id != c.Id && x.SupportingMember == beam.Id && x is not SpliceConnection)
            .SelectMany(x => new[] { x.SupportedMember }.Concat((x as GenericConnection)?.OtherMembers ?? []))
            .Where(id => id != beam.Id && id != c.SupportingMember).ToHashSet();
        if (ids.Count > 0)
        {
            // A terça ainda sem ligação apoia na viga e equilibra a diagonal da cobertura: sem ela, a diagonal puxaria a viga de lado.
            ids.UnionWith(model.Members.Where(m => m.Design?.Role == MemberRole.Purlin && (m.Start.Id == c.Node || m.End.Id == c.Node)
                && !model.Connections.Any(x => x.Node == c.Node && (x.SupportedMember == m.Id || (x as GenericConnection)?.OtherMembers?.Contains(m.Id) == true))).Select(m => m.Id));
        }

        var own = (beam.EndPoint - beam.StartPoint).Normalized();
        // A continuação da viga do outro lado do nó tem a ligação dela.
        return ids.Count == 0 ? [] : [.. model.Members.Where(m => ids.Contains(m.Id) && (m.Start.Id == c.Node || m.End.Id == c.Node)
            && Math.Abs(Vector3.Dot((m.EndPoint - m.StartPoint).Normalized(), own)) < 0.99)];
    }

    /// <summary>A ponta de <paramref name="m"/> com a força e o momento de <paramref name="others"/> no nó, nos eixos locais e sinais dela.</summary>
    private static MemberEndForces Plus(StructuralModel model, IDesignForces forces, Member m, int node, MemberEndForces own, IReadOnlyList<Member> others)
    {
        if (others.Count == 0)
        {
            return own;
        }

        var r = m.LocalAxes();
        Vector3 Axis(int i) => new(r[i, 0], r[i, 1], r[i, 2]);
        var (x, y, z) = (Axis(0), Axis(1), Axis(2));
        var sign = m.Start.Id == node ? 1 : -1;
        var f = own.Forces;
        foreach (var e in others.Select(o => End(forces, o, node, own.Combination)).OfType<MemberEndForces>())
        {
            // Inverso de ConnectionFem.At: (N, −Vy, −Vz) e (T, −My, Mz) no nó inicial, o oposto no final.
            var load = ConnectionFem.At(model, node, e);
            var (p, q) = (load.Force * sign, load.Moment * sign);
            f = f with
            {
                N = f.N + Vector3.Dot(p, x), Vy = f.Vy - Vector3.Dot(p, y), Vz = f.Vz - Vector3.Dot(p, z),
                T = f.T + Vector3.Dot(q, x), My = f.My - Vector3.Dot(q, y), Mz = f.Mz + Vector3.Dot(q, z),
            };
        }

        return own with { Forces = f };
    }

    /// <summary>O pilar e os trechos em linha acima dele que começam até duas alturas do perfil (ou 0,3 m) do nó, com a altura de cada um.</summary>
    private static List<(Member Member, int Node, double Height)> Segments(StructuralModel model, Member column, int node)
    {
        var result = new List<(Member, int, double)> { (column, node, 0) };
        var reach = Math.Max(0.3, 2 * (ConnectionChecks.Dimension(column, "d") ?? 0));
        var (member, at, height) = (column, node, 0.0);
        while ((height += member.Length) < reach)
        {
            var away = member.Start.Id == at ? member.EndPoint - member.StartPoint : member.StartPoint - member.EndPoint;
            at = member.Start.Id == at ? member.End.Id : member.Start.Id;
            var next = model.Members.FirstOrDefault(m => m.Id != member.Id && m.Section.Name == member.Section.Name && (m.Start.Id == at || m.End.Id == at)
                && Vector3.Dot(away.Normalized(), (m.Start.Id == at ? m.EndPoint - m.StartPoint : m.StartPoint - m.EndPoint).Normalized()) > 0.999);
            if (next is null)
            {
                break;
            }

            result.Add((next, at, height));
            member = next;
        }

        return result;
    }

    private static MemberEndForces? End(IDesignForces forces, Member m, int node, string combination) =>
        forces.Stations(m.Id, combination) is { Count: > 0 } s ? new(m.Id, combination, m.Start.Id == node ? s[0] : s[^1]) : null;

    /// <summary>As outras barras apoiadas da ligação genérica (a viga do outro lado): sem a continuação do apoio, e fora da base.</summary>
    internal static IEnumerable<int> Others(StructuralModel model, SteelConnection c)
    {
        if (c is not GenericConnection { SupportingMember: not 0, OtherMembers: { Count: > 0 } others } || model.Members.FirstOrDefault(m => m.Id == c.SupportingMember) is not { } support)
        {
            return [];
        }

        var axis = BracingTemplates.Direction(support, c.Node);
        return others.Where(id => model.Members.FirstOrDefault(m => m.Id == id) is { } m && (m.Start.Id == c.Node || m.End.Id == c.Node)
            && Vector3.Dot(BracingTemplates.Direction(m, c.Node), axis) > -0.999);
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
