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
    /// <summary>Os tipos para o encontro, os que atendem primeiro, pelo peso; depois os recusados, pelo aproveitamento.</summary>
    public static IReadOnlyList<RankedConnection> Rank(StructuralModel model, IDesignForces forces, Junction j)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(forces);
        var id = model.Connections.Select(c => c.Id).DefaultIfEmpty(0).Max() + 1;
        var beam = model.Members.First(m => m.Id == j.Supported);
        var candidates = Candidates(model, id, j).ToList();
        return candidates.AsParallel().AsOrdered().Select(x =>
            {
                var mass = ConnectionQuantities.Of(model.WithConnections([x.Connection])).SteelMass;
                if (x.Reason is { } refused)
                    return new RankedConnection(x.Name, x.Connection, false, null, refused, mass);
                // A ponta da viga no cálculo decide (ADR 0166): o tipo de outra rigidez nem é verificado.
                if (ConnectionGenerator.Rigid(beam, j.Node, x.Rigid) != x.Rigid)
                    return new RankedConnection(x.Name, x.Connection, false, null,
                        x.Rigid ? "a ponta da viga é articulada no cálculo; esta ligação é rígida" : "a ponta da viga é contínua no cálculo; esta ligação é articulada", mass);
                var check = ConnectionChecks.Run(model.WithConnections([x.Connection]), forces).Single();
                var verdict = check.Trail?.Verdict;
                var reason = check.Problem ?? (verdict is null ? "sem verificação" : !verdict.Ok ? $"não atende ({verdict.Utilization:0.00})" : null);
                return new RankedConnection(x.Name, x.Connection, reason is null, verdict?.Utilization, reason, mass);
            })
            .ToList()
            .OrderBy(r => r.Ok ? 0 : 1)
            .ThenBy(r => r.Ok ? r.Mass : r.Utilization ?? double.MaxValue)
            .ToList();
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
