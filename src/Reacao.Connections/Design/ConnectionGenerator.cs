using Reacao.Codes.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>Tipo pronto que a geração usa em todos os nós.</summary>
public enum ConnectionKind
{
    /// <summary>Chapa de cisalhamento.</summary>
    ShearPlate,

    /// <summary>Duas cantoneiras de alma.</summary>
    DoubleAngle,

    /// <summary>Chapa de extremidade.</summary>
    EndPlate,
}

/// <summary>
/// Escolha do usuário na geração (ADR 0164): parafuso ou solda, articulada ou rígida. Articulada com parafuso: chapa de
/// cisalhamento ou duas cantoneiras; articulada com solda: chapa de cisalhamento soldada no apoio e na viga; rígida:
/// chapa de extremidade (no pilar).
/// </summary>
public sealed record ConnectionPreference(bool Welded = false, bool Rigid = false);

/// <summary>Ligações geradas e os grupos de ligações iguais.</summary>
/// <param name="Connections">As ligações novas, com números depois dos que o modelo já usa.</param>
/// <param name="Groups">Números das ligações de cada grupo: mesmos perfis, mesma face e mesmo tipo.</param>
public sealed record GeneratedConnections(IReadOnlyList<SteelConnection> Connections, IReadOnlyList<IReadOnlyList<int>> Groups);

/// <summary>Como a ligação contradiz a ponta da barra no cálculo.</summary>
public enum ConnectionMismatchKind
{
    /// <summary>Ligação articulada numa ponta contínua (sem liberação de momento no eixo forte).</summary>
    PinnedOnContinuousEnd,

    /// <summary>Ligação rígida numa ponta liberada.</summary>
    RigidOnReleasedEnd,

    /// <summary>Ponta contínua de barra que não passa direto pelo nó, sem nenhuma ligação (por exemplo, cumeeira).</summary>
    ContinuousWithoutConnection,
}

/// <summary>Ligação (ou falta dela) que contradiz a ponta da barra <paramref name="Member"/> no nó.</summary>
public sealed record ConnectionMismatch(ConnectionMismatchKind Kind, int Node, int Member, int? Connection);

/// <summary>
/// Geração automática das ligações (roteiro 8.7b, ADR 0161): em cada nó, cada viga que termina nele ganha uma ligação
/// no pilar (na mesa ou na alma, pela direção da viga) ou, sem pilar, na viga principal que passa pelo nó. Vigas que já
/// têm ligação no nó ficam como estão. Só ligações clássicas: as duas barras em perfil I de catálogo, de pórtico (sem
/// contraventamento, terça ou tirante), a viga cabendo no apoio e o tipo cabendo na alma da viga; no pilar, só onde ele
/// passa pelo nó ou no topo dele com chapa de extremidade na mesa (o pilar sobe até a borda da chapa); no pé do pilar, nada. Depois, cada apoio com um pilar de perfil I de catálogo ganha uma base, e, se pedido, cada
/// nó com só duas barras alinhadas do mesmo perfil I, uma emenda.
/// <para>
/// Pilar é a barra quase vertical (eixo a menos de 25° da vertical); viga, a quase horizontal. Viga principal é o par
/// de vigas alinhadas que se encontram no nó.
/// </para>
/// </summary>
public static class ConnectionGenerator
{
    /// <summary>
    /// Nós de apoio que levam base: os com o deslocamento vertical preso ou em mola. O apoio que só trava o deslocamento
    /// lateral (travamento fora do plano da tesoura) não é base, e o nó segue com as ligações das barras.
    /// </summary>
    internal static HashSet<int> Bearing(StructuralModel model) =>
        model.Supports.Where(x => x.Fixes[2] || x.Springs[2] > 0).Select(x => x.Node.Id).ToHashSet();

    /// <summary>
    /// Gera as ligações que faltam no modelo, todas do tipo <paramref name="kind"/>; a chapa de extremidade, que só vai
    /// em pilar, vira chapa de cisalhamento na viga principal.
    /// </summary>
    /// <param name="splices">Gera emendas; desligado por padrão porque barras divididas só para carga ou cálculo também
    /// têm nós com duas barras alinhadas.</param>
    /// <param name="nodes">Só estes nós (os escolhidos na janela de Ligações); nulo, todos.</param>
    public static GeneratedConnections Generate(StructuralModel model, ConnectionKind kind = ConnectionKind.ShearPlate, bool splices = false,
        IReadOnlySet<int>? nodes = null) => Generate(model, kind, splices, nodes, null);

    /// <summary>A geração, que avisa em <paramref name="skipped"/> cada viga de perfil I que chega a um apoio e fica sem ligação, com o motivo.</summary>
    internal static GeneratedConnections Generate(StructuralModel model, ConnectionKind kind, bool splices, IReadOnlySet<int>? nodes, Action<UnresolvedJunction>? skipped)
    {
        ArgumentNullException.ThrowIfNull(model);
        return Generate(model, splices, nodes, (id, node, support, beam, face, top) =>
        {
            // O tipo pedido, se couber na alma da viga; senão o mais leve que cabe; nenhum cabe = sem ligação.
            var options = ConnectionLibrary.Options(model, id, node, support.Id, beam.Id, face).Where(o => o.Fits).ToList();
            var wanted = top ? ConnectionKind.EndPlate : kind == ConnectionKind.EndPlate && face == SupportFace.GirderWeb ? ConnectionKind.ShearPlate : kind;
            var chosen = top ? options.FirstOrDefault(o => o.Kind == wanted) : options.FirstOrDefault(o => o.Kind == wanted) ?? options.FirstOrDefault();
            return chosen?.Connection;
        }, skipped: skipped);
    }

    /// <summary>
    /// Os encontros viga–apoio sem ligação, mesmo os em que a chapa de cisalhamento não cabe: quem chama escolhe o tipo. Antes a viga
    /// baixa (W 150) contínua no pilar ficava sem proposta porque a cantoneira e a chapa da alma, que nem serviriam, não cabem nela.
    /// </summary>
    internal static IReadOnlyList<Junction> Junctions(StructuralModel model, Action<UnresolvedJunction> skipped) =>
        [.. Generate(model, false, null, (id, node, support, beam, face, _) => ConnectionDefaults.ShearPlate(model, id, node, support.Id, beam.Id, face), skipped: skipped).Connections
            .OfType<ShearPlateConnection>().Select(c => new Junction(c.Node, c.SupportingMember, c.SupportedMember, c.Face))];

    /// <summary>
    /// Gera as ligações que faltam seguindo as pontas das barras no cálculo (ADR 0166): ponta contínua no eixo forte sai
    /// rígida, liberada sai articulada e só na semirrígida vale a escolha do usuário; parafuso ou solda é do usuário. Com os esforços,
    /// dimensiona cada uma (<see cref="ConnectionSizing"/>): parte dos valores iniciais e sobe espessura e diâmetro dos
    /// parafusos até passar na cortante da combinação última que governa. Sem esforços, ficam os valores iniciais.
    /// No topo do pilar segue a chapa de extremidade; a rígida, que só vai em pilar, vira articulada na viga principal.
    /// Rígida na mesa do pilar (ADR 0164): chapa de extremidade estendida com parafuso ou viga soldada direto com solda,
    /// dimensionadas pelos elementos finitos; com esforços, emendas e bases sobem até aguentar o momento.
    /// </summary>
    /// <param name="femMesh">Malha (m) dos elementos finitos que dimensionam as rígidas.</param>
    public static GeneratedConnections GeneratePreferred(StructuralModel model, ConnectionPreference preference, IDesignForces? forces = null, bool splices = false,
        IReadOnlySet<int>? nodes = null, double femMesh = 0.05)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(preference);
        // O dimensionamento pelos elementos finitos (o que pesa) fica para depois e roda em paralelo, uma ligação por núcleo.
        // Ligações do mesmo tipo entre os mesmos perfis e na mesma face saem iguais: a escada roda só na de maior esforço
        // do grupo, e as outras pegam o mesmo degrau.
        var sizing = new Dictionary<int, (string Group, double Weight, Func<int, GenericConnection> Rung, int Rungs, IReadOnlyList<MemberLoad> Loads, IReadOnlyList<IReadOnlyList<MemberLoad>> Also, IReadOnlyList<string> Combinations)>();
        IReadOnlyDictionary<int, int> chosen = new Dictionary<int, int>();
        GenericConnection Later(int id, string group, GenericConnection first, IReadOnlyList<MemberLoad> loads, bool byShear, IReadOnlyList<Func<GenericConnection>> ladder)
        {
            var weight = loads.Sum(l => byShear ? l.Force.Length : l.Moment.Length + 1e-3 * l.Force.Length);
            // Rígidas: também as combinações de maior cortante e maior normal, que a verificação roda (ConnectionChecks.ByFem).
            var sets = byShear || forces is null ? [] : ConnectionSizing.GoverningLoadSets(model, forces, first);
            sizing[id] = (group, weight, i => ladder[i](), ladder.Count, loads, [.. sets.Skip(1).Select(x => x.Loads)], [.. sets.Select(x => x.Combination)]);
            return first;
        }

