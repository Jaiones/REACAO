using Reacao.Codes.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>Um tipo de ligação para o nó, verificado com os esforços do modelo.</summary>
/// <param name="Name">Tipo: nome de <see cref="ConnectionKind"/> (biblioteca) ou de <see cref="ClassicKind"/> (modelo pronto clássico).</param>
/// <param name="Ok">Atende e combina com a ponta da barra no cálculo.</param>
/// <param name="Utilization">Maior aproveitamento; nulo quando não foi verificado.</param>
/// <param name="Reason">Por que foi recusado; nulo quando atende.</param>
/// <param name="Mass">Chapas e solda (kg), a medida de custo da ordem.</param>
public sealed record RankedConnection(string Name, SteelConnection Connection, bool Ok, double? Utilization, string? Reason, double Mass);

/// <summary>Encontro ou apoio que ficou sem ligação na proposta, com o motivo.</summary>
public sealed record UnresolvedJunction(int Node, int Member, string Reason);

/// <summary>Ligações propostas para o modelo inteiro (nada gravado) e o que ficou sem tipo que atenda.</summary>
public sealed record ConnectionProposal(IReadOnlyList<SteelConnection> Connections, IReadOnlyList<UnresolvedJunction> Unresolved);

/// <summary>Barras de um encontro viga–apoio: nó, apoio, viga apoiada e face.</summary>
public readonly record struct Junction(int Node, int Supporting, int Supported, SupportFace Face);

/// <summary>
/// Escolha da ligação por nó (pedido de 26/12): todos os tipos da biblioteca e os modelos prontos clássicos que cabem na
/// face, verificados com os esforços do modelo (<see cref="ConnectionChecks.Run"/>), os que atendem do mais leve ao mais
/// pesado e os recusados com o motivo; e o mesmo tipo levado aos encontros iguais (mesmos perfis e face), que o usuário
/// aprova antes de gravar. Rígida ou articulada segue a ponta da viga no cálculo (ADR 0166).
/// </summary>
public static class ConnectionChoices
{
    /// <summary>
    /// Os tipos para o encontro, os que atendem primeiro, pelo peso; depois os recusados, pelo aproveitamento. Primeiro
    /// pela conta fechada; os tipos que só se verificam pelos elementos finitos entram só quando nenhum outro atende ou
    /// com <paramref name="mesh"/>, porque cada malha leva dezenas de segundos.
    /// </summary>
    public static IReadOnlyList<RankedConnection> Rank(StructuralModel model, IDesignForces forces, Junction j, bool mesh = false)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(forces);
        var id = model.Connections.Select(c => c.Id).DefaultIfEmpty(0).Max() + 1;
        var beam = model.Members.First(m => m.Id == j.Supported);
        var candidates = Candidates(model, id, j).ToList();
        var meshOnly = candidates.Where(x => x.Reason is null && ConnectionChecks.MeshOnly(model.WithConnections([x.Connection]), forces, x.Connection)).Select(x => x.Name).ToHashSet();
        // Chapa, cantoneiras e chapa de extremidade sobem a escada de espessuras, diâmetros e linhas pela maior cortante, como no gerador.
        if (candidates.Count == 0)
            return [];
        var shear = ConnectionChecks.GoverningShear(model, forces, candidates[0].Connection, beam).V;
        RankedConnection Check((string Name, SteelConnection Connection, bool Rigid, string? Reason) x, bool withMesh)
        {
            if (x.Reason is null && x.Connection is ShearPlateConnection or DoubleAngleConnection or EndPlateConnection)
                x = x with { Connection = ConnectionSizing.Size(model, [x.Connection], shear) };
            var mass = ConnectionQuantities.Of(model.WithConnections([x.Connection])).SteelMass;
            if (x.Reason is { } refused)
                return new RankedConnection(x.Name, x.Connection, false, null, refused, mass);
            // A ponta da viga no cálculo decide (ADR 0166): o tipo de outra rigidez nem é verificado.
            if (ConnectionGenerator.Rigid(beam, j.Node, x.Rigid) != x.Rigid)
                return new RankedConnection(x.Name, x.Connection, false, null,
                    x.Rigid ? "a ponta da viga é articulada no cálculo; esta ligação é rígida" : "a ponta da viga é contínua no cálculo; esta ligação é articulada", mass);
            if (!withMesh && meshOnly.Contains(x.Name))
                return new RankedConnection(x.Name, x.Connection, false, null, "só pelos elementos finitos: não verificado na escolha rápida", mass);
            var check = ConnectionChecks.Run(model.WithConnections([x.Connection]), forces, closedFormFirst: true).Single();
            var verdict = check.Trail?.Verdict;
            var reason = check.Problem ?? (verdict is null ? "sem verificação" : !verdict.Ok ? $"não atende ({verdict.Utilization:0.00})" : null);
            return new RankedConnection(x.Name, x.Connection, reason is null, verdict?.Utilization, reason, mass);
        }

