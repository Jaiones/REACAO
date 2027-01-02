using Reacao.Codes.Design;
using Reacao.Codes.Trail;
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
public sealed record UnresolvedJunction(int Node, int Member, string Reason)
{
    /// <summary>A verificação que não passou, para juntar os encontros de mesmo motivo; nula quando o motivo já é geral.</summary>
    public string? Kind { get; init; }
}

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
    public static IReadOnlyList<RankedConnection> Rank(StructuralModel model, IDesignForces forces, Junction j, bool mesh = false) => Ranking(model, forces, j, mesh, false);

    /// <param name="first">Quando só a malha resolve, para no primeiro tipo que atende, do mais leve ao mais pesado: a proposta
    /// do projeto só usa ele (os 12 consolos do galpão com ponte rodavam 4 malhas cada um).</param>
    private static IReadOnlyList<RankedConnection> Ranking(StructuralModel model, IDesignForces forces, Junction j, bool mesh, bool first)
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
        // A chapa de cisalhamento lê também a maior normal, como na verificação.
        var axial = ConnectionForces.At(model, forces, candidates[0].Connection, ForceFilter.All).Where(e => e.Member == beam.Id).Select(e => Math.Abs(e.Forces.N)).DefaultIfEmpty(0).Max();
        var scale = MinimumForce.BeamScale(model, forces, beam, Math.Sqrt(shear * shear + axial * axial));
        (shear, axial) = (shear * scale, axial * scale);
        RankedConnection Check((string Name, SteelConnection Connection, bool Rigid, string? Reason) x, bool withMesh)
        {
            if (x.Reason is null && x.Connection is ShearPlateConnection or DoubleAngleConnection or EndPlateConnection)
                x = x with { Connection = ConnectionSizing.Size(model, [x.Connection], shear, axial) };
            // Chapa estendida e joelho sobem os degraus de chapa e parafuso do gerador pela conta fechada (rápida); a
            // proposta confirma pela malha e sobe mais se ela pedir.
            var top = false;
            if (x.Reason is null && (withMesh || !meshOnly.Contains(x.Name)) && ConnectionGenerator.Rigid(beam, j.Node, x.Rigid) == x.Rigid && Rungs(model, x.Connection) is { } rungs)
            {
                var rung = rungs.FirstOrDefault(r => ConnectionChecks.Alone(model, r, forces, closedFormFirst: true).Trail?.Verdict is { Ok: true });
                (x, top) = (x with { Connection = rung ?? rungs[^1] }, rung is null);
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
            var check = ConnectionChecks.Alone(model, x.Connection, forces, closedFormFirst: true);
            var verdict = check.Trail?.Verdict;
            var reason = check.Problem ?? (verdict is null ? "sem verificação" : verdict.Ok ? null : top
                ? $"não atende nem com {(x.Name == nameof(ClassicTemplates.WeldedBeam) ? "a solda maior" : "a chapa e os parafusos mais pesados")} ({verdict.Utilization:0.00}, governa: {Governing(check.Trail!)}); troque o perfil da viga ou do pilar"
                : $"não atende ({verdict.Utilization:0.00})");
            return new RankedConnection(x.Name, x.Connection, reason is null, verdict?.Utilization, reason, mass);
        }

        var ranked = candidates.AsParallel().AsOrdered().Select(x => Check(x, mesh)).ToList();
        if (!mesh && !ranked.Any(r => r.Ok) && first)
        {
            foreach (var i in Enumerable.Range(0, ranked.Count).Where(i => meshOnly.Contains(ranked[i].Name)).OrderBy(i => ranked[i].Mass).ToList())
            {
                ranked[i] = Check(candidates[i], true);
                if (ranked[i].Ok)
                    break;
            }
        }
        else if (!mesh && !ranked.Any(r => r.Ok) && meshOnly.Count > 0)
        {
            ranked = [.. candidates.Zip(ranked).AsParallel().AsOrdered().Select(p => meshOnly.Contains(p.First.Name) ? Check(p.First, true) : p.Second)];
        }

        return [.. ranked.OrderBy(r => r.Ok ? 0 : 1).ThenBy(r => r.Ok ? r.Mass : r.Utilization ?? double.MaxValue)];
    }

    /// <summary>
    /// Proposta para o projeto inteiro, para o usuário aprovar antes de gravar: em cada encontro viga–apoio sem ligação,
    /// o tipo mais leve que atende (<see cref="Rank"/>), e em cada apoio sem ligação a base pré-dimensionada que atende
    /// (<see cref="ConnectionChecks.PreliminaryBases"/>). O resto (nó de treliça e de tubo, diagonal, terça, cumeeira, escada)
    /// vem do gerador (<see cref="ConnectionGenerator.GeneratePreferred"/>), e só entra o que atende. Ids a partir do próximo livre.
    /// </summary>
    /// <param name="progress">Fração feita (0 a 1), um passo por encontro e um no fim, com as bases.</param>
    public static ConnectionProposal Propose(StructuralModel model, IDesignForces forces, IProgress<double>? progress = null, CancellationToken cancel = default) =>
        Choose(model, forces, progress, rest: true, cancel);

    /// <param name="rest">Inclui o que vem do gerador; <see cref="Redo"/> o pede só nos nós dele.</param>
    private static ConnectionProposal Choose(StructuralModel model, IDesignForces forces, IProgress<double>? progress, bool rest, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(forces);
        var taken = model.Connections.SelectMany(ConnectionGenerator.Joined).ToHashSet();
        var unresolved = new List<UnresolvedJunction>();
        var junctions = ConnectionGenerator.Junctions(model, unresolved.Add).Where(j => !taken.Contains((j.Node, j.Supported))).ToList();
        // Viga que segue através da principal: uma ligação só para os dois lados, proposta no primeiro.
        junctions = [.. junctions.Where((j, i) => j.Face != SupportFace.GirderWeb || Across(model, j.Node, model.Members.First(m => m.Id == j.Supported)) is not { } other
            || !junctions.Take(i).Any(x => x.Node == j.Node && x.Supported == other.Id))];
        var chosen = new List<SteelConnection>();
        // A escolha rápida aprova chapa estendida, joelho e cumeeira só pela conta fechada; os elementos finitos podem dar
        // mais (galpão com cargas ×4: joelho 0,77 na conta e 0,82 na malha), então o tipo escolhido passa pela verificação
        // completa antes de entrar na proposta, e o próximo da lista entra se ele não passar.
        // A diagonal presa na viga junto ao pilar passa a força dela pela ligação da viga: a proposta já conta com ela,
        // mesmo antes de o contraventamento ter ligação.
        var braces = Model.BracingTemplates.Generate(model, new ConnectionPreference(), forces).Connections;
        var loaded = model.WithConnections([.. model.Connections, .. braces]);
        bool Passes(SteelConnection c) => ConnectionChecks.Alone(loaded, c, forces) is { Problem: null, Trail.Verdict.Ok: true };
        // O escolhido e, se a malha reprovar, até três degraus acima dele.
        // 'floor': degrau já confirmado num encontro de mesma geometria, de onde a subida começa se for acima deste.
        SteelConnection? Confirmed(SteelConnection c, SteelConnection? floor = null)
        {
            if (c is not GenericConnection || ConnectionChecks.MeshOnly(model, forces, c))
                return c;
            if (Rungs(model, c) is not { } rungs)
                return Passes(c) ? c : null;
            return rungs.Skip(StartRung(rungs, c, floor)).Take(4).FirstOrDefault(Passes);
        }
        // Encontros com a mesma geometria (pórticos repetidos ou espelhados) sobem os degraus pela malha uma vez só: o de
        // degrau mais alto na conta fechada vai primeiro, e os outros começam no degrau confirmado dele, cada um ainda
        // confirmado pela verificação completa (galpão com cargas ×3: 241 s antes, cada degrau reprovado custa 20 a 30 s).
        // Um irmão com menos esforço pode ficar um degrau acima do mínimo dele, como na padronização.
        var done = 0;
        var results = junctions.AsParallel().WithCancellation(cancel).Select(j => (j, Ranked: Ranking(loaded, forces, j, mesh: false, first: true))).ToList()
            .GroupBy(x => Twin(model, x.j)).AsParallel().WithCancellation(cancel).SelectMany(group =>
            {
                var members = group.OrderByDescending(x => Height(model, x.Ranked)).ToList();
                var (j0, ranked0) = members[0];
                var best0 = ranked0.Where(r => r.Ok).Select(r => Confirmed(r.Connection)).FirstOrDefault(c => c is not null);
                progress?.Report((double)Interlocked.Increment(ref done) / (junctions.Count + 1));
                return members.Skip(1).AsParallel().Select(x =>
                {
                    var best = x.Ranked.Where(r => r.Ok).Select(r => Confirmed(r.Connection, best0)).FirstOrDefault(c => c is not null);
                    progress?.Report((double)Interlocked.Increment(ref done) / (junctions.Count + 1));
                    return (x.j, x.Ranked, best);
                }).Append((j0, ranked0, best0)).ToList();
            }).ToList();
        var order = junctions.Select((j, i) => (j, i)).ToDictionary(x => x.j, x => x.i);
        foreach (var (j, ranked, best) in results.OrderBy(r => order[r.Item1]))
        {
            if (best is not null)
            {
                // Peças de duas ligações do nó que se cruzam: cada uma passa sozinha e as duas juntas não montam. Fica o
                // próximo tipo que atende sem cruzar as que o nó já tem.
                var around = model.Connections.Concat(chosen).Where(c => c.Node == j.Node).ToList();
                if (around.Count == 0 || !Crosses(model, around, best))
                    chosen.Add(best);
                else if ((ranked.Any(r => r.Ok && ConnectionChecks.MeshOnly(model, forces, r.Connection)) ? Rank(loaded, forces, j) : ranked)
                    .Where(r => r.Ok).Select(r => r.Connection).Where(c => !Crosses(model, around, c)).Select(c => Confirmed(c))
                    .FirstOrDefault(c => c is not null && !Crosses(model, around, c)) is { } other)
                    chosen.Add(other);
                else
                    unresolved.Add(new UnresolvedJunction(j.Node, j.Supported, "as peças de todos os tipos que atendem cruzam as de outra ligação do nó: mude a altura de uma das vigas ou modele a ligação"));
            }
            else
                unresolved.Add(new UnresolvedJunction(j.Node, j.Supported, ranked.FirstOrDefault(r => r.Ok) is { } r
                    ? $"{r.Name} passa na conta fechada e não nos elementos finitos" : Why(ranked, j)));
        }

        // A cartela da diagonal que passa pela viga proposta entra junto, gerada de novo com a ligação escolhida no nó: sem
        // ela, a verificação leria a viga sozinha. A que cruzaria outra peça do nó fica para o gerador de contraventamentos.
        var hung = chosen.Where(c => ConnectionForces.Carried(loaded, c).Any(m => m.Design?.Role is MemberRole.Brace or MemberRole.Tie)).ToList();
        if (hung.Count > 0)
        {
            var placed = model.Connections.Concat(chosen).ToList();
            var again = Model.BracingTemplates.Generate(model.WithConnections(placed), new ConnectionPreference(), forces, nodes: hung.Select(c => c.Node).ToHashSet()).Connections;
            chosen.AddRange(again.Where(b => hung.Any(c => c.Node == b.Node && c.SupportedMember == b.SupportingMember)
                && model.Members.FirstOrDefault(m => m.Id == b.SupportedMember)?.Design?.Role is MemberRole.Brace or MemberRole.Tie
                && !Crosses(model, [.. placed.Where(c => c.Node == b.Node)], b)).ToList());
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

        cancel.ThrowIfCancellationRequested();
        var failed = new List<SteelConnection>();
        if (rest)
        {
            var next = model.Connections.Select(c => c.Id).DefaultIfEmpty(0).Max();
            var so = model.WithConnections([.. model.Connections, .. chosen.Select(c => c.WithId(++next))]);
            var refused = unresolved.Select(u => (u.Node, u.Member)).ToHashSet();
            var others = ConnectionGenerator.GeneratePreferred(so, new ConnectionPreference(), forces).Connections
                .Where(c => c is not ColumnBaseConnection && !refused.Contains((c.Node, c.SupportedMember))).ToList();
            // O nó soldado de tubo depois das outras: ele só conta com a cartela do contraventamento que passou.
            static bool Tube(SteelConnection c) => c is GenericConnection { Template: nameof(Model.BracingTemplates.TubeJoint) };
            var whole = so.WithConnections([.. so.Connections, .. others]);
            var plain = others.Where(c => !Tube(c)).AsParallel().AsOrdered().WithCancellation(cancel).Select(c => (c, Check: ConnectionChecks.Alone(whole, c, forces))).ToList();
            var passed = so.WithConnections([.. so.Connections, .. plain.Where(x => x.Check is { Problem: null, Trail.Verdict.Ok: true }).Select(x => x.c)]);
            foreach (var (c, check) in plain.Concat(others.Where(Tube).AsParallel().AsOrdered().WithCancellation(cancel).Select(c => (c, Check: ConnectionChecks.Alone(passed, c, forces)))).ToList())
            {
                if (check is { Problem: null, Trail.Verdict.Ok: true })
                    chosen.Add(c);
                else if (Tube(c) && check.Trail?.All().Any(t => t.Id == BracingDesign.MultiplanarId) == false && Model.BracingTemplates.GussetInstead(model, forces, (GenericConnection)c) is { } gusset
                    && ConnectionChecks.Alone(passed, gusset, forces) is { Problem: null, Trail.Verdict.Ok: true }
                    && (passed.Connections.Where(x => x.Node == c.Node).ToList() is not { Count: > 0 } around || !Crosses(model, around, gusset)))
                    // O nó soldado não atende e a cartela no banzo sim (a saída recomendada na ficha): a proposta já vem com ela.
                    // Nó com diagonais em vários planos fica pendente: uma chapa só não recebe todas.
                    chosen.Add(gusset);
                else
                {
                    unresolved.Add(check.Problem is { } problem ? new UnresolvedJunction(c.Node, c.SupportedMember, problem) : Failure(c, check.Trail!));
                    failed.Add(c);
                }
            }
        }

        // Apoio de pilar de aço sem base proposta (2 U em caixão, tubo, cantoneira): aviso, e não omissão em silêncio.
        var settled = model.Connections.Select(c => c.Node).Concat(chosen.Select(c => c.Node)).Concat(unresolved.Select(u => u.Node)).ToHashSet();
        foreach (var node in ConnectionGenerator.Bearing(model).Where(n => !settled.Contains(n)).Order())
        {
            if (model.Members.Where(m => (m.Start.Id == node || m.End.Id == node) && m.Material.Kind == MaterialKind.Steel).ToList() is [var column]
                && Math.Abs(column.End.Z - column.Start.Z) >= Math.Cos(25 * Math.PI / 180) * column.Length)
            {
                unresolved.Add(new UnresolvedJunction(node, column.Id,
                    $"base não proposta: o pré-dimensionamento só faz base de perfil I de catálogo, e o pilar é {column.Section.Name}; modele a base"));
            }
        }

        // Ponta de barra que nenhum modelo pronto ligou (perfil composto, terça I no banzo de tubo): aviso, e não omissão em
        // silêncio (galpão de Pinheiro, 27/12: 9 das 33 barras da tesoura; galpão com módulo de 8 m, 02/01: as terças todas).
        var made = model.Connections.Concat(chosen);
        // As barras da ligação que não atende já têm o aviso dela.
        var covered = made.Concat(failed).SelectMany(c => new[] { c.SupportedMember, c.SupportingMember }.Concat((c as GenericConnection)?.OtherMembers ?? []).Select(m => (c.Node, m)))
            .Concat(unresolved.Select(u => (u.Node, u.Member))).ToHashSet();
        var at = model.Members.Where(m => m.Material.Kind == MaterialKind.Steel).SelectMany(m => new[] { m.Start.Id, m.End.Id }.Select(k => (k, m))).ToLookup(x => x.k, x => x.m);
        // A barra que segue pelo nó (viga contínua, banzo que dobra pouco) não tem ponta ali; a terça que segue sobre o apoio ainda se prende nele.
        bool Continues(Member m, int k) => at[k].Any(o => o != m && o.Section.Name == m.Section.Name
                && Vector3.Dot(Model.BracingTemplates.Direction(o, k), Model.BracingTemplates.Direction(m, k)) < -Math.Cos(Model.BracingTemplates.Kink))
            && !(m.Design?.Role == MemberRole.Purlin && at[k].Any(o => o.Design?.Role is not (MemberRole.Purlin or MemberRole.Brace or MemberRole.Tie)));
        // O pilar por último, e só no nó ainda sem aviso: a viga sem ligação nele já diz o que falta.
        static bool Upright(Member m) => Math.Abs(m.End.Z - m.Start.Z) >= 0.9 * m.Length;
        foreach (var m in model.Members.Where(m => m.Material.Kind == MaterialKind.Steel).OrderBy(Upright).ThenBy(m => m.Id))
        {
            foreach (var node in new[] { m.Start.Id, m.End.Id }.Where(k => !covered.Contains((k, m.Id)) && at[k].Any(o => o != m) && !Continues(m, k)
                && !(Upright(m) && unresolved.Any(u => u.Node == k))))
            {
                unresolved.Add(new UnresolvedJunction(node, m.Id, m.Section.Profile?.Arrangement is not null && BracingDesign.Footprint(m) is null
                    ? $"ligação não proposta: {m.Section.Name} é perfil composto que nenhum modelo pronto liga (na cartela, só duas cantoneiras costas com costas ou pelos vértices); modele a ligação"
                    : $"ligação não proposta: nenhum modelo pronto liga {m.Section.Name} a {string.Join(" e ", at[node].Where(o => o != m).Select(o => o.Section.Name).Distinct().Take(2))} neste nó; modele a ligação"));
            }
        }

        progress?.Report(1);
        var id = model.Connections.Select(c => c.Id).DefaultIfEmpty(0).Max();
        return new ConnectionProposal([.. chosen.Select(c => c.WithId(++id))], unresolved);
    }

    /// <summary>O passo que mais reprova, com o comentário dele (domínio de validade, peça que falta); o aproveitamento quando há um.</summary>
    private static UnresolvedJunction Failure(SteelConnection c, CalcStep trail)
    {
        var worst = trail.All().Where(s => s.Verdict is { Ok: false } && !s.Steps.Any(x => x.Verdict is { Ok: false })).MaxBy(s => s.Verdict!.Utilization) ?? trail;
        var u = worst.Verdict?.Utilization ?? 0;
        // A saída que a verificação já achou (tubo de parede mais grossa, chapa de reforço): a primeira frase, sem o porquê.
        var fix = trail.All().FirstOrDefault(s => s.Title == "Saída proposta")?.Comment is { } text && text.StartsWith("Recomendado: ", StringComparison.Ordinal)
            ? $". {text.Split(". ")[0]}" : "";
        return new(c.Node, c.SupportedMember, $"não atende: {worst.Title}{(u < 50 ? $" ({u:0.00})" : "")}{(string.IsNullOrWhiteSpace(worst.Comment) ? "" : ". " + worst.Comment.TrimEnd('.'))}{fix}") { Kind = worst.Title };
    }

    /// <summary>A ligação cruza peças das outras do mesmo nó (<see cref="ConnectionInterference"/>).</summary>
    private static bool Crosses(StructuralModel model, IReadOnlyList<SteelConnection> around, SteelConnection c)
    {
        var id = around.Max(x => x.Id) + 1;
        // Os encontros da proposta ainda têm todos o mesmo número.
        var list = around.Select((x, i) => x.WithId(id + 1 + i)).Append(c.WithId(id)).ToList();
        return ConnectionInterference.Find(model.WithConnections(list)).Any(x => x.ConnectionA == id || x.ConnectionB == id);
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
            .Select(r => r.Connection).ToList();
        if (pending.Count == 0)
            return new ConnectionProposal([], []);
        var gone = pending.Select(c => c.Id).ToHashSet();
        var fresh = Choose(model.WithConnections([.. model.Connections.Where(c => !gone.Contains(c.Id))]), forces, progress, rest: false, cancel);
        var redone = new List<SteelConnection>();
        foreach (var old in pending)
        {
            if (fresh.Connections.FirstOrDefault(c => c.Node == old.Node && c.SupportedMember == old.SupportedMember && (c is ColumnBaseConnection) == (old is ColumnBaseConnection)) is { } c)
                redone.Add(c.WithId(old.Id));
        }

        // Contraventamento, terça e corrente: o gerador refaz pelo mesmo modelo, com os esforços de agora, e só entra o que atende.
        var others = pending.OfType<GenericConnection>().Where(c => !redone.Any(r => r.Id == c.Id)).ToList();
        if (others.Count > 0)
        {
            static string Key(SteelConnection c) => $"{c.Node}|{(c as GenericConnection)?.Template}|{string.Join(",", ((c as GenericConnection)?.OtherMembers ?? []).Append(c.SupportedMember).Append(c.SupportingMember).Order())}";
            var kept = model.WithConnections([.. model.Connections.Where(c => !gone.Contains(c.Id))]);
            var again = Model.BracingTemplates.Generate(kept, new ConnectionPreference(), forces, nodes: others.Select(c => c.Node).ToHashSet()).Connections.ToLookup(Key);
            redone.AddRange(others.AsParallel().AsOrdered().WithCancellation(cancel)
                .Select(old => again[Key(old)].Select(c => (c is GenericConnection g ? Model.PurlinTemplates.Clear(kept, g, kept.Connections) : c).WithId(old.Id)).FirstOrDefault(c => ConnectionChecks.Alone(kept, c, forces) is { Problem: null, Trail.Verdict.Ok: true }))
                .OfType<SteelConnection>());
        }

        // Toda pendente sai refeita ou apontada: emenda e as outras que a proposta não monta também.
        var ids = redone.Select(c => c.Id).ToHashSet();
        return new ConnectionProposal(redone, [.. pending.Where(p => !ids.Contains(p.Id)).Select(p =>
            fresh.Unresolved.FirstOrDefault(u => p.Node == u.Node && p.SupportedMember == u.Member)
            ?? new UnresolvedJunction(p.Node, p.SupportedMember, $"a ligação {p.Id} não passa e este tipo não é refeito sozinho: ajuste as medidas ou gere a ligação de novo"))]);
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
            if (c is not null && ConnectionChecks.Alone(model, c, forces) is not { Problem: null, Trail.Verdict.Ok: true })
                c = null;
            return passes[(i, detail)] = c;
        }

        var crossing = new HashSet<(object, object)>(); // trocas que cruzariam peças de outra ligação do nó
        bool Mounts(List<int> users, object to)
        {
            var nodes = users.Select(i => list[i].Node).ToHashSet();
            var after = list.Select((c, i) => (i, c: users.Contains(i) ? Moved(i, to)! : c)).Where(x => nodes.Contains(x.c.Node)).ToList();
            return users.All(i => after.Where(x => x.i != i && x.c.Node == list[i].Node).Select(x => x.c)
                .Concat(model.Connections.Where(c => c.Node == list[i].Node)).ToList() is not { Count: > 0 } around || !Crosses(model, around, Moved(i, to)!));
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
                    foreach (var to in used.Keys.Where(k => !k.Equals(from) && !crossing.Contains((from, k))))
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
            var moving = items.Where(i => key[i].Equals(move.From)).ToList();
            if (!Mounts(moving, move.To))
            {
                crossing.Add((move.From, move.To));
                continue;
            }

            foreach (var i in moving)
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
    /// <summary>
    /// Motivo do encontro sem tipo. Quando só sobram as articuladas recusadas pela ponta contínua, diz que falta modelo pronto
    /// rígido naquela face (viga contínua chegando na alma do pilar, na galeria do pórtico espacial), em vez do motivo da
    /// primeira articulada.
    /// </summary>
    internal static string Why(IReadOnlyList<RankedConnection> ranked, Junction j)
    {
        const string continuous = "a ponta da viga é contínua no cálculo; esta ligação é articulada";
        var tested = ranked.Where(r => r.Reason is not { } why || !why.StartsWith("só pelos elementos finitos", StringComparison.Ordinal)
            && !why.StartsWith("não cabe entre as mesas do pilar", StringComparison.Ordinal)).ToList();
        if (tested.Count > 0 && tested.All(r => r.Reason == continuous))
        {
            // Só o pilar tubular tem um tipo único (a viga soldada na parede não cabe inclinada, fora do esquadro ou com mesa mais larga que o tubo).
            var face = j.Face switch { SupportFace.ColumnWeb => "na alma do pilar", SupportFace.GirderWeb => "na alma da viga de apoio", _ => ranked.Count == 1 ? "no pilar tubular (a viga soldada na parede pede viga no nível, no esquadro com a face e de mesa até a largura do tubo)" : "na mesa do pilar" };
            return $"a ponta da viga é contínua no cálculo e não há modelo pronto rígido {face}; solte a ponta (articulada) ou use a ligação genérica";
        }

        return ranked.FirstOrDefault()?.Reason ?? "nenhum modelo pronto cabe no encontro";
    }

    /// <summary>
    /// Chave dos encontros de mesma geometria: face e, para cada barra do nó, papel, perfil, aço, giro, excentricidade e
    /// direção em valor absoluto (pórtico transladado ou espelhado). Os esforços ficam de fora: cada um é verificado.
    /// </summary>
    private static string Twin(StructuralModel model, Junction j)
    {
        var sb = new System.Text.StringBuilder().Append(j.Face).Append('|');
        foreach (var m in model.Members.Where(m => m.Start.Id == j.Node || m.End.Id == j.Node)
                     .OrderBy(m => m.Id == j.Supporting ? 0 : m.Id == j.Supported ? 1 : 2).ThenBy(m => m.Id))
        {
            var atStart = m.Start.Id == j.Node;
            var (near, far) = atStart ? (m.Start, m.End) : (m.End, m.Start);
            var (dx, dy, dz) = (far.X - near.X, far.Y - near.Y, far.Z - near.Z);
            var length = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            var section = atStart ? m.Section : m.SectionAtEnd ?? m.Section;
            sb.Append(m.Id == j.Supporting ? 'A' : m.Id == j.Supported ? 'B' : 'C').Append(section.Name).Append('/').Append(m.Material.Name)
                .Append('/').Append(m.RollAngle.ToString("F4")).Append(atStart ? m.OffsetAtStart : m.OffsetAtEnd)
                .Append('/').Append(string.Join(",", new[] { dx, dy, dz }.Select(v => Math.Abs(v / length).ToString("F4")))).Append('|');
        }

        return sb.ToString();
    }

    /// <summary>Onde a subida pela malha começa: no degrau de <paramref name="c"/> ou no de <paramref name="floor"/> (mesmo modelo pronto), o mais alto.</summary>
    internal static int StartRung(IReadOnlyList<GenericConnection> rungs, SteelConnection c, SteelConnection? floor)
    {
        var own = rungs.ToList().FindIndex(r => SameRung(r, c));
        var shared = floor is GenericConnection f && c is GenericConnection g && f.Template == g.Template ? rungs.ToList().FindIndex(r => SameRung(r, f)) : -1;
        return Math.Max(0, Math.Max(own, shared));
    }

    /// <summary>Degrau do primeiro tipo que atende (para ordenar os encontros de mesma geometria); -1 sem tipo.</summary>
    private static double Height(StructuralModel model, IReadOnlyList<RankedConnection> ranked) =>
        ranked.FirstOrDefault(r => r.Ok) is not { } r ? -1
            : (Rungs(model, r.Connection) is { } rungs ? rungs.FindIndex(x => SameRung(x, r.Connection)) : 0) + (r.Utilization ?? 0) / 10;

    internal static List<GenericConnection>? Rungs(StructuralModel model, SteelConnection c) => c is not GenericConnection g ? null : g.Template switch
    {
        nameof(ClassicTemplates.ExtendedEndPlate) => [.. ConnectionSizing.PlateRungs.Select(r =>
            ClassicTemplates.ExtendedEndPlate(model, g.Id, g.Node, g.SupportingMember, g.SupportedMember, g.Face, r.Thickness, r.Diameter))],
        nameof(ClassicTemplates.HaunchedKnee) => [.. ConnectionSizing.PlateRungs.Select(r =>
            ClassicTemplates.HaunchedKnee(model, g.Id, g.Node, g.SupportingMember, g.SupportedMember, r.Thickness, r.Diameter, face: g.Face))],
        nameof(ClassicTemplates.WebContinuity) when model.Members.FirstOrDefault(m => m.Id == g.SupportedMember) is { } beam => [.. ClassicTemplates.ContinuityRungs(beam).Select(r =>
            ClassicTemplates.WebContinuity(model, g.Id, g.Node, g.SupportingMember, g.SupportedMember, r.Thickness, r.Diameter))],
        nameof(ClassicTemplates.SkewedClipAngle) => [.. ClassicTemplates.SkewedRungs.Select(r =>
            ClassicTemplates.SkewedClipAngle(model, g.Id, g.Node, g.SupportingMember, g.SupportedMember, g.Face, r.Thickness, diameter: r.Diameter))],
        nameof(ClassicTemplates.WeldedBeam) when TubeMomentDesign.Applies(model, g) => [.. ClassicTemplates.WeldLegs.Select(leg =>
            ClassicTemplates.WeldedBeam(model, g.Id, g.Node, g.SupportingMember, g.SupportedMember, leg))],
        nameof(ClassicTemplates.MomentBeamToBeam) => [.. ThroughRungs.Select(r =>
            ClassicTemplates.MomentBeamToBeam(model, g.Id, g.Node, g.SupportingMember, g.SupportedMember, g.OtherMembers![0], r.Thickness, r.Diameter))],
        _ => null,
    };

    /// <summary>Degraus da rígida viga–viga: espessura das chapas das mesas e diâmetro (m). Começa em 16 mm, que cabe na mesa de 100 mm.</summary>
    private static readonly (double Thickness, double Diameter)[] ThroughRungs = [(0.0095, 0.016), (0.0125, 0.016), (0.0125, 0.020), (0.016, 0.020), (0.019, 0.022), (0.025, 0.024)];

    /// <summary>A viga alinhada do outro lado da principal, também contínua no nó; nula se não houver.</summary>
    internal static Member? Across(StructuralModel model, int node, Member beam) =>
        !ConnectionGenerator.Rigid(beam, node, false) ? null : model.Members.FirstOrDefault(m => m != beam && (m.Start.Id == node || m.End.Id == node)
            && ConnectionChecks.Dimension(m, "d") is not null && ConnectionGenerator.Rigid(m, node, false)
            && Vector3.Dot(Model.BracingTemplates.Direction(m, node), Model.BracingTemplates.Direction(beam, node)) < -0.999);

    /// <summary>A ligação rígida da viga que segue através da alma da principal (<see cref="ClassicTemplates.MomentBeamToBeam"/>); nula se não segue ou não cabe.</summary>
    internal static GenericConnection? ThroughGirder(StructuralModel model, int id, int node, int girder, Member beam)
    {
        if (Across(model, node, beam) is not { } other)
            return null;
        try
        {
            return ClassicTemplates.MomentBeamToBeam(model, id, node, girder, beam.Id, other.Id, ThroughRungs[0].Thickness, ThroughRungs[0].Diameter);
        }
        catch (ArgumentException)
        {
            // Alturas diferentes, ou a viga com as chapas não passa entre as mesas da principal.
            return null;
        }
    }

    /// <summary>Mesma espessura de chapa e mesmo diâmetro de parafuso; na viga soldada, que não tem chapa, o mesmo filete.</summary>
    private static bool SameRung(GenericConnection a, SteelConnection b) => b is GenericConnection g && (a.Template == nameof(ClassicTemplates.WeldedBeam)
        ? a.Operations.OfType<WeldOperation>().First().Weld.Leg == g.Operations.OfType<WeldOperation>().FirstOrDefault()?.Weld.Leg
        : a.Operations.OfType<PlateOperation>().First().Thickness == g.Operations.OfType<PlateOperation>().First().Thickness
        && a.Operations.OfType<PlateOperation>().Max(o => o.Thickness) == g.Operations.OfType<PlateOperation>().Max(o => o.Thickness)
        && a.Operations.OfType<StiffenerOperation>().Select(o => o.Thickness).DefaultIfEmpty(0).Max() == g.Operations.OfType<StiffenerOperation>().Select(o => o.Thickness).DefaultIfEmpty(0).Max()
        && a.Operations.OfType<BoltOperation>().First().Layout.Diameter == g.Operations.OfType<BoltOperation>().First().Layout.Diameter);

    /// <summary>O detalhe da ligação (peças, parafusos e soldas), sem o encontro; nulo na ligação genérica.</summary>
    public static object? Detail(SteelConnection c) => c switch
    {
        ShearPlateConnection p => (p.Plate, p.Bolts, p.Weld),
        DoubleAngleConnection a => (a.Angles, a.BeamBolts, a.SupportBolts),
        EndPlateConnection e => (e.Plate, e.Bolts, e.FlangeWeld, e.WebWeld),
        SpliceConnection s => (s.FlangePlate, s.FlangeBolts, s.WebPlate, s.WebBolts),
        ColumnBaseConnection b => (b.Type, b.Anchors, b.AnchorDiameter, b.A1, b.A2, b.PlateThickness, b.PlateSteel, b.AnchorSteel, b.AnchorArm, b.ShearLug, b.WeldLeg),
        _ => null,
    };

    /// <summary>O detalhe de <paramref name="donor"/> montado no encontro de <paramref name="c"/>.</summary>
    internal static SteelConnection? Transplant(SteelConnection c, SteelConnection donor) => (c, donor) switch
    {
        (ShearPlateConnection p, ShearPlateConnection d) => new ShearPlateConnection(p.Id, p.Node, p.SupportingMember, p.SupportedMember, p.Face, d.Plate, d.Bolts, d.Weld),
        (DoubleAngleConnection a, DoubleAngleConnection d) => new DoubleAngleConnection(a.Id, a.Node, a.SupportingMember, a.SupportedMember, a.Face, d.Angles, d.BeamBolts, d.SupportBolts),
        (EndPlateConnection e, EndPlateConnection d) => new EndPlateConnection(e.Id, e.Node, e.SupportingMember, e.SupportedMember, e.Face, d.Plate, d.Bolts, d.FlangeWeld, d.WebWeld),
        (SpliceConnection s, SpliceConnection d) => new SpliceConnection(s.Id, s.Node, s.MemberA, s.MemberB, d.FlangePlate, d.FlangeBolts, d.WebPlate, d.WebBolts),
        // O bloco (f_ck e A_2/A_1) é da fundação de cada pilar: fica o dele.
        (ColumnBaseConnection b, ColumnBaseConnection d) => new ColumnBaseConnection(b.Id, b.Node, b.Column, d.Type, d.Anchors, d.AnchorDiameter, d.A1, d.A2,
            d.PlateThickness, d.PlateSteel, d.AnchorSteel, b.Fck, b.ConcreteAreaRatio) { AnchorArm = d.AnchorArm, ShearLug = d.ShearLug, WeldLeg = d.WeldLeg },
        _ => null,
    };

    /// <summary>Os encontros sem ligação com os mesmos perfis e a mesma face, para levar a escolha a todos de uma vez.</summary>
    public static IReadOnlyList<Junction> Alike(StructuralModel model, Junction j)
    {
        ArgumentNullException.ThrowIfNull(model);
        string Key(Junction x) =>
            $"{model.Members.First(m => m.Id == x.Supporting).Section.Name}|{model.Members.First(m => m.Id == x.Supported).Section.Name}|{x.Face}";
        var key = Key(j);
        var taken = model.Connections.SelectMany(ConnectionGenerator.Joined).ToHashSet();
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
        // A rígida viga–viga já prende a viga do outro lado: o encontro dela não ganha outra.
        var taken = model.Connections.SelectMany(ConnectionGenerator.Joined).ToHashSet();
        foreach (var t in targets.Where(t => !taken.Contains((t.Node, t.Supported))))
        {
            if (Candidates(model, id, t).FirstOrDefault(x => x.Name == name && x.Reason is null) is { } c)
            {
                made.Add(c.Connection);
                taken.UnionWith(ConnectionGenerator.Joined(c.Connection));
                id++;
            }
        }

        return made;
    }

    private static IEnumerable<(string Name, SteelConnection Connection, bool Rigid, string? Reason)> Candidates(StructuralModel model, int id, Junction j)
    {
        // Viga de rolamento sobre a ponta do consolo: só o assento, porque os outros tipos a prenderiam pela alma.
        if (ConnectionGenerator.RunwaySeat(model, id, j.Node, j.Supporting, j.Supported) is { } seat)
        {
            yield return (nameof(ClassicTemplates.RunwaySeat), seat, false, null);
            yield break;
        }

        foreach (var o in ConnectionLibrary.Options(model, id, j.Node, j.Supporting, j.Supported, j.Face).Where(o => o.Connection is not null))
            yield return (o.Kind.ToString(), o.Connection!, false, o.Fits ? null : o.Reason);
        foreach (var o in ClassicTemplates.Options(model, id, j.Node, j.Supporting, j.Supported, j.Face))
            yield return (o.Kind.ToString(), o.Connection, o.Rigid, null);
        if (j.Face == SupportFace.GirderWeb && ThroughGirder(model, id, j.Node, j.Supporting, model.Members.First(m => m.Id == j.Supported)) is { } through)
            yield return (nameof(ClassicTemplates.MomentBeamToBeam), through, true, null);
    }
}