        // Degraus em registro (chapa de extremidade no topo do pilar): a escada dos elementos finitos é a deles como genérica.
        var records = new Dictionary<int, IReadOnlyList<SteelConnection>>();
        string Group(string kind, Member support, Member beam, SupportFace face) => $"{kind}|{support.Section.Name}|{beam.Section.Name}|{face}";

        var made = Generate(model, splices, nodes, (id, node, support, beam, face, top) =>
        {
            // A ponta da viga no cálculo decide (João, 22/12): contínua → rígida, liberada → articulada.
            var rigid = Classic(beam) && Rigid(beam, node, preference.Rigid);
            var tube = ConnectionChecks.TubeColumn(support) is not null;
            // As rígidas prontas são no esquadro em planta: com a viga esconsa entrariam no apoio.
            if (rigid && !tube && BeamSkew.Of(model, node, support, beam, face) is not null)
                return null;
            // Rígida em pilar tubular: soldada na parede, em conta fechada; o menor filete que atende.
            if (rigid && tube)
            {
                if (ClassicTemplates.Options(model, id, node, support.Id, beam.Id, face).FirstOrDefault(o => o.Kind == ClassicKind.WeldedBeam) is not { } onTube)
                    return null;
                var legs = ConnectionChoices.Rungs(model, onTube.Connection)!;
                return forces is null ? onTube.Connection : legs.FirstOrDefault(g => TubeMomentDesign.Governing(model, forces, g)!.Value.Trail.Verdict is not { Ok: false }) ?? legs[^1];
            }

            // Pilar que nasce em viga é a prumo, no esquadro com a mesa dela: não é viga inclinada.
            var sloped = Math.Abs(Direction(beam, node).Z) is > 0.0175 and < 0.9;
            // Rígida soldada na mesa do pilar contínuo: viga soldada direto, com o filete dimensionado pelos elementos finitos.
            // Também quando a chapa estendida cruzaria uma barra de nó vizinho (banzo da tesoura logo acima da viga, galpão IBLab).
            if (rigid && face == SupportFace.ColumnFlange && !top && (preference.Welded
                || !sloped && ConnectionInterference.Members(model, ClassicTemplates.ExtendedEndPlate(model, id, node, support.Id, beam.Id, face)).Count > 0))
            {
                var welded = ClassicTemplates.WeldedBeam(model, id, node, support.Id, beam.Id);
                return forces is null || ConnectionSizing.GoverningLoads(model, forces, welded) is not { } weldLoads
                    ? welded
                    : Later(id, Group("solda", support, beam, face), welded, weldLoads, false,
                        [.. ClassicTemplates.WeldLegs.Select(leg => (Func<GenericConnection>)(() => ClassicTemplates.WeldedBeam(model, id, node, support.Id, beam.Id, leg)))]);
            }

            // Rígida parafusada na mesa do pilar (e a soldada no topo dele): chapa de extremidade estendida, dimensionada
            // pelos elementos finitos.
            if (rigid && face == SupportFace.ColumnFlange)
            {
                // Viga inclinada (pórtico de galpão): joelho com mísula; reta: chapa estendida.
                GenericConnection Make(double t, double d) => sloped
                    ? ClassicTemplates.HaunchedKnee(model, id, node, support.Id, beam.Id, t, d)
                    : ClassicTemplates.ExtendedEndPlate(model, id, node, support.Id, beam.Id, face, t, d);
                var first = Make(0.019, 0.022);
                return forces is null || ConnectionSizing.GoverningLoads(model, forces, first) is not { } loads
                    ? first
                    : Later(id, Group(sloped ? "joelho" : "estendida", support, beam, face), first, loads, false,
                        [.. ConnectionSizing.PlateRungs.Select(r => (Func<GenericConnection>)(() => Make(r.Thickness, r.Diameter)))]);
            }

            // Rígida na alma do pilar: chapas de continuidade entre as mesas dele. A viga que não serve (inclinada, mesa larga) segue.
            if (rigid && face == SupportFace.ColumnWeb && ClassicTemplates.Options(model, id, node, support.Id, beam.Id, face).FirstOrDefault(o => o.Kind == ClassicKind.WebContinuity) is { } web)
            {
                return forces is null || ConnectionSizing.GoverningLoads(model, forces, web.Connection) is not { } webLoads
                    ? web.Connection
                    : Later(id, Group("continuidade", support, beam, face), web.Connection, webLoads, false,
                        [.. ClassicTemplates.ContinuityRungs(beam).Select(r => (Func<GenericConnection>)(() => ClassicTemplates.WebContinuity(model, id, node, support.Id, beam.Id, r.Thickness, r.Diameter)))]);
            }

            // Viga contínua através da alma da principal (secundária que segue em balanço): chapas nas mesas e na alma.
            if (rigid && face == SupportFace.GirderWeb && !preference.Welded && ConnectionChoices.ThroughGirder(model, id, node, support.Id, beam) is { } through)
            {
                return forces is null || ConnectionSizing.GoverningLoads(model, forces, through) is not { } throughLoads
                    ? through
                    : Later(id, Group("passante", support, beam, face), through, throughLoads, false, [.. ConnectionChoices.Rungs(model, through)!.Select(r => (Func<GenericConnection>)(() => r))]);
            }

            var fits = ConnectionLibrary.Options(model, id, node, support.Id, beam.Id, face).Where(o => o.Fits).Select(o => o.Kind).ToHashSet();
            // Na alma do pilar, com viga rígida na mesa do mesmo nó, os enrijecedores dela passariam pela chapa de
            // extremidade rente (que também não engasta na alma): chapa de cisalhamento entre os enrijecedores.
            var stiffened = face == SupportFace.ColumnWeb && model.Members.Any(b => b != beam && (b.Start.Id == node || b.End.Id == node)
                && Classic(b) && Math.Abs(Direction(b, node).Z) <= Math.Sin(25 * Math.PI / 180)
                && Face(support, Direction(b, node)) == SupportFace.ColumnFlange && Rigid(b, node, preference.Rigid));
            ConnectionKind[] kinds = top || (rigid && face != SupportFace.GirderWeb && !stiffened) ? [ConnectionKind.EndPlate]
                : preference.Welded ? [ConnectionKind.ShearPlate]
                : !Classic(beam) || !Classic(support) ? [ConnectionKind.ShearPlate]
                : [ConnectionKind.ShearPlate, ConnectionKind.DoubleAngle];
            var candidates = kinds.Where(fits.Contains).Select(k => ConnectionSizing.Start(model, k, id, node, support.Id, beam.Id, face)).ToList();
            if (candidates.Count == 0)
            {
                // Viga esconsa demais para a chapa: cantoneira dobrada no ângulo dela.
                if (!preference.Welded && !rigid && Classic(beam) && BeamSkew.Of(model, node, support, beam, face) is not null)
                {
                    var angle = ClassicTemplates.SkewedClipAngle(model, id, node, support.Id, beam.Id, face);
                    return forces is null || ConnectionSizing.GoverningLoads(model, forces, angle, byShear: true) is not { } angleLoads
                        ? angle
                        : Later(id, Group($"dobrada {BeamSkew.Degrees(BeamSkew.Of(model, angle)!)}", support, beam, face), angle, angleLoads, true,
                            [.. ClassicTemplates.SkewedRungs.Select(r => (Func<GenericConnection>)(() => ClassicTemplates.SkewedClipAngle(model, id, node, support.Id, beam.Id, face, r.Thickness, diameter: r.Diameter)))]);
                }

                // Nada cabe na alma da viga (viga baixa): articulada parafusada na mesa do pilar vira cantoneira de assento.
                if (preference.Welded || rigid || tube || top || !Classic(beam) || face != SupportFace.ColumnFlange)
                {
                    return null;
                }

                var seat = ClassicTemplates.SeatedAngle(model, id, node, support.Id, beam.Id);
                return forces is null || ConnectionSizing.GoverningLoads(model, forces, seat, byShear: true) is not { } seatLoads
                    ? seat
                    : Later(id, Group("assento", support, beam, face), seat, seatLoads, true,
                        [.. new[] { 0.0095, 0.0125, 0.016, 0.019 }.Select(t => (Func<GenericConnection>)(() => ClassicTemplates.SeatedAngle(model, id, node, support.Id, beam.Id, t)))]);
            }

            var (shear, axial, _) = forces is null ? (0, 0, 1) : ConnectionChecks.ShearAndAxial(model, forces, candidates[0], beam);
            var c = forces is null ? candidates[0] : ConnectionSizing.Size(model, candidates, shear, axial);
            // Topo do pilar: a chapa de extremidade com a chapa de topo também pelos elementos finitos (a alavanca na mesa
            // da ponta do pilar tracionava os parafusos além da conta da norma, que só lê a cortante). Sobe na escada da
            // norma (chapa, depois diâmetro) e devolve o registro.
            if (top && forces is not null && c is EndPlateConnection plate
                && ConnectionSizing.GoverningLoads(model, forces, plate, byShear: true) is { } topLoads)
            {
                var ladder = ConnectionSizing.Ladder(plate).Where(r => ConnectionChecks.Check(model, r, shear).Trail?.Verdict is not { Ok: false }).Prepend(plate).Distinct().ToList();
                records[id] = ladder;
                Later(id, Group("topo|" + ConnectionSizing.Key(plate), support, beam, face), Model.ConnectionTemplates.ToGeneric(model, plate), topLoads, true,
                    [.. ladder.Select(r => (Func<GenericConnection>)(() => Model.ConnectionTemplates.ToGeneric(model, r)))]);
                return plate;
            }

            return preference.Welded && c is ShearPlateConnection p && !top && !tube && Classic(beam) && Classic(support) ? ConnectionSizing.Welded(model, p) : c;
        }, created =>
        {
            Dictionary<int, int> rungs;
            try
            {
                var groups = sizing.GroupBy(x => x.Value.Group).ToList();
                var width = Math.Max(1, Environment.ProcessorCount / Math.Max(1, groups.Count));
                rungs = groups
                    .AsParallel()
                    .SelectMany(g =>
                    {
                        var lead = g.MaxBy(x => x.Value.Weight).Value;
                        Func<GenericConnection, double>? norm = forces is null ? null : c => ConnectionSizing.NormUtilization(model, forces, c);
                        // A norma (método dos componentes e montagem) filtra antes dos elementos finitos.
                        var rung = ConnectionSizing.Rung(model, [.. Enumerable.Range(0, lead.Rungs).Select(lead.Rung)], lead.Loads, femMesh, width, norm, lead.Also);
                        // Outra do grupo governada por outras combinações (pórtico de ponta, sucção): com os esforços dela, do
                        // degrau da maior para cima. Os esforços da maior nessas combinações não bastavam (galpão de 40 m, 25/12).
                        foreach (var other in g.Select(x => x.Value).Where(x => x.Rungs > 0 && x.Combinations.Except(lead.Combinations).Any())
                            .GroupBy(x => string.Join("|", x.Combinations.Order())).Select(k => k.MaxBy(x => x.Weight)))
                        {
                            if (other.Rungs > rung) rung += ConnectionSizing.Rung(model, [.. Enumerable.Range(rung, other.Rungs - rung).Select(other.Rung)], other.Loads, femMesh, width, norm, other.Also);
                        }

                        return g.Select(x => (x.Key, rung));
                    })
                    .ToDictionary(x => x.Key, x => x.rung);
            }
            catch (AggregateException e) when (e.InnerExceptions.Count == 1)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(e.InnerExceptions[0]);
                throw;
            }

            chosen = rungs;
            return [.. created.Select(c => !sizing.TryGetValue(c.Id, out var s) ? c : records.TryGetValue(c.Id, out var r) ? r[rungs[c.Id]] : s.Rung(rungs[c.Id]))];
        }).Finished(model, preference, forces);
        if (forces is not null)
        {
            // Topo do pilar pelos elementos finitos (records): o grupo já saiu pela maior, acima.
            made = ConnectionGroups.Level(model, forces, made, records.Keys.ToHashSet());
        }

        // Contraventamento com cartela e emendas de tubo (ADR 0165), com números depois das ligações de viga.
        var braces = Model.BracingTemplates.Generate(model, preference, forces, splices, nodes,
            model.Connections.Concat(made.Connections).Select(c => c.Id).DefaultIfEmpty(0).Max() + 1);
        // O par de barras já ligado no nó (joelho no topo do pilar) não ganha outra ligação (topo de pilarete sob a viga).
        bool Same(SteelConnection a, SteelConnection b) => a.Node == b.Node
            && new[] { a.SupportingMember, a.SupportedMember }.Order().SequenceEqual(new[] { b.SupportingMember, b.SupportedMember }.Order());
        braces = braces with { Connections = [.. braces.Connections.Where(c => !made.Connections.Any(m => Same(m, c)))] };
        braces = braces with { Groups = [.. braces.Groups.Select(g => (IReadOnlyList<int>)[.. g.Where(id => braces.Connections.Any(c => c.Id == id))]).Where(g => g.Count > 0)] };
        if (forces is not null)
        {
            made = Carrying(model, forces, made, braces.Connections, id => sizing.TryGetValue(id, out var s) && !records.ContainsKey(id) && chosen.TryGetValue(id, out var at)
                ? Enumerable.Range(at + 1, Math.Max(0, s.Rungs - at - 1)).Select(s.Rung) : []);
        }

        // Chapa de apoio de terça que cruza a chapa de topo do pilar no beiral: sobe para cima dela.
        IReadOnlyList<SteelConnection> beams = [.. model.Connections, .. made.Connections];
        braces = braces with { Connections = [.. braces.Connections.Select(c => c is GenericConnection g ? Model.PurlinTemplates.Clear(model, g, beams) : c)] };
        var apexes = Apexes(model, preference, nodes, [.. made.Connections, .. braces.Connections],
            model.Connections.Concat(made.Connections).Concat(braces.Connections).Select(c => c.Id).DefaultIfEmpty(0).Max() + 1, forces, femMesh);
        // Na cumeeira a mísula já trava a mesa inferior e ocupa o lugar da mão-francesa: ela sai.
        var apexNodes = apexes.Connections.Select(c => c.Node).ToHashSet();
        var dropped = braces.Connections.Where(c => c is GenericConnection { Template: nameof(Model.PurlinTemplates.FlyBrace) } && apexNodes.Contains(c.Node)).Select(c => c.Id).ToHashSet();
        braces = braces with
        {
            Connections = [.. braces.Connections.Where(c => !dropped.Contains(c.Id))],
            Groups = [.. braces.Groups.Select(g => (IReadOnlyList<int>)[.. g.Where(id => !dropped.Contains(id))]).Where(g => g.Count > 0)],
        };
        // A chapa de extremidade da cumeeira sai acima das mesas: a chapa de apoio da terça da cumeeira sobe sobre ela.
        braces = braces with { Connections = [.. braces.Connections.Select(c => c is GenericConnection g ? Model.PurlinTemplates.Clear(model, g, apexes.Connections) : c)] };
        IReadOnlyList<SteelConnection> before = [.. made.Connections, .. braces.Connections, .. apexes.Connections];
        var stairs = Stairs(model, forces, nodes, before, model.Connections.Concat(before).Select(c => c.Id).DefaultIfEmpty(0).Max() + 1);
        return new GeneratedConnections([.. before, .. stairs.Connections], [.. made.Groups, .. braces.Groups, .. apexes.Groups, .. stairs.Groups]);
    }

    /// <summary>
    /// A viga com a diagonal presa nela junto ao pilar passa a força das duas pela ligação dela: a que não atende com as duas
    /// juntas é dimensionada de novo, e as iguais ficam com um detalhe só, separadas das vigas sem diagonal.
    /// </summary>
    /// <param name="heavier">Degraus acima do escolhido, da rígida, soldada ou de assento; se nenhum atende, fica a escolhida e a verificação reprova.</param>
    private static GeneratedConnections Carrying(StructuralModel model, IDesignForces forces, GeneratedConnections made, IReadOnlyList<SteelConnection> braces,
        Func<int, IEnumerable<GenericConnection>> heavier)
    {
        var full = model.WithConnections([.. model.Connections, .. made.Connections, .. braces]);
        var resized = made.Connections.Where(c => (c is ShearPlateConnection or DoubleAngleConnection or EndPlateConnection || c is GenericConnection && heavier(c.Id).Any()) && ConnectionForces.Carried(full, c).Count > 0)
            .AsParallel().Where(c => ConnectionChecks.Alone(full, c, forces) is not { Problem: null, Trail.Verdict.Ok: true })
            .Select(c =>
            {
                if (c is GenericConnection)
                {
                    return heavier(c.Id).FirstOrDefault(h => ConnectionChecks.Alone(full, h, forces, closedFormFirst: true) is { Problem: null, Trail.Verdict.Ok: true }) ?? c;
                }

                var beam = model.Members.First(m => m.Id == c.SupportedMember);
                var (v, n, _) = ConnectionChecks.ShearAndAxial(full, forces, c is DoubleAngleConnection ? ConnectionDefaults.ShearPlate(model, c.Id, c.Node, c.SupportingMember, c.SupportedMember, c.Face) : c, beam);
                // As cantoneiras não leem N: com a diagonal, a chapa de cisalhamento.
                var kind = c is EndPlateConnection ? ConnectionKind.EndPlate : ConnectionKind.ShearPlate;
                return ConnectionSizing.Size(full, [ConnectionSizing.Start(model, kind, c.Id, c.Node, c.SupportingMember, c.SupportedMember, c.Face)], v, n);
            }).Where(c => !made.Connections.Contains(c)).ToDictionary(c => c.Id);
        if (resized.Count == 0)
        {
            return made;
        }

        string Section(int id) => model.Members.First(m => m.Id == id).Section.Name;
        var list = made.Connections.Select(c => resized.GetValueOrDefault(c.Id, c)).ToList();
        var groups = made.Groups.Select(g => (IReadOnlyList<int>)[.. g.Where(id => !resized.ContainsKey(id))]).Where(g => g.Count > 0)
            .Concat(resized.Values.GroupBy(c => (Section(c.SupportingMember), Section(c.SupportedMember), c.Face, ConnectionChoices.Detail(c)))
                .Select(g => (IReadOnlyList<int>)[.. g.Select(c => c.Id).Order()])).ToList();
        return ConnectionGroups.Level(full, forces, new GeneratedConnections(list, groups), made.Connections.Select(c => c.Id).Where(id => !resized.ContainsKey(id)).ToHashSet());
    }

    /// <summary>
    /// Banzos de escada: barra I de catálogo inclinada de 25° a 60° chegando a um nó onde passa uma viga I horizontal
    /// (duas barras alinhadas do mesmo perfil), ligada na alma dela pela chapa de extremidade com recorte
    /// (<see cref="ClassicTemplates.StairEndPlate"/>), articulada em qualquer escolha.
    /// </summary>
    private static GeneratedConnections Stairs(StructuralModel model, IDesignForces? forces, IReadOnlySet<int>? nodes, IReadOnlyList<SteelConnection> made, int next)
    {
        var created = new List<SteelConnection>();
        var taken = model.Connections.Concat(made).Select(c => (c.Node, c.SupportedMember)).ToHashSet();
        var (low, high) = (Math.Sin(25 * Math.PI / 180), Math.Sin(60 * Math.PI / 180));
        foreach (var node in model.Nodes.Where(n => nodes is null || nodes.Contains(n.Id)))
        {
            var here = model.Members.Where(m => (m.Start.Id == node.Id || m.End.Id == node.Id) && Framing(m) && Webbed(m)).OrderBy(m => m.Id).ToList();
            var flat = here.Where(m => Math.Abs(Direction(m, node.Id).Z) <= Math.Sin(Math.PI / 180)).ToList();
            var girder = flat.FirstOrDefault(a => flat.Any(b => b != a && b.Section.Name == a.Section.Name && Dot(Direction(a, node.Id), Direction(b, node.Id)) < -0.99));
            if (girder is null)
            {
                continue;
            }

            foreach (var stringer in here.Where(m => Math.Abs(Direction(m, node.Id).Z) is var z && z > low && z < high && !taken.Contains((node.Id, m.Id))))
            {
                // Banzo U: chapa de cisalhamento nas costas da alma, com a borda a prumo; o I segue na chapa de extremidade.
                if (!Classic(stringer) || !Classic(girder))
                {
                    if (!Rigid(stringer, node.Id, false) && Sheared(model, forces, next, node.Id, girder, stringer) is { } plate)
                    {
                        created.Add(plate);
                        next++;
                    }

                    continue;
                }

                try
                {
                    created.Add(ClassicTemplates.StairEndPlate(model, next, node.Id, girder.Id, stringer.Id));
                    next++;
                }
                catch (ArgumentException)
                {
                    // Banzo que não cabe (quase paralelo à alma ou passando inteiro pela mesa): fica sem ligação.
                }
            }
        }

        var groups = created.GroupBy(c => model.Members.First(m => m.Id == c.SupportedMember).Section.Name)
            .Select(g => (IReadOnlyList<int>)g.Select(c => c.Id).ToList()).ToList();
        return new GeneratedConnections(created, groups);
    }

    /// <summary>A chapa de cisalhamento do banzo na alma da viga, dimensionada se há esforços; nula se não cabe ou chega torta em planta.</summary>
    private static SteelConnection? Sheared(StructuralModel model, IDesignForces? forces, int id, int node, Member girder, Member stringer)
    {
        var c = ConnectionDefaults.ShearPlate(model, id, node, girder.Id, stringer.Id, SupportFace.GirderWeb);
        if (ConnectionChecks.WebHeight(model, stringer, c) is not { } free || c.Plate.Height > free || BeamSkew.Of(model, c) is not null)
            return null;
        if (forces is null)
            return c;
        var (shear, axial, _) = ConnectionChecks.ShearAndAxial(model, forces, c, stringer);
        return ConnectionSizing.Size(model, [c], shear, axial);
    }

    /// <summary>
    /// Cumeeira do pórtico, quando as duas vigas são contínuas no nó (ou semirrígidas com a escolha rígida): nó sem pilar e sem apoio onde só chegam duas vigas inclinadas de perfil I de
    /// catálogo, do mesmo perfil, subindo até ele dos dois lados (<see cref="ClassicTemplates.ApexHaunch"/>). Viga quebrada
    /// (duas vigas do mesmo perfil com dobra de 1° a 45°, nenhuma a mais de 25°): junta no bissetor (<see cref="ClassicTemplates.MitredJoint"/>).
    /// </summary>
    private static GeneratedConnections Apexes(StructuralModel model, ConnectionPreference preference, IReadOnlySet<int>? nodes,
        IReadOnlyList<SteelConnection> made, int next, IDesignForces? forces = null, double femMesh = 0.05)
    {
        var created = new List<SteelConnection>();
        // Nó já ocupado por uma ligação entre duas vigas do pórtico; a chapa de apoio de terça ou a cartela no nó não contam.
        bool Beam(int id) => model.Members.FirstOrDefault(m => m.Id == id) is { } m && Framing(m) && m.Design?.Role != MemberRole.Column;
        var taken = model.Connections.Concat(made).Where(c => Beam(c.SupportingMember) && Beam(c.SupportedMember)).Select(c => c.Node).ToHashSet();
        var supported = Bearing(model);
        foreach (var node in model.Nodes.Where(n => !taken.Contains(n.Id) && !supported.Contains(n.Id) && (nodes is null || nodes.Contains(n.Id))))
        {
            // Terças, diagonais, correntes e o pilarete de oitão sob a cumeeira têm ligação própria: só as vigas contam.
            var here = model.Members.Where(m => (m.Start.Id == node.Id || m.End.Id == node.Id) && Framing(m) && m.Design?.Role != MemberRole.Column)
                .OrderBy(m => m.Id).ToList();
            // As duas já ligadas no nó (joelhos no topo do pilar do meio de duas naves): a junta entre elas cruzaria os joelhos.
            if (here.Count != 2 || !here.All(m => Classic(m) && Rigid(m, node.Id, preference.Rigid)) || here[0].Section.Name != here[1].Section.Name
                || here.All(m => model.Connections.Concat(made).Any(c => c.Node == node.Id && c.SupportedMember == m.Id)))
            {
                continue;
            }

            // As duas descem do nó (cumeeira), entre 1° e 25°, e vão para lados opostos em planta.
            var (a, b) = (Direction(here[0], node.Id), Direction(here[1], node.Id));
            bool Down((double X, double Y, double Z) d) => d.Z < -Math.Sin(Math.PI / 180) && d.Z > -Math.Sin(25 * Math.PI / 180);
            if (Down(a) && Down(b) && a.X * b.X + a.Y * b.Y < 0)
            {
                created.Add(ClassicTemplates.ApexHaunch(model, next++, node.Id, here[0].Id, here[1].Id));
            }
            else if (Dot(a, b) >= -Math.Cos(Math.PI / 180) && Dot(a, b) < -Math.Cos(45 * Math.PI / 180)
                && Math.Abs(a.Z) <= Math.Sin(25 * Math.PI / 180) && Math.Abs(b.Z) <= Math.Sin(25 * Math.PI / 180))
            {
                // Viga quebrada (dobra entre 1° e 45°): junta no bissetor, chapas parafusadas ou chapa única soldada.
                created.Add(ClassicTemplates.MitredJoint(model, next++, node.Id, here[0].Id, here[1].Id, preference.Welded));
            }
        }

        var groups = created.GroupBy(c => model.Members.First(m => m.Id == c.SupportingMember).Section.Name)
            .Select(g => (IReadOnlyList<int>)g.Select(c => c.Id).ToList()).ToList();
        if (forces is not null)
        {
            // Cumeeiras com mísula do mesmo perfil saem iguais: a escada (norma antes, elementos finitos depois) roda na de
            // maior momento do grupo e as outras pegam o mesmo degrau.
            var sized = groups.AsParallel().SelectMany(ids =>
            {
                var apex = created.Where(c => ids.Contains(c.Id)).OfType<GenericConnection>().Where(c => c.Template == nameof(ClassicTemplates.ApexHaunch)).ToList();
                var loads = apex.Select(c => (c, Loads: ConnectionSizing.GoverningLoads(model, forces, c))).Where(x => x.Loads is not null).ToList();
                if (loads.Count == 0)
                {
                    return [];
                }

                var lead = loads.MaxBy(x => x.Loads!.Sum(l => l.Moment.Length))!;
                GenericConnection Make(GenericConnection c, int i) =>
                    ClassicTemplates.ApexHaunch(model, c.Id, c.Node, c.SupportingMember, c.SupportedMember, ConnectionSizing.PlateRungs[i].Thickness, ConnectionSizing.PlateRungs[i].Diameter);
                // As outras combinações que governam (sucção do vento inverte o momento): o degrau passa em todas.
                var also = ConnectionSizing.GoverningLoadSets(model, forces, lead.c).Skip(1).Select(x => x.Loads).ToList();
                var rung = ConnectionSizing.Rung(model, [.. Enumerable.Range(0, ConnectionSizing.PlateRungs.Length).Select(i => Make(lead.c, i))], lead.Loads!, femMesh, 1,
                    c => ConnectionSizing.NormUtilization(model, forces, c), also);
                return apex.Select(c => (SteelConnection)Make(c, rung));
            }).ToDictionary(c => c.Id);
            created = [.. created.Select(c => sized.GetValueOrDefault(c.Id, c))];
        }

        return new GeneratedConnections(created, groups);
    }

    /// <summary>
    /// Emendas e bases pela escolha: emenda de viga articulada vira talas só na alma (<see cref="ClassicTemplates.ShearSplice"/>);
    /// com os esforços, as engastadas sobem pelo momento (<see cref="SpliceBaseSizing"/>).
    /// </summary>
    private static GeneratedConnections Finished(this GeneratedConnections g, StructuralModel model, ConnectionPreference preference, IDesignForces? forces)
    {
        SteelConnection Finish(SteelConnection c) => c switch
        {
            SpliceConnection s when !(Rigid(model.Members.First(m => m.Id == s.MemberA), s.Node, preference.Rigid) && Rigid(model.Members.First(m => m.Id == s.MemberB), s.Node, preference.Rigid)) && Math.Abs(Direction(model.Members.First(m => m.Id == s.MemberA), s.Node).Z) <= Math.Sin(25 * Math.PI / 180) =>
                ClassicTemplates.ShearSplice(model, s.Id, s.Node, s.MemberA, s.MemberB),
            SpliceConnection s when forces is not null => SpliceBaseSizing.Size(model, forces, s),
            ColumnBaseConnection b when forces is not null => (SteelConnection)SpliceBaseSizing.Size(model, new Reserve(forces), b),
            _ => c,
        };
        try
        {
            // Cada base confere a escada em todas as combinações, sem depender das outras. Uma por vez para cada thread: elas vêm
            // juntas na lista, e em faixas iguais caíam todas na mesma.
            return g with { Connections = [.. System.Collections.Concurrent.Partitioner.Create(g.Connections, System.Collections.Concurrent.EnumerablePartitionerOptions.NoBuffering).AsParallel().AsOrdered().Select(Finish)] };
        }
        catch (AggregateException e) when (e.InnerExceptions.Count > 0)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(e.InnerExceptions[0]);
            throw;
        }
    }

    /// <summary>
    /// Encontros de viga com o apoio em que a largura importa, também os que não cabem: viga entre as mesas do pilar
    /// (<see cref="SupportFace.ColumnWeb"/>) e na alma da viga principal (<see cref="SupportFace.GirderWeb"/>).
    /// </summary>
    public static IReadOnlyList<(int Beam, int Support, SupportFace Face)> TightJunctions(StructuralModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var found = new List<(int, int, SupportFace)>();
        Generate(model.WithConnections([]), false, null, (_, _, support, beam, face, _) =>
        {
            if (face != SupportFace.ColumnFlange)
                found.Add((beam.Id, support.Id, face));
            return null;
        }, anyWidth: true);
        return found;
    }

    /// <summary>
    /// As pontas de viga articulada, no nó de um pilar, em que a diagonal fica presa na viga e a ligação dela não atende com a
    /// força das duas nem no degrau mais pesado: viga baixa demais para os parafusos que a diagonal pede. Nós de todas as
    /// vigas de <paramref name="beams"/>, ou só os de <paramref name="at"/>.
    /// </summary>
    public static IReadOnlyList<(int Node, int Beam)> OverloadedByBraces(StructuralModel model, IDesignForces forces, IReadOnlySet<int> beams, IReadOnlySet<int>? at = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(forces);
        ArgumentNullException.ThrowIfNull(beams);
        var bare = model.WithConnections([]);
        var ends = new List<SteelConnection>();
        var braced = model.Members.Where(m => m.Design?.Role == MemberRole.Brace).SelectMany(m => new[] { m.Start.Id, m.End.Id })
            .Where(n => at?.Contains(n) != false).ToHashSet();
        Generate(bare, false, braced, (id, node, support, beam, face, _) =>
        {
            if (beams.Contains(beam.Id) && support.Design?.Role == MemberRole.Column && !Rigid(beam, node, choice: false))
                ends.Add(ConnectionDefaults.ShearPlate(bare, ends.Count + 1, node, support.Id, beam.Id, face));
            return null;
        });
        if (ends.Count == 0)
        {
            return [];
        }

        var full = model.WithConnections(Model.BracingTemplates.Generate(bare, new ConnectionPreference(), forces, nodes: ends.Select(c => c.Node).ToHashSet(), firstId: ends.Count + 1).Connections);
        return [.. ends.AsParallel().AsOrdered().Where(c => ConnectionForces.Carried(full, c).Count > 0).Where(c =>
        {
            var (v, n, _) = ConnectionChecks.ShearAndAxial(full, forces, c, model.Members.First(m => m.Id == c.SupportedMember));
            return ConnectionChecks.Alone(full, ConnectionSizing.Size(full, [c], v, n), forces) is not { Problem: null, Trail.Verdict.Ok: true };
        }).Select(c => (c.Node, c.SupportedMember))];
    }

    /// <summary>Pilar com a ponta do nó rotulada nos dois eixos sob duas vigas opostas, contínuas uma com a outra.</summary>
    private static bool PostUnder(Member post, IReadOnlyList<Member> beams, int node)
    {
        static EndConnection End(Member m, int node) => m.Start.Id == node ? m.ConnectionAtStart : m.ConnectionAtEnd;
        return post.Design?.Role == MemberRole.Column && End(post, node) is { My: 0, Mz: 0 } && beams is [var a, var b]
            && new[] { a, b }.All(m => m.Design?.Role == MemberRole.Beam && End(m, node) is { My: > 0, Mz: > 0 }) && Dot(Direction(a, node), Direction(b, node)) < -0.6;
    }

    private static GeneratedConnections Generate(StructuralModel model, bool splices, IReadOnlySet<int>? nodes,
        Func<int, int, Member, Member, SupportFace, bool, SteelConnection?> choose, Func<List<SteelConnection>, List<SteelConnection>>? finish = null,
        Action<UnresolvedJunction>? skipped = null, bool anyWidth = false)
    {
        var next = model.Connections.Select(c => c.Id).DefaultIfEmpty(0).Max() + 1;
        var existing = model.Connections.SelectMany(Joined).ToHashSet();
        var created = new List<SteelConnection>();
        var keys = new Dictionary<int, string>();
        foreach (var node in model.Nodes.OrderBy(n => n.Id).Where(n => nodes is null || nodes.Contains(n.Id)))
        {
            var here = model.Members.Where(m => (m.Start.Id == node.Id || m.End.Id == node.Id) && Framing(m)).OrderBy(m => m.Id).ToList();
            var columns = here.Where(m => Math.Abs(Direction(m, node.Id).Z) >= Math.Cos(25 * Math.PI / 180)).ToList();
            var beams = here.Where(m => Math.Abs(Direction(m, node.Id).Z) <= Math.Sin(25 * Math.PI / 180)).ToList();
            foreach (var beam in beams.Where(Webbed))
            {
                if (existing.Contains((node.Id, beam.Id)))
                {
                    continue;
                }

                var channel = !Classic(beam);

                var d = Direction(beam, node.Id);
                Member? support;
                SupportFace face;
                var top = false;
                // Pilar que nasce em viga (nenhum desce do nó): a viga que passa pelo nó o apoia, e as outras chegam na alma dela.
                var passing = columns.Count > 0 && !columns.Any(c => Direction(c, node.Id).Z < 0)
                    ? beams.FirstOrDefault(b => Classic(b) && Rigid(b, node.Id, false) && beams.Any(o => o != b && o.Section.Name == b.Section.Name && Rigid(o, node.Id, false)
                        && Dot(Direction(o, node.Id), Direction(b, node.Id)) < -0.99)) : null;
                if (passing is not null && Math.Abs(Dot(Direction(passing, node.Id), d)) > 0.99)
                {
                    if (beam == passing && columns is [var born] && Classic(born) && !existing.Contains((node.Id, born.Id)))
                    {
                        if (choose(next, node.Id, passing, born, SupportFace.ColumnFlange, false) is { } foot)
                        {
                            created.Add(foot);
                            existing.UnionWith(Joined(foot));
                            keys[next] = $"{born.Section.Name}|{passing.Section.Name}|pé|";
                            next++;
                        }
                        else
                            skipped?.Invoke(new(node.Id, born.Id, $"nenhum modelo pronto liga o pilar {born.Section.Name} sobre a viga {passing.Section.Name}"));
                    }

                    continue;
                }

                if (columns.Count > 0 && passing is null)
                {
                    // Pé do pilar sem viga que passe: a ligação ficaria abaixo do pilar; sem ligação.
                    if (!columns.Any(c => Direction(c, node.Id).Z < 0))
                    {
                        skipped?.Invoke(new(node.Id, beam.Id, "viga no pé do pilar, e nenhuma passa contínua pelo nó para apoiá-lo: sem modelo pronto"));
                        continue;
                    }

                    support = columns.First(c => Direction(c, node.Id).Z < 0);
                    face = Face(support, d);
                    // Topo do pilar (nenhum pilar sobe do nó): só a chapa de extremidade na mesa, com o pilar prolongado
                    // até a borda de cima da chapa e chapa de topo (ConnectionTemplates).
                    top = !columns.Any(c => Direction(c, node.Id).Z > 0);
                    // Pilarete de oitão, rotulado no topo sob a viga que passa (ou sob a cumeeira): quem termina no nó é ele, e a
                    // chapa dele sai em BracingTemplates.Generate. Não se corta a viga para ligá-la no pilarete.
                    if (top && PostUnder(support, beams, node.Id))
                        continue;
                    if (ConnectionChecks.TubeColumn(support) is { } tube)
                    {
                        // Parede do tubo: chapa de cisalhamento, também no topo, com o tubo prolongado até cobri-la.
                        top = false;
                        if (TubeProblem(support, tube, beam, beams, node.Id) is { } why)
                        {
                            skipped?.Invoke(new(node.Id, beam.Id, why));
                            continue;
                        }
                    }

                    // Viga U: chapa de cisalhamento também no topo, com o pilar prolongado até cobri-la.
                    top &= !channel;
                    if (top && face != SupportFace.ColumnFlange)
                    {
                        // Na alma vai a ligação de nó intermediário, e o pilar sobe até cobri-la (ConnectionTemplates.CoverColumnTop). Com
                        // viga só mais baixa na mesa, a chapa de topo da ligação dela cortaria a peça da alma, que tem até 0,8 da viga.
                        var (s, depth) = (support, ConnectionChecks.Dimension(beam, "d"));
                        var onFlange = beams.Where(b => b != beam && Classic(b) && Face(s, Direction(b, node.Id)) == SupportFace.ColumnFlange && Fits(b, s, SupportFace.ColumnFlange))
                            .Select(b => ConnectionChecks.Dimension(b, "d")).ToList();
                        if (onFlange.Count > 0 && onFlange.Max() < 0.8 * depth - 1e-9)
                        {
                            skipped?.Invoke(new(node.Id, beam.Id, "viga na alma do topo do pilar bem mais alta que a da mesa: a chapa de topo do pilar cortaria a ligação; iguale as alturas ou modele a ligação"));
                            continue;
                        }

                        top = false;
                    }
                }
                else if (Seat(beam, beams, node.Id) is { } bracket)
                {
                    // Viga biapoiada sobre a ponta do consolo (viga de rolamento da ponte): assentada na mesa dele, com um
                    // par de enrijecedores por consolo (na primeira viga do nó).
                    created.Add(Model.ClassicTemplates.RunwaySeat(model, next, node.Id, bracket.Id, beam.Id,
                        stiffener: !created.Any(x => x.Node == node.Id && x.SupportingMember == bracket.Id)));
                    keys[next] = $"assento|{beam.Section.Name}|{bracket.Section.Name}";
                    next++;
                    continue;
                }
                else if (beams.Any(r => Tip(r, beams, node.Id) == beam))
                {
                    // Ponta do consolo: é ela que apoia (acima).
                    continue;
                }
                else
                {
                    // Viga principal: as duas vigas alinhadas no nó (direções opostas), que não incluem esta viga.
                    support = beams.FirstOrDefault(a => a != beam && beams.Any(b => b != a && b != beam
                        && Dot(Direction(a, node.Id), Direction(b, node.Id)) < -0.99) && Math.Abs(Dot(Direction(a, node.Id), d)) < 0.99)
                        ?? Tip(beam, beams, node.Id);
                    face = SupportFace.GirderWeb;
                    // Cruzamento de duas linhas de vigas: só a principal passa; a linha desta viga só se apoia se não for ela
                    // (senão cada linha apoiaria a outra e as cantoneiras se cruzariam).
                    var mine = beams.FirstOrDefault(b => b != beam && Dot(Direction(b, node.Id), d) < -0.99);
                    if (support is not null && mine is not null && Main([support, .. beams.Where(b => b != support && Dot(Direction(b, node.Id), Direction(support, node.Id)) < -0.99)], [beam, mine], node.Id))
                    {
                        continue;
                    }
                }

                if (support is null || !(face == SupportFace.GirderWeb ? Webbed(support) : Classic(support)) && ConnectionChecks.TubeColumn(support) is null || !anyWidth && !Fits(beam, support, face))
                {
                    if (support is not null)
                        skipped?.Invoke(new(node.Id, beam.Id, !(face == SupportFace.GirderWeb ? Webbed(support) : Classic(support)) && ConnectionChecks.TubeColumn(support) is null ? $"o apoio {support.Id} não é perfil I{(face == SupportFace.GirderWeb ? " nem U em pé" : " nem pilar tubular")} de catálogo" : $"a viga {beam.Section.Name} não cabe no apoio {support.Section.Name}"));
                    continue;
                }

                if (!anyWidth && ConnectionChecks.OffSquare(model, node.Id, support, beam, face) is { } off)
                {
                    skipped?.Invoke(new(node.Id, beam.Id, off));
                    continue;
                }

                if ((channel || !Classic(support) && face == SupportFace.GirderWeb) && Rigid(beam, node.Id, false))
                {
                    skipped?.Invoke(new(node.Id, beam.Id, $"ponta contínua: a ligação {beam.Section.Name} com {support.Section.Name} pronta é a articulada (chapa de cisalhamento); rotule a ponta"));
                    continue;
                }

                var skew = BeamSkew.Of(model, node.Id, support, beam, face);
                if (!anyWidth && skew is not null && BeamSkew.TooSteep(skew) is { } steep)
                {
                    skipped?.Invoke(new(node.Id, beam.Id, steep));
                    continue;
                }

                if (choose(next, node.Id, support, beam, face, top) is not { } c)
                {
                    skipped?.Invoke(new(node.Id, beam.Id, skew is not null ? $"viga esconsa ({BeamSkew.Degrees(skew)} com a normal da face do apoio) sem modelo pronto para a ponta dela; modele a ligação"
                        : $"nenhum modelo pronto cabe na alma da viga {beam.Section.Name}"));
                    continue;
                }

                created.Add(c);
                existing.UnionWith(Joined(c));
                keys[next] = $"{beam.Section.Name}|{support.Section.Name}|{face}|";
                next++;
            }
        }

        // Bases nos apoios com pilar e emendas entre duas barras alinhadas do mesmo perfil, sem mais nada no nó.
        var supported = Bearing(model);
        var taken = model.Connections.Concat(created).Select(c => c.Node).ToHashSet();
        foreach (var node in model.Nodes.OrderBy(n => n.Id).Where(n => !taken.Contains(n.Id) && (nodes is null || nodes.Contains(n.Id))))
        {
            var here = model.Members.Where(m => m.Start.Id == node.Id || m.End.Id == node.Id).OrderBy(m => m.Id).ToList();
            // No pé do pilar, a diagonal de contraventamento (cartela própria, que para na placa) não tira a base.
            var footing = here.Where(Framing).ToList();
            SteelConnection? c = null;
            if (supported.Contains(node.Id) && footing.Count == 1 && footing[0] is var foot && Math.Abs(Direction(foot, node.Id).Z) >= Math.Cos(25 * Math.PI / 180)
                && ConnectionChecks.BaseShape(foot) is not null)
            {
                c = ConnectionDefaults.ColumnBase(model, next, node.Id, foot.Id);
                keys[next] = $"base|{foot.Section.Name}";
            }
            else if (splices && !supported.Contains(node.Id) && here.Count == 2 && here[0].Section.Name == here[1].Section.Name
                && Dot(Direction(here[0], node.Id), Direction(here[1], node.Id)) < -0.99 && ConnectionChecks.Dimension(here[0], "d") is not null
                // Duas barras da mesma peça passam contínuas pelo nó (terça partida onde chegava uma barra que saiu).
                && !(model.PieceOf(here[0].Id) is { } piece && piece.Members.Contains(here[1].Id)))
            {
                c = ConnectionDefaults.Splice(model, next, node.Id, here[0].Id, here[1].Id);
                keys[next] = $"emenda|{here[0].Section.Name}";
            }

            if (c is not null)
            {
                created.Add(c);
                next++;
            }
        }

        created = finish?.Invoke(created) ?? created;
        created = SharedCaps(model, created);
        // Chave do grupo: perfis e face, e (nas de viga) tipo e medidas depois do dimensionamento.
        var groups = created.GroupBy(c => keys[c.Id].EndsWith('|') ? keys[c.Id] + ConnectionSizing.Key(c) : keys[c.Id]).Select(g => (IReadOnlyList<int>)g.Select(c => c.Id).ToList()).ToList();
        return new GeneratedConnections(created, groups);
    }

    /// <summary>
    /// Pilar com viga nas duas mesas: os enrijecedores do pilar (e a chapa de topo) são os mesmos para as duas ligações, e
    /// ficam só na primeira do nó (achados da thread de contraventamentos, 22/12: tampas e enrijecedores repetidos se
    /// cruzavam). Repetido = no mesmo pilar, a menos de meia espessura de cada um, medido do nó.
    /// </summary>
    private static List<SteelConnection> SharedCaps(StructuralModel model, List<SteelConnection> created)
    {
        GenericConnection? Generic(SteelConnection c) => c.Face != SupportFace.ColumnFlange ? null
            : c as GenericConnection ?? (c is EndPlateConnection ? Model.ConnectionTemplates.ToGeneric(model, c) : null);
        // Posição do enrijecedor medida do nó (a ponta prolongada sobe o zero dele).
        static IEnumerable<(StiffenerOperation Op, double At)> Stiffeners(GenericConnection g) =>
            g.Operations.OfType<StiffenerOperation>().Where(o => o.Member == g.SupportingMember)
                .Select(o => (o, o.Position - g.Operations.OfType<ExtendOperation>().Where(e => e.Member == g.SupportingMember).Sum(e => e.Distance)));
        var placed = new List<(int Node, int Member, double At, double Thickness)>();
        foreach (var g in model.Connections.Select(Generic).OfType<GenericConnection>())
        {
            placed.AddRange(Stiffeners(g).Select(x => (g.Node, g.SupportingMember, x.At, x.Op.Thickness)));
        }

        return [.. created.Select(c =>
        {
            if (Generic(c) is not { } g)
            {
                return c;
            }

            var repeated = Stiffeners(g).Where(x => placed.Any(p => p.Node == g.Node && p.Member == g.SupportingMember
                && Math.Abs(p.At - x.At) < (p.Thickness + x.Op.Thickness) / 2)).Select(x => x.Op).ToHashSet();
            placed.AddRange(Stiffeners(g).Where(x => !repeated.Contains(x.Op)).Select(x => (g.Node, g.SupportingMember, x.At, x.Op.Thickness)));
            return repeated.Count == 0 ? c : new GenericConnection(g.Id, g.Node, g.SupportingMember, g.SupportedMember, g.Face,
                [.. g.Operations.Where(o => !(o is StiffenerOperation st && repeated.Contains(st)))], g.OtherMembers) { MemberModels = g.MemberModels, Template = g.Template };
        })];
    }

    /// <summary>Modelos prontos que transmitem momento (os outros, e as ligações por registro fora a emenda, são articulados).</summary>
    internal static readonly HashSet<string> RigidTemplates =
    [
        nameof(ClassicTemplates.ExtendedEndPlate), nameof(ClassicTemplates.WeldedBeam), nameof(ClassicTemplates.MomentFlangePlates),
        nameof(ClassicTemplates.MomentFlangeTees), nameof(ClassicTemplates.HaunchedKnee), nameof(ClassicTemplates.ApexHaunch),
        nameof(ClassicTemplates.MitredJoint), nameof(ClassicTemplates.MomentBeamToBeam), nameof(ClassicTemplates.EndPlateSplice), nameof(ClassicTemplates.WebContinuity),
    ];

    /// <summary>
    /// Ligações que contradizem as pontas das barras no cálculo (barras de pórtico em perfil I de catálogo, eixo forte):
    /// articulada em ponta contínua, rígida em ponta liberada, e ponta contínua sem ligação num nó onde a barra não
    /// passa direto (sem outra barra alinhada do mesmo perfil), como a cumeeira. Ponta semirrígida (mola) não entra.
    /// Nas rígidas de ponta com ponta (cumeeira, viga quebrada, emenda) confere as duas barras.
    /// </summary>
    public static IReadOnlyList<ConnectionMismatch> Mismatches(StructuralModel model, IEnumerable<SteelConnection> connections)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(connections);
        var all = connections.ToList();
        var members = model.Members.ToDictionary(m => m.Id);
        bool Checked(Member m) => Framing(m) && Classic(m);
        var found = new List<ConnectionMismatch>();
        foreach (var c in all.Where(c => c is not ColumnBaseConnection))
        {
            var rigid = c is SpliceConnection || c is GenericConnection { Template: { } t } && RigidTemplates.Contains(t);
            var ends = c is SpliceConnection || c is GenericConnection { Template: nameof(ClassicTemplates.ApexHaunch) or nameof(ClassicTemplates.MitredJoint) or nameof(ClassicTemplates.EndPlateSplice) or nameof(ClassicTemplates.ShearSplice) }
                ? new[] { c.SupportedMember, c.SupportingMember } : new[] { c.SupportedMember };
            foreach (var id in ends)
            {
                if (!members.TryGetValue(id, out var m) || !Checked(m) || Strong(m, c.Node) is not { } k)
                {
                    continue;
                }

                if (rigid && k == 0)
                {
                    found.Add(new ConnectionMismatch(ConnectionMismatchKind.RigidOnReleasedEnd, c.Node, id, c.Id));
                }
                else if (!rigid && double.IsPositiveInfinity(k))
                {
                    found.Add(new ConnectionMismatch(ConnectionMismatchKind.PinnedOnContinuousEnd, c.Node, id, c.Id));
                }
            }
        }

        foreach (var node in model.Nodes.OrderBy(n => n.Id))
        {
            var here = model.Members.Where(m => (m.Start.Id == node.Id || m.End.Id == node.Id) && Framing(m)).OrderBy(m => m.Id).ToList();
            if (here.Count < 2)
            {
                continue;
            }

            var covered = all.Where(c => c.Node == node.Id)
                .SelectMany(c => new[] { c.SupportingMember, c.SupportedMember }.Concat(c is GenericConnection { OtherMembers: { } others } ? others : []))
                .ToHashSet();
            foreach (var m in here.Where(m => Classic(m) && !covered.Contains(m.Id) && Strong(m, node.Id) is { } k && double.IsPositiveInfinity(k)))
            {
                // Barra que passa direto pelo nó (a outra metade alinhada, do mesmo perfil): é contínua, não pede ligação.
                var through = here.Any(o => o != m && o.Section.Name == m.Section.Name && Dot(Direction(o, node.Id), Direction(m, node.Id)) < -0.99);
                if (!through)
                {
                    found.Add(new ConnectionMismatch(ConnectionMismatchKind.ContinuousWithoutConnection, node.Id, m.Id, null));
                }
            }
        }

        return found;
    }

    /// <summary>Rigidez da ponta da barra no nó, no eixo forte: +∞ contínua, 0 liberada, outro valor semirrígida; nulo se não chega ao nó.</summary>
    internal static double? Strong(Member m, int node)
    {
        if (m.Start.Id != node && m.End.Id != node)
        {
            return null;
        }

        var e = m.Start.Id == node ? m.ConnectionAtStart : m.ConnectionAtEnd;
        return m.Section.AxisOnLocalY == SectionAxis.Y ? e.Mz : e.My;
    }

    /// <summary>Ligação rígida na ponta: contínua sim, liberada não; semirrígida (mola) pela escolha do usuário.</summary>
    internal static bool Rigid(Member m, int node, bool choice) => Strong(m, node) switch
    {
        double k when double.IsPositiveInfinity(k) => true,
        0 => false,
        _ => choice,
    };

    /// <summary>
    /// O consolo que apoia a viga <paramref name="beam"/> pela mesa de cima: a viga chega articulada (ponta liberada no eixo
    /// forte) a um nó sem pilar onde termina, perpendicular a ela, outra viga I que não está liberada ali nem continua
    /// além do nó (ponta de balanço). Nulo se não houver.
    /// </summary>
    private static Member? Seat(Member beam, IReadOnlyList<Member> beams, int node) =>
        // Mesa em que os dois parafusos do assento não cabem não é de viga de rolamento: é viga de borda na ponta do balanço.
        ConnectionChecks.Dimension(beam, "bf") >= RunwaySeatDesign.MinimumBeamFlange - 1e-9 ? Tip(beam, beams, node) : null;

    /// <summary>A ponta de balanço que apoia a viga <paramref name="beam"/>, pela mesa (<see cref="Seat"/>) ou pela alma; nulo se não houver.</summary>
    private static Member? Tip(Member beam, IReadOnlyList<Member> beams, int node)
    {
        if (Strong(beam, node) is not 0.0 || !Classic(beam))
        {
            return null;
        }

        var d = Direction(beam, node);
        return beams.FirstOrDefault(a => a != beam && Classic(a) && Math.Abs(Dot(Direction(a, node), d)) < 0.1 && Strong(a, node) is not 0.0
            && !beams.Any(b => b != a && Dot(Direction(b, node), Direction(a, node)) < -0.99));
    }

    /// <summary>Os consolos do modelo que apoiam viga de rolamento pela mesa de cima (<see cref="Seat"/>), por número da barra.</summary>
    public static IReadOnlySet<int> RunwayBrackets(StructuralModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var at = model.Members.Where(Framing).SelectMany(m => new[] { (Node: m.Start.Id, M: m), (Node: m.End.Id, M: m) }).GroupBy(x => x.Node, x => x.M);
        return at.Where(g => !g.Any(m => Math.Abs(Direction(m, g.Key).Z) >= Math.Cos(25 * Math.PI / 180)))
            .SelectMany(g => g.Select(b => Seat(b, g.ToList(), g.Key)?.Id)).OfType<int>().ToHashSet();
    }

    /// <summary>
    /// O assento de <paramref name="beam"/> no consolo <paramref name="bracket"/>, se for esse o encontro (<see cref="Seat"/>);
    /// nulo se não for. Os enrijecedores do consolo vão com a primeira viga do nó, ou com nenhuma se um assento do modelo já os tem.
    /// </summary>
    internal static GenericConnection? RunwaySeat(StructuralModel model, int id, int node, int bracket, int beam)
    {
        var here = model.Members.Where(m => (m.Start.Id == node || m.End.Id == node) && Framing(m)).OrderBy(m => m.Id).ToList();
        // Pilar pela direção, como no gerador: o modelo pode vir sem função nas barras.
        if (here.Any(m => Math.Abs(Direction(m, node).Z) >= Math.Cos(25 * Math.PI / 180)))
        {
            return null;
        }

        var seated = here.Where(m => Seat(m, here, node)?.Id == bracket).Select(m => m.Id).ToList();
        if (!seated.Contains(beam))
        {
            return null;
        }

        var made = model.Connections.OfType<GenericConnection>().Where(c => c.Node == node && c.Id != id && c.SupportedMember != beam && c.SupportingMember == bracket && c.Template == nameof(Model.ClassicTemplates.RunwaySeat)).ToList();
        var first = seated.First(m => m == beam || !made.Any(c => c.SupportedMember == m)) == beam;
        return Model.ClassicTemplates.RunwaySeat(model, id, node, bracket, beam, stiffener: first && !made.Any(c => c.Operations.OfType<StiffenerOperation>().Any()));
    }

    /// <summary>
    /// No cruzamento de duas linhas de vigas, a linha <paramref name="mine"/> é a principal (passa e apoia a outra): a de
    /// pontas contínuas no nó, depois a mais alta, depois a de menor número.
    /// </summary>
    private static bool Main(IReadOnlyList<Member> other, IReadOnlyList<Member> mine, int node)
    {
        (int, double, int) Key(IReadOnlyList<Member> line) => (line.Count(m => Strong(m, node) is double k && double.IsPositiveInfinity(k)),
            line.Max(m => WebShape.Of(m)?.Depth ?? 0), -line.Min(m => m.Id));
        return Key(mine).CompareTo(Key(other)) > 0;
    }

    /// <summary>Barra que entra na geração: pórtico, não contraventamento, terça nem tirante.</summary>
    private static bool Framing(Member m) =>
        m.Behavior == MemberBehavior.Frame && m.Design?.Role is not (MemberRole.Brace or MemberRole.Purlin or MemberRole.Tie);

    /// <summary>Ligação clássica: as duas barras em perfil I de catálogo.</summary>
    private static bool Classic(Member m) => ConnectionChecks.Dimension(m, "d") is not null;

    /// <summary>Viga que liga pela alma: perfil I, ou U em pé.</summary>
    private static bool Webbed(Member m) => WebShape.Of(m) is not null;

    /// <summary>
    /// A viga cabe no apoio sem a chapa sobrar: na alma do pilar, a mesa da viga entre as mesas do pilar; na viga
    /// principal, a secundária não mais alta que ela.
    /// </summary>
    private static bool Fits(Member beam, Member support, SupportFace face)
    {
        if (ConnectionChecks.TubeColumn(support) is not null)
            return true;
        double D(Member m, string n) => WebShape.Of(m) is { } s ? n switch { "d" => s.Depth, "bf" => 2 * s.HalfWidth, "tf" => s.FlangeThickness, _ => s.Web } : ConnectionChecks.Dimension(m, n)!.Value;
        return Fits(n => D(beam, n), n => D(support, n), face);
    }

    /// <summary>As pontas de viga que a ligação prende: a apoiada e, na rígida viga–viga, a do outro lado da principal.</summary>
    internal static IEnumerable<(int Node, int Member)> Joined(SteelConnection c) =>
        (c is GenericConnection { Template: nameof(ClassicTemplates.MomentBeamToBeam), OtherMembers: { } across } ? across : []).Append(c.SupportedMember).Select(m => (c.Node, m));

    /// <summary>A viga passa entre as mesas do pilar, ou não é mais alta que a viga que a apoia; medidas do perfil I pelo nome (d, bf, tf).</summary>
    public static bool Fits(Func<string, double> beam, Func<string, double> support, SupportFace face)
    {
        ArgumentNullException.ThrowIfNull(beam);
        ArgumentNullException.ThrowIfNull(support);
        return face switch
        {
            SupportFace.ColumnWeb => beam("bf") <= support("d") - 2 * support("tf"),
            SupportFace.GirderWeb => beam("d") <= support("d"),
            _ => true,
        };
    }

    /// <summary>A viga na direção <paramref name="beam"/> chega à mesa do pilar quando fica no plano da alma (x–z local do perfil em pé).</summary>
    /// <summary>Face do apoio em que a barra chega no nó: mesa ou alma do pilar, ou alma da viga.</summary>
    public static SupportFace FaceAt(Member support, Member beam, int node)
    {
        ArgumentNullException.ThrowIfNull(support);
        ArgumentNullException.ThrowIfNull(beam);
        return Math.Abs(support.End.Z - support.Start.Z) >= 0.9 * support.Length ? Face(support, Direction(beam, node)) : SupportFace.GirderWeb;
    }

    /// <summary>Por que a viga não liga no pilar tubular: fora do esquadro com a face plana, ou mesas de duas vigas que se encontram na quina.</summary>
    private static string? TubeProblem(Member column, BraceSection tube, Member beam, IEnumerable<Member> beams, int node)
    {
        static Vector3 V((double X, double Y, double Z) d) => new(d.X, d.Y, d.Z);
        var d = V(Direction(beam, node));
        var (w, h) = ConnectionChecks.TubeSide(column, d);
        if (tube.Shape == BraceShape.RectangularTube && Math.Min(w, h) > Math.Sin(10 * Math.PI / 180))
            return $"viga fora do esquadro com a face do pilar tubular {column.Section.Name}; gire o pilar ou modele a ligação";
        double Free(Member m) => ConnectionChecks.TubeFace(column, tube, V(Direction(m, node))) + ConnectionTemplates.Gap;
        double Half(Member m) => WebShape.Of(m)?.HalfWidth ?? 0;
        return beams.FirstOrDefault(b => b != beam && Webbed(b) && Math.Abs(Vector3.Dot(d, V(Direction(b, node)))) < 0.9 && Half(beam) > Free(b) && Half(b) > Free(beam)) is { } other
            ? $"as mesas das vigas {beam.Section.Name} e {other.Section.Name} se encontram na quina do pilar tubular {column.Section.Name}; use pilar mais largo ou modele a ligação"
            : null;
    }

    private static SupportFace Face(Member column, (double X, double Y, double Z) beam)
    {
        if (ConnectionChecks.TubeColumn(column) is not null)
            return SupportFace.ColumnFlange;
        var r = column.LocalAxes();
        var y = Math.Abs(beam.X * r[1, 0] + beam.Y * r[1, 1] + beam.Z * r[1, 2]);
        var z = Math.Abs(beam.X * r[2, 0] + beam.Y * r[2, 1] + beam.Z * r[2, 2]);
        var inWebPlane = column.Section.AxisOnLocalY == SectionAxis.Y ? y >= z : z >= y;
        return inWebPlane ? SupportFace.ColumnFlange : SupportFace.ColumnWeb;
    }

    /// <summary>Direção unitária da barra, do nó para dentro dela.</summary>
    private static (double X, double Y, double Z) Direction(Member m, int node)
    {
        var (from, to) = m.Start.Id == node ? (m.Start, m.End) : (m.End, m.Start);
        var (x, y, z) = (to.X - from.X, to.Y - from.Y, to.Z - from.Z);
        var l = Math.Sqrt(x * x + y * y + z * z);
        return (x / l, y / l, z / l);
    }

    private static double Dot((double X, double Y, double Z) a, (double X, double Y, double Z) b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
}