        var ranked = candidates.AsParallel().AsOrdered().Select(x => Check(x, mesh)).ToList();
        if (!mesh && !ranked.Any(r => r.Ok) && meshOnly.Count > 0)
        {
            ranked = [.. candidates.Zip(ranked).AsParallel().AsOrdered().Select(p => meshOnly.Contains(p.First.Name) ? Check(p.First, true) : p.Second)];
        }

        return [.. ranked.OrderBy(r => r.Ok ? 0 : 1).ThenBy(r => r.Ok ? r.Mass : r.Utilization ?? double.MaxValue)];
    }

    /// <summary>
    /// Proposta para o projeto inteiro, para o usuário aprovar antes de gravar: em cada encontro viga–apoio sem ligação,
    /// o tipo mais leve que atende (<see cref="Rank"/>), e em cada apoio sem ligação a base pré-dimensionada que atende
    /// (<see cref="ConnectionChecks.PreliminaryBases"/>). Ids a partir do próximo livre.
    /// </summary>
    public static ConnectionProposal Propose(StructuralModel model, IDesignForces forces)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(forces);
        var taken = model.Connections.Select(c => (c.Node, c.SupportedMember)).ToHashSet();
        var junctions = ConnectionGenerator.Generate(model).Connections
            .Where(c => c.SupportingMember != 0 && c is not ColumnBaseConnection and not SpliceConnection && !taken.Contains((c.Node, c.SupportedMember)))
            .Select(c => new Junction(c.Node, c.SupportingMember, c.SupportedMember, c.Face)).ToList();
        var chosen = new List<SteelConnection>();
        var unresolved = new List<UnresolvedJunction>();
        foreach (var (j, ranked) in junctions.Select(j => (j, Rank(model, forces, j))))
        {
            if (ranked.FirstOrDefault(r => r.Ok) is { } best)
                chosen.Add(best.Connection);
            else
                unresolved.Add(new UnresolvedJunction(j.Node, j.Supported, ranked.FirstOrDefault()?.Reason ?? "nenhum modelo pronto cabe no encontro"));
        }

        foreach (var b in ConnectionChecks.PreliminaryBases(model, forces))
        {
            if (b.Problem is null && b.Trail?.Verdict is { Ok: true })
                chosen.Add(b.Connection);
            else
                unresolved.Add(new UnresolvedJunction(b.Connection.Node, b.Connection.SupportedMember,
                    b.Problem ?? $"base não atende ({b.Trail?.Verdict?.Utilization:0.00})"));
        }

        var id = model.Connections.Select(c => c.Id).DefaultIfEmpty(0).Max();
        return new ConnectionProposal([.. chosen.Select(c => c.WithId(++id))], unresolved);
    }

    /// <summary>Os encontros sem ligação com os mesmos perfis e a mesma face, para levar a escolha a todos de uma vez.</summary>
    public static IReadOnlyList<Junction> Alike(StructuralModel model, Junction j)
    {
        ArgumentNullException.ThrowIfNull(model);
        string Key(Junction x) =>
            $"{model.Members.First(m => m.Id == x.Supporting).Section.Name}|{model.Members.First(m => m.Id == x.Supported).Section.Name}|{x.Face}";
        var key = Key(j);
        var taken = model.Connections.Select(c => (c.Node, c.SupportedMember)).ToHashSet();
        return [.. ConnectionGenerator.Generate(model).Connections
            .Where(c => c.SupportingMember != 0 && c is not ColumnBaseConnection and not SpliceConnection)
            .Select(c => new Junction(c.Node, c.SupportingMember, c.SupportedMember, c.Face))
            .Where(x => x != j && !taken.Contains((x.Node, x.Supported)) && Key(x) == key)];
    }

    /// <summary>O mesmo tipo montado em cada encontro (valores iniciais pelos perfis), com ids a partir do próximo livre.</summary>
    public static IReadOnlyList<SteelConnection> CopyTo(StructuralModel model, string name, IEnumerable<Junction> targets)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(targets);
        var id = model.Connections.Select(c => c.Id).DefaultIfEmpty(0).Max() + 1;
        var made = new List<SteelConnection>();
        foreach (var t in targets)
        {
            if (Candidates(model, id, t).FirstOrDefault(x => x.Name == name && x.Reason is null) is { } c)
            {
                made.Add(c.Connection);
                id++;
            }
        }

        return made;
    }

    private static IEnumerable<(string Name, SteelConnection Connection, bool Rigid, string? Reason)> Candidates(StructuralModel model, int id, Junction j)
    {
        foreach (var o in ConnectionLibrary.Options(model, id, j.Node, j.Supporting, j.Supported, j.Face).Where(o => o.Connection is not null))
            yield return (o.Kind.ToString(), o.Connection!, false, o.Fits ? null : o.Reason);
        foreach (var o in ClassicTemplates.Options(model, id, j.Node, j.Supporting, j.Supported, j.Face))
            yield return (o.Kind.ToString(), o.Connection, o.Rigid, null);
    }
}
