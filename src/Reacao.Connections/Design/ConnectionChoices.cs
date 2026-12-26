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
            // Chapa estendida e joelho sobem os degraus de chapa e parafuso do gerador pela conta fechada (rápida); a
            // proposta confirma pela malha e sobe mais se ela pedir.
            var top = false;
            if (x.Reason is null && ConnectionGenerator.Rigid(beam, j.Node, x.Rigid) == x.Rigid && Rungs(model, x.Connection) is { } rungs)
            {
                var first = rungs.FirstOrDefault(r => ConnectionChecks.Run(model.WithConnections([r]), forces, closedFormFirst: true).Single().Trail?.Verdict is { Ok: true });
                (x, top) = (x with { Connection = first ?? rungs[^1] }, first is null);
            }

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
            var reason = check.Problem ?? (verdict is null ? "sem verificação" : verdict.Ok ? null : top
                ? $"não atende nem com a chapa e os parafusos mais pesados ({verdict.Utilization:0.00}, governa: {Governing(check.Trail!)}); troque o perfil da viga ou do pilar"
                : $"não atende ({verdict.Utilization:0.00})");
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
    /// <param name="progress">Fração feita (0 a 1), um passo por encontro e um no fim, com as bases.</param>
    public static ConnectionProposal Propose(StructuralModel model, IDesignForces forces, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(forces);
        var taken = model.Connections.Select(c => (c.Node, c.SupportedMember)).ToHashSet();
        var junctions = ConnectionGenerator.Generate(model).Connections
            .Where(c => c.SupportingMember != 0 && c is not ColumnBaseConnection and not SpliceConnection && !taken.Contains((c.Node, c.SupportedMember)))
            .Select(c => new Junction(c.Node, c.SupportingMember, c.SupportedMember, c.Face)).ToList();
        var chosen = new List<SteelConnection>();
        var unresolved = new List<UnresolvedJunction>();
        // A escolha rápida aprova chapa estendida, joelho e cumeeira só pela conta fechada; os elementos finitos podem dar
        // mais (galpão com cargas ×4: joelho 0,77 na conta e 0,82 na malha), então o tipo escolhido passa pela verificação
        // completa antes de entrar na proposta, e o próximo da lista entra se ele não passar.
        bool Passes(SteelConnection c) => ConnectionChecks.Run(model.WithConnections([c]), forces).Single() is { Problem: null, Trail.Verdict.Ok: true };
        // O escolhido e, se a malha reprovar, até três degraus acima dele.
        SteelConnection? Confirmed(SteelConnection c) => c is not GenericConnection || ConnectionChecks.MeshOnly(model, forces, c) ? c
            : (Rungs(model, c) is { } rungs ? rungs.SkipWhile(r => !SameRung(r, c)).Take(4).Cast<SteelConnection>() : [c]).FirstOrDefault(Passes);
        var done = 0;
        foreach (var (j, ranked, best) in junctions.AsParallel().AsOrdered().WithCancellation(cancel)
                     .Select(j =>
                     {
                         var ranked = Rank(model, forces, j);
                         var best = ranked.Where(r => r.Ok).Select(r => Confirmed(r.Connection)).FirstOrDefault(c => c is not null);
                         progress?.Report((double)Interlocked.Increment(ref done) / (junctions.Count + 1));
                         return (j, ranked, best);
                     }).ToList())
        {
            if (best is not null)
                chosen.Add(best);
            else
                unresolved.Add(new UnresolvedJunction(j.Node, j.Supported, ranked.FirstOrDefault(r => r.Ok) is { } r
                    ? $"{r.Name} passa na conta fechada e não nos elementos finitos" : ranked.FirstOrDefault()?.Reason ?? "nenhum modelo pronto cabe no encontro"));
        }

        cancel.ThrowIfCancellationRequested();
        foreach (var b in ConnectionChecks.PreliminaryBases(model, forces))
        {
            if (b.Problem is null && b.Trail?.Verdict is { Ok: true })
                chosen.Add(b.Connection);
            else
                unresolved.Add(new UnresolvedJunction(b.Connection.Node, b.Connection.SupportedMember,
                    b.Problem ?? $"base não atende ({b.Trail?.Verdict?.Utilization:0.00})"));
        }

        progress?.Report(1);
        var id = model.Connections.Select(c => c.Id).DefaultIfEmpty(0).Max();
        return new ConnectionProposal([.. chosen.Select(c => c.WithId(++id))], unresolved);
    }

    /// <summary>
    /// Refazer as pendentes (pedido de 26/12, para depois da troca de perfil): as ligações gravadas que não passam na
    /// verificação completa ou viraram pendência (peça que não cabe mais, barra sem esforço) saem, e cada encontro ou apoio
    /// delas recebe o que <see cref="Propose"/> daria, com o mesmo id. Devolve só as trocas, para o usuário aprovar; o que
    /// não tem tipo que atenda fica em <see cref="ConnectionProposal.Unresolved"/>.
    /// </summary>
    public static ConnectionProposal Redo(StructuralModel model, IDesignForces forces, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(forces);
        var pending = ConnectionChecks.Run(model, forces).Where(r => r.Problem is not null || r.Trail?.Verdict is not { Ok: true })
            .Select(r => r.Connection).Where(c => c is ColumnBaseConnection || c.SupportingMember != 0 && c is not SpliceConnection).ToList();
        if (pending.Count == 0)
            return new ConnectionProposal([], []);
        var gone = pending.Select(c => c.Id).ToHashSet();
        var fresh = Propose(model.WithConnections([.. model.Connections.Where(c => !gone.Contains(c.Id))]), forces, progress, cancel);
        var redone = new List<SteelConnection>();
        foreach (var old in pending)
        {
            if (fresh.Connections.FirstOrDefault(c => c.Node == old.Node && c.SupportedMember == old.SupportedMember && (c is ColumnBaseConnection) == (old is ColumnBaseConnection)) is { } c)
                redone.Add(c.WithId(old.Id));
        }

        return new ConnectionProposal(redone, [.. fresh.Unresolved.Where(u => pending.Any(p => p.Node == u.Node && p.SupportedMember == u.Member))]);
    }

    /// <summary>
    /// Padronização para a fábrica (pedido de 26/12): junta os detalhes da proposta (chapa, cantoneiras ou chapa de
    /// extremidade com os mesmos parafusos e soldas) em poucos repetidos. Cada passo leva todos os encontros de um detalhe
    /// para outro do mesmo tipo que passe em cada um deles (verificação completa, com o encaixe na alma), o que menos pesa a
    /// mais primeiro, enquanto o peso a mais somado ficar até <paramref name="maxExtra"/> do peso dessas ligações. A chapa
    /// de extremidade só troca entre vigas do mesmo perfil (a altura da chapa e a solda da alma seguem a viga), e a base,
    /// entre pilares do mesmo perfil (placa, chumbadores e dente; o bloco fica o de cada um). Modelos prontos ficam como estão.
    /// </summary>
    public static ConnectionProposal Standardize(StructuralModel model, IDesignForces forces, ConnectionProposal proposal, double maxExtra = 0.10, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(forces);
        ArgumentNullException.ThrowIfNull(proposal);
        var list = proposal.Connections.ToArray();
        var sections = model.Members.ToDictionary(m => m.Id, m => m.Section.Name);
        string? Group(SteelConnection c) => c switch
        {
            ShearPlateConnection => "chapa",
            DoubleAngleConnection => "cantoneiras",
            EndPlateConnection e => "extremidade|" + sections.GetValueOrDefault(e.SupportedMember),
            ColumnBaseConnection b => "base|" + sections.GetValueOrDefault(b.Column),
            _ => null,
        };
        var items = Enumerable.Range(0, list.Length).Where(i => Group(list[i]) is not null).ToList();
        var key = items.ToDictionary(i => i, i => Detail(list[i])!);
        var donors = items.GroupBy(i => key[i]).ToDictionary(g => g.Key, g => list[g.First()]);
        var mass = new Dictionary<(int, object), double>();
        var passes = new Dictionary<(int, object), SteelConnection?>();
        double Mass(int i, SteelConnection c) =>
            mass.TryGetValue((i, Detail(c)!), out var m) ? m : mass[(i, Detail(c)!)] = ConnectionQuantities.Of(model.WithConnections([c])).SteelMass;
        SteelConnection? Moved(int i, object detail)
        {
            if (passes.TryGetValue((i, detail), out var c))
                return c;
            c = Transplant(list[i], donors[detail]);
            if (c is not null && ConnectionChecks.Run(model.WithConnections([c]), forces).Single() is not { Problem: null, Trail.Verdict.Ok: true })
                c = null;
            return passes[(i, detail)] = c;
        }

        var budget = maxExtra * items.Sum(i => Mass(i, list[i]));
        var extra = 0.0;
        while (true)
        {
            cancel.ThrowIfCancellationRequested();
            (object From, object To, double Extra)? best = null;
            foreach (var group in items.GroupBy(i => Group(list[i])))
            {
                var used = group.GroupBy(i => key[i]).ToDictionary(g => g.Key, g => g.ToList());
                foreach (var (from, users) in used)
                {
                    foreach (var to in used.Keys.Where(k => !k.Equals(from)))
                    {
                        var moved = users.Select(i => (i, c: Moved(i, to))).ToList();
                        if (moved.Any(x => x.c is null))
                            continue;
                        var delta = moved.Sum(x => Mass(x.i, x.c!) - Mass(x.i, list[x.i]));
                        if (extra + delta <= budget + 1e-12 && (best is null || delta < best.Value.Extra))
                            best = (from, to, delta);
                    }
                }
            }

            if (best is not { } move)
                break;
            foreach (var i in items.Where(i => key[i].Equals(move.From)).ToList())
            {
                list[i] = Moved(i, move.To)!;
                key[i] = move.To;
            }

            extra += move.Extra;
        }

        return proposal with { Connections = list };
    }

    /// <summary>O passo folha de maior aproveitamento da verificação.</summary>
    private static string Governing(Reacao.Codes.Trail.CalcStep root) =>
        root.All().Where(x => x.Steps.Count == 0 && x.Verdict is not null).MaxBy(x => x.Verdict!.Utilization)?.Title ?? root.Title;

    /// <summary>Os degraus de chapa e parafuso do gerador para a chapa estendida e o joelho, do mais leve ao mais pesado; nulo nos outros tipos.</summary>
    private static IReadOnlyList<GenericConnection>? Rungs(StructuralModel model, SteelConnection c) => c is not GenericConnection g ? null : g.Template switch
    {
        nameof(ClassicTemplates.ExtendedEndPlate) => [.. ConnectionSizing.PlateRungs.Select(r =>
            ClassicTemplates.ExtendedEndPlate(model, g.Id, g.Node, g.SupportingMember, g.SupportedMember, g.Face, r.Thickness, r.Diameter))],
        nameof(ClassicTemplates.HaunchedKnee) => [.. ConnectionSizing.PlateRungs.Select(r =>
            ClassicTemplates.HaunchedKnee(model, g.Id, g.Node, g.SupportingMember, g.SupportedMember, r.Thickness, r.Diameter, face: g.Face))],
        _ => null,
    };

    /// <summary>Mesma espessura de chapa e mesmo diâmetro de parafuso.</summary>
    private static bool SameRung(GenericConnection a, SteelConnection b) => b is GenericConnection g
        && a.Operations.OfType<PlateOperation>().First().Thickness == g.Operations.OfType<PlateOperation>().First().Thickness
        && a.Operations.OfType<BoltOperation>().First().Layout.Diameter == g.Operations.OfType<BoltOperation>().First().Layout.Diameter;

    /// <summary>O detalhe da ligação (peças, parafusos e soldas), sem o encontro; nulo nos tipos que a padronização não troca.</summary>
    public static object? Detail(SteelConnection c) => c switch
    {
        ShearPlateConnection p => (p.Plate, p.Bolts, p.Weld),
        DoubleAngleConnection a => (a.Angles, a.BeamBolts, a.SupportBolts),
        EndPlateConnection e => (e.Plate, e.Bolts, e.FlangeWeld, e.WebWeld),
        ColumnBaseConnection b => (b.Type, b.Anchors, b.AnchorDiameter, b.A1, b.A2, b.PlateThickness, b.PlateSteel, b.AnchorSteel, b.AnchorArm, b.ShearLug),
        _ => null,
    };

    /// <summary>O detalhe de <paramref name="donor"/> montado no encontro de <paramref name="c"/>.</summary>
    private static SteelConnection? Transplant(SteelConnection c, SteelConnection donor) => (c, donor) switch
    {
        (ShearPlateConnection p, ShearPlateConnection d) => new ShearPlateConnection(p.Id, p.Node, p.SupportingMember, p.SupportedMember, p.Face, d.Plate, d.Bolts, d.Weld),
        (DoubleAngleConnection a, DoubleAngleConnection d) => new DoubleAngleConnection(a.Id, a.Node, a.SupportingMember, a.SupportedMember, a.Face, d.Angles, d.BeamBolts, d.SupportBolts),
        (EndPlateConnection e, EndPlateConnection d) => new EndPlateConnection(e.Id, e.Node, e.SupportingMember, e.SupportedMember, e.Face, d.Plate, d.Bolts, d.FlangeWeld, d.WebWeld),
        // O bloco (f_ck e A_2/A_1) é da fundação de cada pilar: fica o dele.
        (ColumnBaseConnection b, ColumnBaseConnection d) => new ColumnBaseConnection(b.Id, b.Node, b.Column, d.Type, d.Anchors, d.AnchorDiameter, d.A1, d.A2,
            d.PlateThickness, d.PlateSteel, d.AnchorSteel, b.Fck, b.ConcreteAreaRatio) { AnchorArm = d.AnchorArm, ShearLug = d.ShearLug },
        _ => null,
    };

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
