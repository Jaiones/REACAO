using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using Reacao.Connections.Model;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>Verificação de uma ligação do modelo na combinação que governa.</summary>
/// <param name="Connection">A ligação.</param>
/// <param name="Combination">Combinação última de maior cortante na ponta da barra apoiada; nula se a verificação não rodou.</param>
/// <param name="Shear">V_Sd (kN) dessa combinação.</param>
/// <param name="Trail">Trilha com o veredito; nula se a verificação não rodou.</param>
/// <param name="Problem">Por que a verificação não rodou; nulo quando rodou.</param>
public sealed record ConnectionCheckResult(SteelConnection Connection, string? Combination, double Shear, CalcStep? Trail, string? Problem)
{
    /// <summary>
    /// Modos de falha possíveis nesta ligação que a verificação não cobre (passos <see cref="ConnectionChecks.PendingPrefix"/>):
    /// com veredito "atende", a ligação atende com pendência.
    /// </summary>
    public IReadOnlyList<string> Pending => Trail?.All().Where(s => s.Id.StartsWith(ConnectionChecks.PendingPrefix, StringComparison.Ordinal)).Select(s => s.Title).ToList() ?? [];
}

/// <summary>
/// Ponto de entrada no nível do modelo (ADR 0160): tira das barras ligadas as espessuras e o aço, e dos esforços de
/// cálculo a cortante na ponta da barra apoiada, e chama a verificação do tipo da ligação.
/// </summary>
public static class ConnectionChecks
{
    /// <summary>Prefixo dos passos sem veredito que marcam um modo de falha possível e não verificado (atende com pendência).</summary>
    public const string PendingPrefix = "ligacao.pendencia";

    /// <summary>
    /// Arrancamento do cone de concreto dos chumbadores tracionados: depende do bloco (bordas, armadura) e da ancoragem, que
    /// são da fundação; fica como pendência sempre que algum chumbador é tracionado (pedido de 26/12).
    /// </summary>
    internal static CalcStep ConePending(double perAnchor, double s1 = double.NaN, double s2 = double.NaN, double diameter = 0.019) => new()
    {
        Id = PendingPrefix + ".cone",
        Title = "Pendência: arrancamento do cone de concreto dos chumbadores",
        Formula = "não verificado (sem a fundação do apoio no modelo)",
        Symbols = double.IsNaN(s1)
            ? [new TrailSymbol("F_t,Sd", perAnchor, "kN", "maior tração num chumbador")]
            : [new TrailSymbol("F_t,Sd", perAnchor, "kN", "maior tração num chumbador"), new TrailSymbol("s₁", s1, "m", "entre chumbadores"), new TrailSymbol("s₂", s2, "m", "entre chumbadores"), new TrailSymbol("d_b", diameter, "m", "chumbador")],
        Value = perAnchor,
        Unit = "kN",
        Comment = "Os chumbadores tracionam: lance a fundação do apoio (módulo Fundações) para verificar o cone pelo ACI 318-19, 17.6.2, ou confira a ancoragem e o cone no bloco.",
    };

    /// <summary>O corte no chumbador com a posição dos quatro, para <see cref="Cone"/> verificar a borda do concreto.</summary>
    internal static CalcStep AnchorShear(CalcStep bolt, double perAnchor, double s1, double s2, double diameter)
    {
        bolt.Symbols = [new TrailSymbol("F_v,Sd", perAnchor, "kN", "cortante num chumbador"), .. bolt.Symbols.Where(x => x.Name != "d_b"),
            new TrailSymbol("s₁", s1, "m", "entre chumbadores"), new TrailSymbol("s₂", s2, "m", "entre chumbadores"), new TrailSymbol("d_b", diameter, "m", "chumbador")];
        return bolt.Titled("Chumbador ao corte");
    }

    /// <summary>
    /// Troca a pendência do cone dos quatro chumbadores (base de tubo, de cantoneira e pé de escada) pelo cone do ACI
    /// quando a fundação do nó está no modelo: os quatro tracionados por igual com a maior tração, a favor da segurança.
    /// A cortante deles vai contra a borda do concreto (<see cref="AnchorBreakout.AnchorShear"/>).
    /// </summary>
    internal static void Cone(StructuralModel model, int node, CalcStep? trail)
    {
        if (trail is null || AnchorBreakout.Under(model, node) is null)
        {
            return;
        }

        foreach (var parent in trail.All().ToList())
        {
            var pull = 0.0;
            CalcStep? layout = null;
            for (var i = 0; i < parent.Steps.Count; i++)
            {
                var p = parent.Steps[i];
                if (p.Symbols is not [var first, .., { Name: "s₁" } a, { Name: "s₂" } b, { Name: "d_b" } d])
                {
                    continue;
                }

                var (s1, s2) = (a.Value, b.Value);
                TensionGroup[] four = [new(s1, s2, Math.Sqrt(s1 * s1 + s2 * s2) / 2, 4 * first.Value)];
                layout ??= AnchorBreakout.Layout(model, node, d.Value, four[0]);
                if (p.Id == PendingPrefix + ".cone")
                {
                    parent.Steps[i] = AnchorBreakout.Step(model, node, first.Value, four);
                    pull = parent.Steps[i].Verdict?.Utilization ?? 0;
                    if (AnchorBreakout.Head(model, node, d.Value, four) is { } head)
                    {
                        parent.Steps.Insert(++i, head);
                    }
                }
                else if (AnchorBreakout.AnchorShear(model, node, d.Value, four[0], 4 * first.Value, pull) is { } edge)
                {
                    parent.Steps.Insert(++i, edge);
                }

                Parts.Close(parent);
            }

            if (layout is not null)
            {
                parent.Add(layout);
                Parts.Close(parent);
            }
        }

        Parts.Close(trail);
    }

    /// <summary>
    /// Pré-dimensionamento das bases: gera, dimensiona e verifica uma base para cada apoio com pilar de aço que ainda não
    /// tem ligação, como "Gerar ligações" faria, sem gravar nada no modelo.
    /// </summary>
    public static IReadOnlyList<ConnectionCheckResult> PreliminaryBases(StructuralModel model, IDesignForces forces)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(forces);
        var free = ConnectionGenerator.Bearing(model).Except(model.Connections.Select(c => c.Node)).ToHashSet();
        var bases = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(), forces, nodes: free).Connections.OfType<ColumnBaseConnection>().ToList();
        return Run(model.WithConnections(bases), forces);
    }

    /// <summary>
    /// Verifica todas as ligações do modelo na combinação última de maior cortante na ponta da barra apoiada que fica
    /// no nó da ligação.
    /// </summary>
    /// <param name="closedFormFirst">Chapa estendida, joelho e cumeeira só pela conta fechada (método dos componentes),
    /// sem os elementos finitos: para comparar muitos tipos depressa (<see cref="ConnectionChoices.Rank"/>). Os modelos
    /// prontos sem conta fechada seguem pelos elementos finitos.</param>
    public static IReadOnlyList<ConnectionCheckResult> Run(StructuralModel model, IDesignForces forces, bool closedFormFirst = false) =>
        RunOnly(model, forces, closedFormFirst, null);

    /// <summary>
    /// A verificação só de <paramref name="c"/>, esteja ela no modelo ou não, com a força das barras que as ligações do modelo
    /// prendem na viga dela (<see cref="ConnectionForces.Carried"/>).
    /// </summary>
    internal static ConnectionCheckResult Alone(StructuralModel model, SteelConnection c, IDesignForces forces, bool closedFormFirst = false) =>
        RunOnly(With(model, c), forces, closedFormFirst, c.Id).Single();

    /// <summary>
    /// O modelo só com <paramref name="c"/>, as ligações que prendem outras barras na viga dela e, no nó soldado de tubo, as
    /// cartelas do nó: a barra presa em cartela não tem o pé na parede do banzo, e sem ela o nó saía "em vários planos".
    /// </summary>
    internal static StructuralModel With(StructuralModel model, SteelConnection c) =>
        model.WithConnections([c, .. c.SupportingMember == 0 ? [] : model.Connections.Where(x => x.Id != c.Id && x.Node == c.Node && (x.SupportingMember == c.SupportedMember
            || c is GenericConnection { Template: nameof(BracingTemplates.TubeJoint) } && x is GenericConnection { Template: nameof(BracingTemplates.Gusset) }))]);

    private static IReadOnlyList<ConnectionCheckResult> RunOnly(StructuralModel model, IDesignForces forces, bool closedFormFirst, int? only)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(forces);
        // Sem combinação última com resultado (análise não rodou ou parou num mecanismo), nada é verificado: cada
        // ligação sai com o problema, em vez de "atende" com esforço zero.
        if (!forces.Combinations.Any(c => c.Ultimate))
        {
            return model.Connections.Where(c => only is null || c.Id == only).OrderBy(c => c.Id)
                .Select(c => new ConnectionCheckResult(c, null, 0, null, "Sem combinação última com resultados: rode a análise e corrija os erros dela antes de verificar as ligações.")).ToList();
        }

        // Modelos prontos clássicos como genérica (joelho, estendida, soldada...): pelos elementos finitos, em paralelo.
        var fem = model.Connections.OfType<GenericConnection>().Where(g => (only is null || g.Id == only) && g.Template != nameof(ClassicTemplates.RunwaySeat) && !TubeMomentDesign.Applies(model, g) && BracingDesign.Governing(model, forces, g) is null)
            .AsParallel().Select(g => (g.Id, Result: closedFormFirst && ClosedForm(model, forces, g) is { } quick ? quick : ByFem(model, forces, g)))
            .ToDictionary(x => x.Id, x => x.Result);
        ConnectionCheckResult One(SteelConnection c)
        {
            // Barra da ligação sem esforços em nenhuma combinação última (fora do resultado): não verificada, em vez de "atende" com zero.
            if (Unread(model, forces, c) is { } unread)
            {
                return new(c, null, 0, null, $"Ligação {c.Id}: a barra {unread} não tem esforços nas combinações últimas; calcule de novo.");
            }

            if (fem.TryGetValue(c.Id, out var byFem))
            {
                return byFem;
            }

            // Viga de rolamento no consolo: pela reação da viga, em forma fechada (a malha não tem a viga acima do consolo).
            if (c is GenericConnection seat && RunwaySeatDesign.Governing(model, forces, seat) is { } bySeat)
            {
                return new(c, bySeat.Combination, 0, bySeat.Trail, null);
            }

            // Viga soldada na parede do pilar tubular: pelas tabelas da EN 1993-1-8 (a malha só conhece o pilar em perfil I).
            if (c is GenericConnection onTube && TubeMomentDesign.Governing(model, forces, onTube) is { } byTube)
            {
                return new(c, byTube.Combination, 0, byTube.Trail, null);
            }

            // Contraventamento com cartela e emenda de tubo (ADR 0165): pela força axial da diagonal.
            if (c is GenericConnection generic && BracingDesign.Governing(model, forces, generic) is { } brace)
            {
                return new(c, brace.Combination, 0, brace.Trail, brace.Problem);
            }

            if (c is SpliceConnection splice)
            {
                var (combination, spliceTrail, why) = SpliceDesign.Governing(model, forces, splice);
                WeakMoment(model, forces, c, splice.MemberA, spliceTrail);
                Uncovered(model, forces, c, splice.MemberA, spliceTrail, axial: true, flat: false);
                return new(c, combination, 0, spliceTrail, why);
            }

            if (c is ColumnBaseConnection columnBase)
            {
                var (check, why) = ColumnBaseDesign.Governing(model, forces, columnBase);
                var each = ColumnBaseDesign.Each(model, forces, columnBase).Checks;
                if (check is not null && ColumnBaseDesign.Build(model, columnBase).Base is { } anchored)
                {
                    check.Result.Trail.Add(AnchorBreakout.Layout(model, c.Node, anchored.AnchorDiameter, ColumnBaseDesign.Anchors(anchored), model.Members.First(m => m.Id == columnBase.Column)));
                    Parts.Close(check.Result.Trail);
                }

                if (check is not null && each.Select(x => x.Result.AnchorTension).DefaultIfEmpty(0).Max() is > 1e-6 and var pull
                    && ColumnBaseDesign.Build(model, columnBase).Base is { } b)
                {
                    var column = model.Members.First(m => m.Id == columnBase.Column);
                    var groups = each.Select(x => ColumnBaseDesign.Group(b, x)).ToList();
                    check.Result.Trail.Add(AnchorBreakout.Step(model, c.Node, pull, groups, column));
                    if (AnchorBreakout.Head(model, c.Node, b.AnchorDiameter, groups, column) is { } head)
                    {
                        check.Result.Trail.Add(head);
                    }

                    Parts.Close(check.Result.Trail);
                }

                if (check is not null && columnBase.ShearLug is { } lug
                    && AnchorBreakout.LugEdge(model, c.Node, model.Members.First(m => m.Id == columnBase.Column), lug,
                        [.. each.Where(x => x.Result.Trail.Find(ColumnBaseDesign.LugWeldId) is not null).Select(x => (x.Vy, x.Vz))]) is { } edge)
                {
                    check.Result.Trail.Add(edge);
                    Parts.Close(check.Result.Trail);
                }

                NeedsLug(model, forces, columnBase, check?.Result.Trail);
                WeakMoment(model, forces, c, columnBase.Column, check?.Result.Trail);
                Uncovered(model, forces, c, columnBase.Column, check?.Result.Trail, axial: true, flat: true);
                return new(c, check?.Combination, check?.Shear ?? 0, check?.Result.Trail, why);
            }

            var beam = model.Members.FirstOrDefault(m => m.Id == c.SupportedMember);
            if (beam is null || (beam.Start.Id != c.Node && beam.End.Id != c.Node))
            {
                return new(c, null, 0, null, $"A barra apoiada {c.SupportedMember} não chega ao nó {c.Node}.");
            }

            var governing = GoverningShear(model, forces, c, beam);
            var (shear, axial, scale) = ShearAndAxial(model, forces, c, beam);
            var (trail, problem) = Check(model, c, shear, axial);
            if (trail is not null && StrongMoment(forces, c, beam) is { } moment)
            {
                trail.Add(moment);
                Parts.Close(trail);
            }

            if (trail is not null && c is ShearPlateConnection plate && WebPull(model, forces, plate, scale) is { } webPull)
            {
                trail.Add(webPull);
                Parts.Close(trail);
            }

            Uncovered(model, forces, c, beam.Id, trail, axial: c is ShearPlateConnection, flat: false, weak: true);

            return new(c, governing.Name.Length > 0 ? governing.Name : null, governing.V, trail, problem);
        }

        List<ConnectionCheckResult> results;
        try
        {
            // Em paralelo: emenda e base com momento no eixo fraco também passam pelos elementos finitos.
            results = [.. model.Connections.Where(c => only is null || c.Id == only).OrderBy(c => c.Id).AsParallel().AsOrdered().Select(One)];
        }
        catch (AggregateException e) when (e.InnerExceptions.Count > 0)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(e.InnerExceptions[0]);
            throw;
        }

        foreach (var r in results)
        {
            NoteMinimumForce(model, forces, r);
            Cone(model, r.Connection.Node, r.Trail);
        }

        // Peças de ligações diferentes no mesmo nó que se cruzam: a ligação não monta, mesmo passando nas contas.
        // Com uma ligação só, as vizinhas do modelo entram pela força, e quem monta o nó confere o encaixe.
        foreach (var x in only is null ? ConnectionInterference.Find(model) : [])
        {
            foreach (var (own, part, other, otherPart) in new[] { (x.ConnectionA, x.PartA, x.ConnectionB, x.PartB), (x.ConnectionB, x.PartB, x.ConnectionA, x.PartA) })
            {
                if (results.FirstOrDefault(r => r.Connection.Id == own)?.Trail is not { } t)
                {
                    continue;
                }

                t.Add(new CalcStep
                {
                    Id = $"interferencia.{other}.{part}.{otherPart}",
                    Title = "Interferência",
                    Comment = $"A peça {part} cruza a peça {otherPart} da ligação {other} ({x.Depth * 1000:F0} mm): a ligação não monta.",
                    Value = x.Depth,
                    Unit = "m",
                    Verdict = new TrailVerdict(false, 1),
                });
                t.Verdict = new TrailVerdict(false, Math.Max(1, t.Verdict?.Utilization ?? 0));
            }
        }

        // Chapa estendida em viga inclinada: ela segue o esquadro da viga, entra no pilar de um lado e abre do outro.
        foreach (var r in results)
        {
            if (r is not { Trail: { } t, Connection: GenericConnection { Template: nameof(ClassicTemplates.ExtendedEndPlate) } c }
                || model.Members.FirstOrDefault(m => m.Id == c.SupportedMember) is not { } inclined || model.Members.FirstOrDefault(m => m.Id == c.SupportingMember) is not { } column
                || ClassicTemplates.Skew(inclined, column) is var skew && skew <= ClassicTemplates.MaxSkew
                || c.Operations.OfType<PlateOperation>().FirstOrDefault(o => o.Enabled) is not { } end)
            {
                continue;
            }

            var depth = end.Height / 2 * skew;
            t.Add(new CalcStep
            {
                Id = "interferencia.esquadro",
                Title = "Interferência",
                Comment = $"A viga chega inclinada e a chapa estendida, no esquadro dela, entra {depth * 1000:F0} mm no pilar: a ligação não monta. Use o joelho com mísula.",
                Value = depth,
                Unit = "m",
                Verdict = new TrailVerdict(false, 1),
            });
            t.Verdict = new TrailVerdict(false, Math.Max(1, t.Verdict?.Utilization ?? 0));
        }

        // Chapa que cruza barra de nó vizinho que não é da ligação (banzo de tesoura sobre a chapa estendida): não monta.
        foreach (var (r, hits) in results.Where(r => r.Trail is not null).AsParallel().AsOrdered()
            .Select(r => (r, ConnectionInterference.Members(model, r.Connection))).ToList())
        {
            foreach (var (part, member, depth) in hits)
            {
                r.Trail!.Add(new CalcStep
                {
                    Id = $"interferencia.barra.{member}.{part}",
                    Title = "Interferência",
                    Comment = $"A peça {part} cruza a barra {member}, que não é desta ligação ({depth * 1000:F0} mm): a ligação não monta.",
                    Value = depth,
                    Unit = "m",
                    Verdict = new TrailVerdict(false, 1),
                });
                r.Trail.Verdict = new TrailVerdict(false, Math.Max(1, r.Trail.Verdict?.Utilization ?? 0));
            }
        }

        // Chapa que cruza barra de outra ligação do mesmo nó (cartela no vão do U sobre as barras da treliça): não monta.
        foreach (var (own, part, other, member, depth) in only is null ? ConnectionInterference.NeighborMembers(model) : [])
        {
            if (results.FirstOrDefault(r => r.Connection.Id == own)?.Trail is not { } t)
            {
                continue;
            }

            t.Add(new CalcStep
            {
                Id = $"interferencia.vizinha.{other}.{member}.{part}",
                Title = "Interferência",
                Comment = $"A peça {part} cruza a barra {member} da ligação {other} ({depth * 1000:F0} mm): a ligação não monta.",
                Value = depth,
                Unit = "m",
                Verdict = new TrailVerdict(false, 1),
            });
            t.Verdict = new TrailVerdict(false, Math.Max(1, t.Verdict?.Utilization ?? 0));
        }

        // Ligação gerada antes de mover nós ou girar barras: as peças são as da geometria antiga (formato 53).
        foreach (var r in results.Where(r => r.Trail is not null))
        {
            if (ConnectionStamp.Changed(model, r.Connection) is { } why)
            {
                r.Trail!.Add(new CalcStep
                {
                    Id = PendingPrefix + ".geometria",
                    Title = "Pendência: a geometria mudou desde a geração da ligação",
                    Formula = "peças da geometria antiga, não conferidas",
                    Comment = $"Desde que a ligação foi gerada, {why}. Gere ou refaça a ligação para as peças seguirem as barras de agora.",
                });
            }
        }

        Assembly(model, results);
        return results;
    }

    /// <summary>
    /// Avisos de montagem, sem reprovar: parafuso sem folga para a chave nos dois lados e parafusos de ligações vizinhas a
    /// menos de 3·d (<see cref="ConnectionAssembly"/>).
    /// </summary>
    private static void Assembly(StructuralModel model, List<ConnectionCheckResult> results)
    {
        string F(FormattableString s) => s.ToString(Portuguese);
        foreach (var (r, wrench) in results.Where(r => r.Trail is not null).AsParallel().AsOrdered().Select(r => (r, ConnectionAssembly.Wrench(model, r.Connection))).ToList())
        {
            foreach (var g in wrench.GroupBy(w => w.Operation))
            {
                var worst = g.MinBy(w => w.Free)!;
                r.Trail!.Add(new CalcStep
                {
                    Id = $"montagem.chave.{g.Key}",
                    Title = "Aviso de montagem: pouca folga para a chave",
                    Comment = F($"{g.Count()} parafuso(s) da peça {g.Key} com {worst.Free * 1000:0} mm livres em volta do eixo, dos dois lados; a chave de impacto pede {worst.Required * 1000:0} mm. Aperto com chave manual, ou afaste o parafuso da parede."),
                    Value = worst.Free,
                    Unit = "m",
                    Books = [new BookReference("tamboli-2017", "item 1.2.7, Tab. 1.6")],
                });
            }
        }

        foreach (var x in ConnectionAssembly.Crowding(model))
        {
            foreach (var (own, other) in new[] { (x.ConnectionA, x.ConnectionB), (x.ConnectionB, x.ConnectionA) })
            {
                if (results.FirstOrDefault(r => r.Connection.Id == own)?.Trail is { } t && !t.Steps.Any(s => s.Id == $"montagem.vizinha.{other}"))
                {
                    t.Add(new CalcStep
                    {
                        Id = $"montagem.vizinha.{other}",
                        Title = "Aviso de montagem: parafusos da ligação vizinha perto demais",
                        Comment = F($"Um parafuso fica a {x.Distance * 1000:0} mm de um parafuso da ligação {other}, na mesma chapa ou alma; o recomendado é {x.Required * 1000:0} mm (3·d, NBR 8800 6.3.9). Alinhe os furos das duas ligações ou afaste-os."),
                        Value = x.Distance,
                        Unit = "m",
                    });
                }
            }
        }
    }

    /// <summary>
    /// Cortante acima do atrito em alguma combinação, mesmo que não seja a que governa a base: a trilha diz o dente que a
    /// leva (<see cref="SpliceBaseSizing.SuggestLug"/>), em vez de só reprovar.
    /// </summary>
    private static void NeedsLug(StructuralModel model, IDesignForces forces, ColumnBaseConnection c, CalcStep? trail)
    {
        if (trail is null || SpliceBaseSizing.SuggestLug(model, forces, c) is not { } need)
        {
            return;
        }

        string F(FormattableString s) => s.ToString(Portuguese);
        trail.Add(new CalcStep
        {
            Id = "ligacao.base.dente",
            Title = need.Lug is { } lug
                ? F($"Dente de cisalhamento necessário: {lug.Depth * 1000:0.#} × {lug.Width * 1000:0.#} × {lug.Thickness * 1000:0.#} mm")
                    + (need.PlateThickness > c.PlateThickness ? F($", com placa de base de {need.PlateThickness * 1000:0.#} mm") : "")
                : "Dente de cisalhamento necessário: nenhum da série leva a cortante",
            Comment = F($"Em {need.Combination}, V_Sd = {need.Shear:F1} kN e o atrito leva {need.Friction:F1} kN (6.7.2.3). ")
                + (need.Lug is null ? "Aumente a placa e o dente, ou divida a cortante com outras bases." : "Dente em altura × largura × espessura (6.7.2.4), com 25 mm de argamassa."),
            Value = need.Shear,
            Unit = "kN",
            Norm = Nbr8800.Ref("6.7.2.4"),
            Verdict = new TrailVerdict(false, need.Friction > 0 ? Math.Max(1, need.Shear / need.Friction) : 1),
        });
        Parts.Close(trail);
    }

    private static readonly System.Globalization.CultureInfo Portuguese = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>Barra da ligação sem esforços em nenhuma combinação última; nulo quando todas têm.</summary>
    internal static int? Unread(StructuralModel model, IDesignForces forces, SteelConnection c)
    {
        int[] ids = c switch
        {
            SpliceConnection s => [s.MemberA],
            ColumnBaseConnection b => [b.Column],
            GenericConnection g => [g.SupportedMember, .. g.OtherMembers ?? []],
            _ => [c.SupportedMember],
        };
        return ids.Where(id => model.Members.Any(m => m.Id == id) && !forces.Combinations.Any(k => k.Ultimate && forces.Stations(id, k.Name).Count > 0))
            .Select(id => (int?)id).FirstOrDefault();
    }

    /// <summary>
    /// Enrijecedores (e chapa de topo) do pilar que o gerador deixou só na primeira ligação do nó
    /// (ConnectionGenerator.SharedCaps): existem na obra, então entram na malha das outras ligações do mesmo pilar.
    /// Sem isso a segunda viga no topo do pilar via a mesa solta e os parafusos reprovavam pela alavanca.
    /// </summary>
    internal static GenericConnection SharedStiffeners(StructuralModel model, GenericConnection g)
    {
        double Extended(GenericConnection c) => c.Operations.OfType<ExtendOperation>().Where(e => e.Member == c.SupportingMember).Sum(e => e.Distance);
        var own = g.Operations.OfType<StiffenerOperation>().Where(o => o.Member == g.SupportingMember).ToList();
        var next = g.Operations.Max(o => o.Id) + 1;
        var borrowed = new List<ConnectionOperation>();
        foreach (var other in model.Connections.Where(c => c.Id != g.Id && c.Node == g.Node && c.SupportingMember == g.SupportingMember && c.Face == SupportFace.ColumnFlange)
                     .Select(c => c as GenericConnection ?? (c is EndPlateConnection ? Model.ConnectionTemplates.ToGeneric(model, c) : null)).OfType<GenericConnection>())
        {
            foreach (var st in other.Operations.OfType<StiffenerOperation>().Where(o => o.Member == g.SupportingMember))
            {
                // Posição medida da ponta (prolongada) da barra: passa para o prolongamento desta ligação.
                var at = st.Position - Extended(other) + Extended(g);
                if (at > 0 && !own.Any(o => Math.Abs(o.Position - at) < (o.Thickness + st.Thickness) / 2))
                {
                    var copy = st with { Id = next++, Position = at };
                    own.Add(copy);
                    borrowed.Add(copy);
                }
            }
        }

        return borrowed.Count == 0 ? g : new GenericConnection(g.Id, g.Node, g.SupportingMember, g.SupportedMember, g.Face,
            [.. g.Operations, .. borrowed], g.OtherMembers) { MemberModels = g.MemberModels, Template = g.Template };
    }

    /// <summary>
    /// Ligação genérica sem trilha própria: elementos finitos (<see cref="ConnectionFem.Check"/>) na combinação de maior
    /// momento na ponta da barra apoiada (de maior cortante nas articuladas), malha de 50 mm como no gerador.
    /// </summary>
    private static ConnectionCheckResult ByFem(StructuralModel model, IDesignForces forces, GenericConnection g)
    {
        var byShear = g.Template is not { } t || !ConnectionGenerator.RigidTemplates.Contains(t);
        try
        {
            // Rígidas e vigas dos dois lados: as combinações de maior momento, maior cortante e maior normal (sem repetir); articuladas: a de maior cortante.
            IReadOnlyList<(string? Combination, IReadOnlyList<MemberLoad> Loads)> sets = byShear && !ConnectionForces.Others(model, g).Any()
                ? ConnectionSizing.GoverningLoads(model, forces, g, byShear) is { } one ? [(null, one)] : []
                : [.. ConnectionSizing.GoverningLoadSets(model, forces, g).Select(x => ((string?)x.Combination, x.Loads))];
            if (sets.Count == 0)
            {
                return new(g, null, 0, null, $"Ligação {g.Id}: sem combinação última na barra apoiada.");
            }

            var root = new CalcStep { Id = "ligacao.mef", Title = $"Ligação {g.Id}: elementos finitos{(g.Template is { } name ? $" ({name})" : "")}" };
            var i = 0;
            var withCaps = SharedStiffeners(model, g);
            if (WebContinuityDesign.Need(model, forces, g) is { } need)
            {
                withCaps = WebContinuityDesign.Reserve(withCaps, need.Reserved);
                root.Add(WebContinuityDesign.Step(need));
            }

            foreach (var (combination, linear) in sets.Select(s => s.Combination).Zip(ConnectionFem.AnalyzeEach(model, withCaps, sets.Select(s => s.Loads), 0.05)))
            {
                var checks = ConnectionFem.Check(model, withCaps, linear);
                // Peça acima de f_y na análise linear (pico local): decide a elastoplástica, pelo limite de 5% (ADR 0163);
                // leva uns 15 s, então só roda nesse caso (prédio de 8 pavimentos, 22/12: σ_vM 1,12 na linear e menos da metade do limite na elastoplástica).
                if (checks.Any(x => !x.Ok && x.Title.StartsWith("Tensão de von Mises", StringComparison.Ordinal)))
                {
                    checks = ConnectionFem.Check(model, withCaps, linear, ConnectionFem.PlasticFrom(linear));
                }

                foreach (var x in checks)
                {
                    var title = sets.Count > 1 ? $"{x.Title} ({combination})" : x.Title;
                    root.Add(new CalcStep { Id = $"ligacao.mef.{i++}", Title = title, Value = x.Utilization, Verdict = new TrailVerdict(x.Ok, x.Utilization) });
                }
            }

            // As cargas acima já vêm com a força mínima (MinimumForce.Raise); aqui só o aviso.
            foreach (var m in g.SupportingMember == 0 ? [] : model.Members.Where(m => m.Id == g.SupportedMember || g.OtherMembers?.Contains(m.Id) == true))
            {
                var force = SpliceDesign.LargestForce(model, forces, g, m);
                if (MinimumForce.Scale(model, forces, m, force) > 1)
                {
                    root.Add(MinimumForce.Step(m.Id, force, MinimumForce.Of(model, forces, m)));
                }
            }

            // Chapa estendida, joelho e cumeeira: também pela norma (método dos componentes), na combinação que governa.
            if (EndPlateMomentDesign.Governing(model, forces, g) is { } norm)
            {
                root.Add(norm);
            }

            return new(g, null, 0, Parts.Close(root), null);
        }
        catch (ArgumentException e)
        {
            return new(g, null, 0, null, $"Ligação {g.Id}: {e.Message}");
        }
    }

    /// <summary>A ligação só se verifica pelos elementos finitos (modelo pronto sem conta fechada).</summary>
    internal static bool MeshOnly(StructuralModel model, IDesignForces forces, SteelConnection c) =>
        c is GenericConnection g && g.Template != nameof(ClassicTemplates.RunwaySeat) && !TubeMomentDesign.Applies(model, g) && BracingDesign.Governing(model, forces, g) is null
        && EndPlateMomentDesign.Governing(model, forces, g) is null;

    /// <summary>Só o método dos componentes (<see cref="EndPlateMomentDesign.Governing"/>), sem malha; nulo onde ele não se aplica.</summary>
    private static ConnectionCheckResult? ClosedForm(StructuralModel model, IDesignForces forces, GenericConnection g)
    {
        try
        {
            if (EndPlateMomentDesign.Governing(model, forces, g) is not { } norm)
            {
                return null;
            }

            var root = new CalcStep { Id = "ligacao.conta-fechada", Title = $"Ligação {g.Id}: conta fechada ({g.Template})" };
            root.Add(norm);
            root.Add(new CalcStep
            {
                Id = "ligacao.conta-fechada.mef",
                Title = "Elementos finitos não rodados",
                Comment = "Escolha rápida: só a conta fechada. A verificação da ligação gravada roda também os elementos finitos.",
            });
            return new(g, null, 0, Parts.Close(root), null);
        }
        catch (ArgumentException e)
        {
            return new(g, null, 0, null, $"Ligação {g.Id}: {e.Message}");
        }
    }

    /// <summary>
    /// Maior cortante na alma e, na chapa de cisalhamento (que lê N), a maior normal das combinações, juntas do lado seguro
    /// e já com a força mínima.
    /// </summary>
    internal static (double V, double N, double Scale) ShearAndAxial(StructuralModel model, IDesignForces forces, SteelConnection c, Member beam)
    {
        var shear = GoverningShear(model, forces, c, beam).V;
        var axial = c is ShearPlateConnection ? ConnectionForces.At(model, forces, c, ForceFilter.All).Where(e => e.Member == beam.Id).Select(e => Math.Abs(e.Forces.N)).DefaultIfEmpty(0).Max() : 0;
        var scale = MinimumForce.BeamScale(model, forces, beam, Math.Sqrt(shear * shear + axial * axial));
        return (shear * scale, axial * scale, scale);
    }

    /// <summary>Combinação última de maior cortante na alma, na ponta da barra apoiada que fica no nó da ligação.</summary>
    internal static (string Name, double V) GoverningShear(StructuralModel model, IDesignForces forces, SteelConnection c, Member beam)
    {
        var web = beam.Section.AxisOnLocalY == SectionAxis.Y ? (Func<SectionForces, double>)(f => f.Vy) : f => f.Vz;
        return ConnectionForces.At(model, forces, c, ForceFilter.All).Where(e => e.Member == beam.Id)
            .Select(e => (Name: e.Combination, V: Math.Abs(web(e.Forces))))
            .DefaultIfEmpty((Name: "", V: 0))
            .MaxBy(x => x.V);
    }

    /// <summary>Registra na trilha a barra cuja força subiu a 45 kN (<see cref="MinimumForce"/>).</summary>
    private static void NoteMinimumForce(StructuralModel model, IDesignForces forces, ConnectionCheckResult r)
    {
        // Base, terça e corrente seguem com a força da análise; a malha avisa em ByFem.
        if (r.Trail is not { Id: var kind } trail || !MinimumKinds.Contains(kind))
        {
            return;
        }

        var c = r.Connection;
        var ids = c is GenericConnection g ? new[] { c.SupportedMember }.Concat(g.OtherMembers ?? []).Distinct() : c is SpliceConnection s ? [s.MemberA] : new[] { c.SupportedMember };
        foreach (var m in ids.Select(id => model.Members.FirstOrDefault(m => m.Id == id)).OfType<Member>())
        {
            double force;
            if (c is GenericConnection)
            {
                force = MinimumForce.EndForce(model, forces, m, c.Node);
            }
            else if (c is SpliceConnection splice)
            {
                force = SpliceDesign.LargestForce(model, forces, splice, m);
            }
            else
            {
                var axial = c is ShearPlateConnection ? BracingDesign.GoverningAxial(forces, m, c.Node) : ("", 0, 0);
                force = Math.Sqrt(Math.Pow(r.Shear, 2) + Math.Pow(Math.Max(axial.Item2, axial.Item3), 2));
            }

            if ((c is ShearPlateConnection ? MinimumForce.BeamScale(model, forces, m, force) : MinimumForce.Scale(model, forces, m, force)) > 1)
            {
                trail.Add(MinimumForce.Step(m.Id, force, MinimumForce.Of(model, forces, m)));
            }
        }
    }

    private static readonly HashSet<string> MinimumKinds =
    [
        "ligacao.cantoneiras", "ligacao.chapa-cisalhamento", "ligacao.chapa-extremidade", "ligacao.emenda", "ligacao.contraventamento",
        "ligacao.parafuso-tracao", "ligacao.no-u", "ligacao.ponta-u", "ligacao.no-tubo", "ligacao.no-tubo-ret",
    ];

    /// <summary>
    /// Esforços que a verificação de registro não lê (força normal, cortante no plano das mesas, torção): acima de
    /// 0,5 kN (kN·m) e de 5% da força que ela lê (0,1 m dela na torção), a trilha ganha a verificação da ligação como
    /// genérica pelos elementos finitos nessa combinação; sem malha, um passo que reprova, em vez de "atende" calado. <paramref name="axial"/> e <paramref name="flat"/> dizem se a verificação já lê N e a cortante
    /// no plano das mesas; <paramref name="weak"/> inclui o momento no eixo fraco (a emenda e a base têm passo próprio).
    /// </summary>
    private static void Uncovered(StructuralModel model, IDesignForces forces, SteelConnection c, int memberId, CalcStep? trail, bool axial, bool flat, bool weak = false)
    {
        var member = model.Members.FirstOrDefault(m => m.Id == memberId);
        if (trail is null || member is null)
        {
            return;
        }

        var lying = member.Section.AxisOnLocalY == SectionAxis.Y;
        var found = new Dictionary<string, (double Value, string Unit, string Combination)>();
        foreach (var e in ConnectionForces.At(model, forces, c, ForceFilter.All).Where(e => e.Member == memberId))
        {
            var f = e.Forces;
            var (web, other) = (Math.Abs(lying ? f.Vy : f.Vz), Math.Abs(lying ? f.Vz : f.Vy));
            var reference = Math.Max(web, Math.Max(axial ? Math.Abs(f.N) : 0, flat ? other : 0));
            var candidates = new List<(string Name, double Value, string Unit, bool Relevant)>();
            if (!axial)
            {
                candidates.Add(("força normal N", Math.Abs(f.N), "kN", Math.Abs(f.N) > 0.5 && Math.Abs(f.N) > 0.05 * reference));
            }

            if (!flat)
            {
                candidates.Add(("cortante no plano das mesas", other, "kN", other > 0.5 && other > 0.05 * reference));
            }

            candidates.Add(("torção T", Math.Abs(f.T), "kN·m", Math.Abs(f.T) > 0.5 && Math.Abs(f.T) > 0.1 * reference));
            if (weak)
            {
                var m = Math.Abs(lying ? f.My : f.Mz);
                candidates.Add(("momento no eixo fraco", m, "kN·m", m > 0.5 && m > 0.1 * reference));
            }
            foreach (var x in candidates.Where(x => x.Relevant && (!found.TryGetValue(x.Name, out var y) || x.Value > y.Value)))
            {
                found[x.Name] = (x.Value, x.Unit, e.Combination);
            }
        }

        if (found.Count == 0)
        {
            return;
        }

        // Pelos elementos finitos (a ligação vira genérica), em cada combinação achada, com todos os esforços dela.
        var steps = found.GroupBy(x => x.Value.Combination).Select(x => FemAt(model, forces, c, x.Key, "ligacao.nao-verificado", "Esforços fora da forma fechada",
            $"A barra {memberId} leva " + string.Join("; ", x.Select(y => $"{y.Key} = {y.Value.Value:F1} {y.Value.Unit}")) + ", que a verificação em forma fechada não confere.",
            x.Max(y => y.Value.Value), "")).ToList();
        if (steps.All(x => x is not null))
        {
            foreach (var x in steps)
            {
                trail.Add(x!);
            }

            Parts.Close(trail);
            return;
        }

        trail.Add(new CalcStep
        {
            Id = "ligacao.nao-verificado",
            Title = "Esforços não verificados",
            Comment = $"A barra {memberId} leva "
                + string.Join("; ", found.Select(x => $"{x.Key} = {x.Value.Value:F1} {x.Value.Unit} ({x.Value.Combination})"))
                + ", que esta verificação não confere. Verifique pelos elementos finitos (como genérica) ou elimine o esforço no modelo.",
            Value = found.Values.Max(x => x.Value),
            Verdict = new TrailVerdict(false, 1),
        });
        Parts.Close(trail);
    }

    /// <summary>
    /// A ligação como genérica (<see cref="ConnectionTemplates.ToGeneric"/>) pelos elementos finitos, com os esforços da
    /// combinação dada nas pontas das barras: um passo com as verificações por peça. Nulo quando não dá para montar a
    /// malha (a trilha então reprova pedindo a verificação).
    /// </summary>
    private static CalcStep? FemAt(StructuralModel model, IDesignForces forces, SteelConnection c, string combination, string id, string title, string comment, double value, string unit)
    {
        try
        {
            var g = ConnectionTemplates.ToGeneric(model, c);
            var loads = ConnectionFem.LoadsFrom(model, c, ConnectionForces.At(model, forces, c, ForceFilter.All).Where(e => e.Combination == combination));
            var step = new CalcStep { Id = id, Title = $"{title}, pelos elementos finitos ({combination})", Comment = comment, Value = value, Unit = unit };
            var i = 0;
            foreach (var x in ConnectionFem.Check(model, g, ConnectionFem.Analyze(model, g, loads, 0.05), concreteFck: (c as ColumnBaseConnection)?.Fck, concreteAreaRatio: c is ColumnBaseConnection cbr ? ColumnBaseDesign.Build(model, cbr).Base?.ConcreteAreaRatio ?? cbr.ConcreteAreaRatio : 1))
            {
                step.Add(new CalcStep { Id = $"{id}.{i++}", Title = x.Title, Value = x.Utilization, Verdict = new TrailVerdict(x.Ok, x.Utilization) });
            }

            return i > 0 ? Parts.Close(step) : null;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>
    /// Emenda e base de registro só leem o momento do eixo forte; com momento do eixo fraco acima de 0,5 kN·m e de 5% do
    /// forte na mesma combinação, a trilha ganha a verificação da ligação pelos elementos finitos com todos os esforços,
    /// nas combinações de maior momento fraco, maior tração e maior compressão entre essas (e, na base, o contato no
    /// concreto, NBR 8800, 6.6.5); sem malha, um passo que reprova, em vez de "atende" calado. Fica fora do dimensionamento automático, que segue pelo eixo forte.
    /// </summary>
    private static void WeakMoment(StructuralModel model, IDesignForces forces, SteelConnection c, int memberId, CalcStep? trail)
    {
        var member = model.Members.FirstOrDefault(m => m.Id == memberId);
        if (trail is null || member is null)
        {
            return;
        }

        var lying = member.Section.AxisOnLocalY == SectionAxis.Y;
        var ends = ConnectionForces.At(model, forces, c, ForceFilter.All);
        var weak = ends.Where(e => e.Member == memberId)
            .Select(e => (e.Combination, Weak: Math.Abs(lying ? e.Forces.My : e.Forces.Mz), Strong: Math.Abs(lying ? e.Forces.Mz : e.Forces.My), e.Forces.N))
            .Where(x => x.Weak > 0.5 && x.Weak > 0.05 * x.Strong)
            .ToList();
        if (weak.Count == 0)
        {
            return;
        }

        var worst = weak.MaxBy(x => x.Weak);
        var governing = new[] { worst.Combination, weak.MaxBy(x => x.N).Combination, weak.MinBy(x => x.N).Combination }.Distinct();
        if (WeakByFem(model, c, ends, governing) is { } fem)
        {
            fem.Value = worst.Weak;
            fem.Comment = $"A barra {memberId} leva M = {worst.Weak:F1} kN·m no eixo fraco ({worst.Combination}); a conta fechada só lê o eixo forte.";
            trail.Add(fem);
            Parts.Close(trail);
            return;
        }

        trail.Add(new CalcStep
        {
            Id = "ligacao.momento-eixo-fraco",
            Title = "Momento no eixo fraco",
            Comment = $"A barra {memberId} leva M = {worst.Weak:F1} kN·m no eixo fraco ({worst.Combination}), e esta verificação só confere o eixo forte. "
                + "Verifique pelos elementos finitos (como genérica) ou elimine o momento no modelo.",
            Value = worst.Weak,
            Unit = "kN·m",
            Verdict = new TrailVerdict(false, 1),
        });
        Parts.Close(trail);
    }

    /// <summary>O que a malha dos elementos finitos reprova na base (<see cref="WeakMoment"/> e <see cref="Uncovered"/>), pelo título.</summary>
    internal static IReadOnlyList<string> MeshFailures(StructuralModel model, IDesignForces forces, ColumnBaseConnection c)
    {
        var trail = new CalcStep { Id = "malha", Title = "malha" };
        WeakMoment(model, forces, c, c.Column, trail);
        Uncovered(model, forces, c, c.Column, trail, axial: true, flat: true);
        return [.. trail.All().Where(s => s.Steps.Count == 0 && s.Verdict is { Ok: false }).Select(s => s.Title)];
    }

    /// <summary>A emenda ou a base como genérica nos elementos finitos, um passo por combinação; nulo se a malha não monta.</summary>
    private static CalcStep? WeakByFem(StructuralModel model, SteelConnection c, IReadOnlyList<MemberEndForces> ends, IEnumerable<string> combinations)
    {
        const string id = "ligacao.momento-eixo-fraco";
        var root = new CalcStep { Id = id, Title = "Momento no eixo fraco, pelos elementos finitos", Unit = "kN·m" };
        try
        {
            var g = ConnectionTemplates.ToGeneric(model, c);
            var names = combinations.ToList();
            var fems = ConnectionFem.AnalyzeEach(model, g, names.Select(name => ConnectionFem.LoadsFrom(model, c, ends.Where(e => e.Combination == name))), 0.05);
            foreach (var (combination, fem) in names.Zip(fems))
            {
                var step = new CalcStep { Id = $"{id}.{combination}", Title = combination };
                var (fck, ratio) = c is ColumnBaseConnection b ? (b.Fck, ColumnBaseDesign.Build(model, b).Base?.ConcreteAreaRatio ?? b.ConcreteAreaRatio) : ((double?)null, 1.0);
                foreach (var (x, i) in ConnectionFem.Check(model, g, fem, concreteFck: fck, concreteAreaRatio: ratio).Select((x, i) => (x, i)))
                {
                    step.Add(new CalcStep { Id = $"{step.Id}.{i}", Title = x.Title, Value = x.Utilization, Verdict = new TrailVerdict(x.Ok, x.Utilization) });
                }

                root.Add(Parts.Close(step));
            }

            return Parts.Close(root);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>
    /// Alma do apoio empurrada ou puxada fora do plano pela chapa soldada no meio dela: linhas de escoamento da alma presa nas
    /// mesas, a expressão da chapa longitudinal em parede de tubo retangular (AISC 360-16, Tabela K1.2; a mesma ideia de
    /// Tamboli, 3. ed., cap. 2, Fig. 2.52). A força é a soma, em cada combinação, do que todas as barras do nó dão na normal da alma:
    /// a viga do outro lado e a diagonal que devolvem a força aliviam. A compressão do próprio apoio na mesma combinação reduz a
    /// resistência por Q_f = √(1 − U²) da mesma tabela, com U na borda da alma (normal e momento do eixo forte).
    /// Aqui Q_f multiplica a soma toda, a favor da segurança: na conta das linhas de escoamento, ele só reduz a parcela das linhas transversais.
    /// </summary>
    /// <remarks>shortcut: sem contar enrijecedor perto da chapa; com ele no modelo, vale a análise da ligação por elementos finitos.</remarks>
    internal static CalcStep? WebPull(StructuralModel model, IDesignForces forces, ShearPlateConnection c, double scale)
    {
        // Parede do tubo: a mesma conta da cartela soldada nele, só com a normal da viga, e o limite de esbeltez da parede.
        if (model.Members.FirstOrDefault(m => m.Id == c.SupportingMember) is { } column && TubeColumn(column) is not null
            && model.Members.FirstOrDefault(m => m.Id == c.SupportedMember) is { } beam)
        {
            return BracingDesign.ChordWall(model, forces, ConnectionTemplates.ToGeneric(model, c), [beam], scale: scale);
        }

        return c.Face == SupportFace.ColumnFlange || model.Members.FirstOrDefault(m => m.Id == c.SupportingMember) is not { } support
            ? null : WebPull(model, forces, support, c.Node, c.Plate.Thickness, c.Plate.Height, scale);
    }

    /// <summary>A mesma conta para uma chapa qualquer de espessura <paramref name="tp"/> e altura <paramref name="hp"/> soldada na alma do apoio I.</summary>
    internal static CalcStep? WebPull(StructuralModel model, IDesignForces forces, Member support, int node, double tp, double hp, double scale)
    {
        if (WebShape.Of(support) is not { Web: var tw, Depth: var d, FlangeThickness: var tf })
        {
            return null;
        }

        var axes = support.LocalAxes();
        var row = support.Section.AxisOnLocalY == SectionAxis.Y ? 2 : 1;
        var normal = new Vector3(axes[row, 0], axes[row, 1], axes[row, 2]);
        var along = (support.EndPoint - support.StartPoint).Normalized();
        // Diagonal com o pé num nó do apoio logo acima da viga (folga do gusset) chega à mesma região da alma.
        var here = model.GetNode(node);
        var near = model.Nodes.Where(n => n.Id == node || new Vector3(n.X - here.X, n.Y - here.Y, n.Z - here.Z) is var v && v.Length <= d / 2 && Vector3.Cross(v, along).Length < 1e-3)
            .Select(n => n.Id).ToHashSet();
        Vector3 Away(Member m) => (near.Contains(m.Start.Id) ? m.EndPoint - m.StartPoint : m.StartPoint - m.EndPoint).Normalized();
        var others = model.Members.Where(m => near.Contains(m.Start.Id) != near.Contains(m.End.Id) && Math.Abs(Vector3.Dot(Away(m), along)) < 0.99)
            .Where(m => Math.Abs(Vector3.Dot(Away(m), normal)) > 1e-3).ToList();
        var (steel, h) = (ConnectionMaterials.Steel(support.Material), d - 2 * tf);
        var lying = support.Section.AxisOnLocalY == SectionAxis.Y;
        double Compression(SectionForces f) => -f.N / support.Section.Area + Math.Abs(lying ? f.Mz : f.My) * h / 2 / Math.Max(support.Section.InertiaY, support.Section.InertiaZ);
        // Tensão dos dois lados do nó; apoio que passa sem terminar ali entra com a maior do comprimento.
        var column = model.Members.Where(m => m == support || (near.Contains(m.Start.Id) != near.Contains(m.End.Id) && Math.Abs(Vector3.Dot(Away(m), along)) >= 0.99)).ToList();
        // Normal e, na viga inclinada, também a cortante.
        double Pull(Member m, string combination, IReadOnlyList<SectionForces> f) => near.Contains(m.Start.Id)
            ? Vector3.Dot(ConnectionFem.At(model, m.Start.Id, new MemberEndForces(m.Id, combination, f[0])).Force, normal)
            : Vector3.Dot(ConnectionFem.At(model, m.End.Id, new MemberEndForces(m.Id, combination, f[^1])).Force, normal);
        double U(string combination) => Math.Clamp(column.SelectMany(m => forces.Stations(m.Id, combination) is not { Count: > 0 } f ? []
                : near.Contains(m.Start.Id) ? [f[0]] : near.Contains(m.End.Id) ? [f[^1]] : f)
            .Select(Compression).DefaultIfEmpty(0).Max() / steel.Fy, 0, 1);
        var worst = forces.Combinations.Where(x => x.Ultimate)
            .Select(x => (x.Name, Force: scale * Math.Abs(others.Sum(m => forces.Stations(m.Id, x.Name) is { Count: > 0 } f ? Pull(m, x.Name, f) : 0)), U: U(x.Name)))
            .Where(x => x.Force > 0.5).Select(x => (x.Name, x.Force, x.U, Qf: Math.Max(Math.Sqrt(1 - x.U * x.U), 1e-3)))
            .DefaultIfEmpty().MaxBy(x => x.Force / x.Qf);
        var force = worst.Force;
        if (force <= 0.5)
        {
            return null;
        }

        var beta = tp / h;
        var rd = steel.Fy * tw * tw / (1 - beta) * (2 * hp / h + 4 * Math.Sqrt(1 - beta)) * worst.Qf / Nbr8800.GammaA1;
        return new CalcStep
        {
            Id = "ligacao.chapa-cisalhamento.alma-do-apoio",
            Title = "Escoamento da alma do apoio pela força normal das barras",
            Formula = "N ≤ f_y·t_w²/(1 − t_p/h)·(2·h_p/h + 4·√(1 − t_p/h))·√(1 − U²)/γ_a1",
            Symbols =
            [
                new TrailSymbol("N", force, "kN", $"força fora do plano da alma, {worst.Name}"), new TrailSymbol("t_w", tw, "m", "alma do apoio"), new TrailSymbol("h", h, "m", "alma entre as mesas"),
                new TrailSymbol("h_p", hp, "m", "altura da chapa"), new TrailSymbol("t_p", tp, "m", "espessura da chapa"),
                new TrailSymbol("U", worst.U, "", "compressão do apoio na borda da alma sobre f_y"),
            ],
            Value = rd,
            Unit = "kN",
            Books = [new BookReference("tamboli-2017", "cap. 2, Fig. 2.52, com a Tabela K1.2 do AISC 360-16")],
            Comment = "Soma das barras do nó na direção normal à alma. A compressão do apoio reduz a resistência. Se não atende, ligue a chapa a enrijecedores soldados nas mesas ou engrosse a alma.",
            Verdict = new TrailVerdict(force <= rd, force / rd),
        };
    }

    /// <summary>
    /// Articulada de registro (cantoneira dupla, chapa de cisalhamento, chapa de extremidade) com momento de eixo forte
    /// na ponta: a verificação só lê a cortante, então reprova quando o momento da combinação última passa de 0,5 kN·m
    /// e de 0,1 m·V (excentricidade que a verificação já despreza). A chapa de extremidade rente vira mecanismo a cerca
    /// de 30% do M_p da viga (ponte OpenSees, 22/12), então momento de ponta contínua não pode passar calado.
    /// </summary>
    internal static CalcStep? StrongMoment(IDesignForces forces, SteelConnection c, Member beam)
    {
        var lying = beam.Section.AxisOnLocalY == SectionAxis.Y;
        var worst = forces.Combinations.Where(x => x.Ultimate)
            .Select(x => forces.Stations(beam.Id, x.Name))
            .Where(s => s.Count > 0)
            .Select(s => beam.Start.Id == c.Node ? s[0] : s[^1])
            .Select(f => (M: Math.Abs(lying ? f.Mz : f.My), V: Math.Abs(lying ? f.Vy : f.Vz)))
            .Where(x => x.M > 0.5 && x.M > 0.1 * x.V)
            .DefaultIfEmpty()
            .MaxBy(x => x.M);
        if (worst.M == 0)
        {
            return null;
        }

        return new CalcStep
        {
            Id = "ligacao.momento-na-articulada",
            Title = "Momento na ligação articulada",
            Comment = $"A ponta da barra {beam.Id} leva M_Sd = {worst.M:F1} kN·m no eixo forte, e esta ligação só resiste à cortante. "
                + "Libere a ponta (rótula) ou use uma ligação rígida (chapa estendida, soldada, joelho).",
            Value = worst.M,
            Unit = "kN·m",
            Verdict = new TrailVerdict(false, 1),
        };
    }

    /// <summary>A seção do pilar tubular (circular ou retangular) quase em pé; nula nas outras barras.</summary>
    internal static BraceSection? TubeColumn(Member m) =>
        Math.Abs(m.End.Z - m.Start.Z) >= 0.9 * m.Length && BracingDesign.Section(m) is { Tube: true } s ? s : null;

    /// <summary>Do eixo do pilar tubular à face em que a viga chega (m): raio, ou meia altura ou meia largura do retangular.</summary>
    internal static double TubeFace(Member column, BraceSection tube, Vector3 beam)
    {
        var (width, height) = TubeSide(column, beam);
        return (tube.Shape == BraceShape.RectangularTube && width > height ? tube.Depth : tube.Width) / 2;
    }

    /// <summary>Componentes da direção da viga na largura e na altura da seção do pilar, em valor absoluto.</summary>
    internal static (double Width, double Height) TubeSide(Member column, Vector3 beam)
    {
        var r = column.LocalAxes();
        var y = Math.Abs(beam.X * r[1, 0] + beam.Y * r[1, 1] + beam.Z * r[1, 2]);
        var z = Math.Abs(beam.X * r[2, 0] + beam.Y * r[2, 1] + beam.Z * r[2, 2]);
        return column.Section.AxisOnLocalY == SectionAxis.Y ? (z, y) : (y, z);
    }

    /// <summary>Altura da chapa, das cantoneiras ou do grupo de parafusos da chapa de extremidade na alma da viga (m).</summary>
    internal static double Height(SteelConnection c) => c switch
    {
        ShearPlateConnection p => p.Plate.Height,
        DoubleAngleConnection a => a.Angles.Length,
        EndPlateConnection e => e.Bolts.Rows * e.Bolts.Pitch,
        _ => 0,
    };

    /// <summary>Altura livre da alma para a peça centrada nela: d − 2·t_f, ou até a borda do recorte mais fundo (m); nula sem perfil I de catálogo.</summary>
    internal static double? WebHeight(StructuralModel model, Member beam, SteelConnection c) =>
        c is ShearPlateConnection or DoubleAngleConnection or EndPlateConnection && WebShape.Of(beam) is { Depth: var d, FlangeThickness: var tf }
            ? d - 2 * (BeamNotch.Of(model, c) is { } notch ? Math.Max(tf, Math.Max(notch.Top, notch.Bottom)) : tf) : null;

    /// <summary>
    /// Largura (m) da peça encostada na alma do pilar que não passa entre as mesas dele (d − 2·t_f): as duas abas das
    /// cantoneiras com a alma da viga entre elas, ou a chapa de extremidade. Nula se passa, ou se a ligação não é na alma do pilar.
    /// </summary>
    // shortcut: não desconta o raio de concordância do laminado; descontar quando aparecer peça que só encosta nele.
    internal static (double Needed, double Free)? TooWide(StructuralModel model, SteelConnection c)
    {
        if (c.Face != SupportFace.ColumnWeb || model.Members.FirstOrDefault(m => m.Id == c.SupportingMember) is not { } column
            || Dimension(column, "d") is not { } d || Dimension(column, "tf") is not { } tf)
        {
            return null;
        }

        var needed = c switch
        {
            DoubleAngleConnection a => 2 * a.Angles.LegOnSupport + (model.Members.FirstOrDefault(m => m.Id == c.SupportedMember) is { } beam ? Dimension(beam, "tw") ?? 0 : 0),
            EndPlateConnection p => p.Plate.Width,
            _ => 0,
        };
        return needed > d - 2 * tf + 1e-9 ? (needed, d - 2 * tf) : null;
    }

    /// <summary>Por que a viga U, ou a principal U, não liga por chapa de cisalhamento neste apoio; nulo se liga ou se as duas são I.</summary>
    internal static string? OffSquare(StructuralModel model, int node, Member support, Member beam, SupportFace face)
    {
        var (b, s) = (WebShape.Of(beam), face == SupportFace.GirderWeb ? WebShape.Of(support) : null);
        if (s is { Channel: true } && BeamSkew.Of(model, node, support, beam, face) is not null)
            return $"viga esconsa na alma do perfil {support.Section.Name}: sem modelo pronto";
        if (b is not { Channel: true } || TubeColumn(support) is not { } tube)
            return null;
        if (tube.Shape != BraceShape.RectangularTube)
            return $"a alma da viga {beam.Section.Name} fica fora do eixo e a chapa não encosta na parede curva do pilar {support.Section.Name}; use perfil I ou pilar de tubo retangular";
        // A chapa nas costas do U cai na parte plana da parede (canto com raio externo de 1,5·t).
        var along = ConnectionGeometry.Frame(model, node, new PartPlacement(beam.Id, 0, 0, 0, PartPlane.XY)).U;
        var (w, h) = TubeSide(support, along);
        var flat = (w > h ? tube.Width : tube.Depth) / 2 - 1.5 * tube.Thickness;
        return Math.Abs(b.Back) + 0.0095 > flat ? $"a alma da viga {beam.Section.Name} cai no canto do pilar {support.Section.Name}; use pilar mais largo" : null;
    }

    /// <summary>Verifica a ligação para a cortante dada (kN). Devolve a trilha, ou o motivo de não verificar.</summary>
    /// <param name="axial">|N| da viga apoiada (kN); só a chapa de cisalhamento lê.</param>
    public static (CalcStep? Trail, string? Problem) Check(StructuralModel model, SteelConnection c, double shear, double axial = 0)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        if (c is ColumnBaseConnection or SpliceConnection)
        {
            return (null, $"Ligação {c.Id}: base e emenda precisam de N e M; use Run, ColumnBaseDesign ou SpliceDesign.");
        }

        var beam = model.Members.FirstOrDefault(m => m.Id == c.SupportedMember);
        var support = model.Members.FirstOrDefault(m => m.Id == c.SupportingMember);
        if (beam is null || support is null)
        {
            return (null, $"Ligação {c.Id}: barra {(beam is null ? c.SupportedMember : c.SupportingMember)} fora do modelo.");
        }

        if (WebShape.Of(beam) is not { Web: var tw } shape)
        {
            return (null, $"Ligação {c.Id}: a barra {beam.Id} não tem perfil I nem U de catálogo, com a alma em pé (falta a espessura da alma).");
        }

        if (shape.Channel && c is not ShearPlateConnection)
        {
            return (null, $"Ligação {c.Id}: a viga {beam.Section.Name} só liga pelas costas da alma; use a chapa de cisalhamento.");
        }

        var tube = TubeColumn(support);
        if (tube is not null && c is not ShearPlateConnection)
        {
            return (null, $"Ligação {c.Id}: no pilar tubular {support.Section.Name} só a chapa de cisalhamento soldada na parede.");
        }

        var girder = c is ShearPlateConnection && c.Face == SupportFace.GirderWeb ? WebShape.Of(support) : null;
        if ((tube?.Thickness ?? girder?.Web ?? Dimension(support, c.Face == SupportFace.ColumnFlange ? "tf" : "tw")) is not { } ts)
        {
            return (null, $"Ligação {c.Id}: a barra {support.Id} não tem perfil I de catálogo.");
        }

        if (OffSquare(model, c.Node, support, beam, c.Face) is { } off)
        {
            return (null, $"Ligação {c.Id}: {off}.");
        }

        // Perfil trocado depois da ligação pronta: a peça que não cabe mais vira pendência, em vez de passar com a conta velha.
        if (WebHeight(model, beam, c) is { } free && Height(c) > free + 1e-9)
        {
            return (null, $"Ligação {c.Id}: a peça de {Height(c) * 1000:0} mm não cabe na alma da viga {beam.Section.Name} ({free * 1000:0} mm entre as mesas ou os recortes); refaça a ligação.");
        }

        if (BeamSkew.Problem(model, c) is { } slanted)
        {
            return (null, $"Ligação {c.Id}: {slanted}.");
        }

        if (TooWide(model, c) is var (needed, room))
        {
            return (null, $"Ligação {c.Id}: a peça de {needed * 1000:0} mm não cabe entre as mesas do pilar {support.Section.Name} ({room * 1000:0} mm); use a chapa de cisalhamento.");
        }

        // Viga recortada para passar pelas mesas da principal: a alma vale na altura que sobra, e a ponta ganha as contas do recorte.
        var notch = BeamNotch.Of(model, c);
        var skew = BeamSkew.Of(model, c);
        var slope = BeamSlope.Of(model, c);
        var depth = shape.Depth;
        var web = depth - (notch?.Top ?? 0) - (notch?.Bottom ?? 0);
        CalcStep Notched(CalcStep root, BoltGroup bolts, double leg)
        {
            if (notch is null)
                return root;
            var clear = skew?.Gap ?? ConnectionTemplates.Gap;
            var end = leg - bolts.EndDistance - (bolts.Columns - 1) * bolts.Gauge - (slope?.Retreat(bolts, clear) ?? clear);
            notch.Add(root, depth, shape.Flange, shape.FlangeThickness, tw, ConnectionMaterials.Steel(beam.Material), bolts with { EndDistance = end }, shear, skew?.Gap ?? ConnectionTemplates.Gap, shape.Thin);
            return Parts.Close(root);
        }

        try
        {
            return c switch
            {
                DoubleAngleConnection a => (Notched(DoubleAngleDesign.Check(a, tw, beam.Material, ts, support.Material, shear, web), a.BeamBolts, a.Angles.LegOnBeam), null),
                ShearPlateConnection p => (Notched(ShearPlateDesign.Check(p, tw, beam.Material, shear, web, ts, support.Material, axial, tube is not null, skew, shape.Thin, slope), p.Bolts, p.Plate.Width), null),
                EndPlateConnection p => (EndPlateDesign.Check(p, tw, beam.Material, ts, support.Material, shear), null),
                GenericConnection g => (null, $"Ligação {c.Id}: {g.Template ?? "a genérica"} se verifica pelos elementos finitos, com os esforços da combinação (Run ou a análise da janela de Ligações)."),
                _ => (null, $"Ligação {c.Id}: verificação de {c.GetType().Name} ainda não feita."),
            };
        }
        catch (ArgumentException e)
        {
            return (null, $"Ligação {c.Id}: {e.Message}");
        }
    }

    /// <summary>
    /// Forma do pilar para a base de 6.7 (m): o perfil I de catálogo, ou o I equivalente de dois U em caixão (abas para
    /// dentro, com ou sem separação, como o pilar do galpão de Pinheiro, Estruturas metálicas, 2ª ed., 2005, cap. 11):
    /// d = altura do U, b_f = 2·b_f,U + separação (a largura que a placa cobre), t_w = 2·t_w,U (as duas almas na direção
    /// de d), t_f = t_f,U e <c>Flange</c> = 2·b_f,U, o comprimento de solda de cada lado de uma "mesa" (sem o vão).
    /// Nulo nos demais.
    /// </summary>
    /// <remarks>shortcut: a solda das almas do caixão conta só como a de uma alma de I (2 cordões em vez de 4), a favor da segurança.</remarks>
    public static (double D, double Bf, double Tw, double Tf, double Flange)? BaseShape(Member m)
    {
        ArgumentNullException.ThrowIfNull(m);
        if (Dimension(m, "d") is { } d && Dimension(m, "bf") is { } bf && Dimension(m, "tw") is { } tw && Dimension(m, "tf") is { } tf)
        {
            return (d, bf, tw, tf, bf);
        }

        if (m.Section.Profile is not { Arrangement: "DoubleBox", Second: null } reference
            || ProfileCatalogs.WithUser.FirstOrDefault(c => c.Name == reference.Catalog) is not { } catalog
            || !catalog.TryFind(reference.Designation, out var u)
            || u.Shape != ProfileShape.TaperedFlangeChannel)
        {
            return null;
        }

        double Mm(string n) => u.Dimensions.TryGetValue(n, out var v) ? v / 1000 : double.NaN;
        var (h, b, w, f) = (Mm("d"), Mm("bf"), Mm("tw"), Mm("tf"));
        var gap = (reference.Data?.GetValueOrDefault("Separation") ?? 0) / 1000;
        return double.IsFinite(h + b + w + f) ? (h, 2 * b + gap, 2 * w, f, 2 * b) : null;
    }

    /// <summary>Dimensão (m) do perfil I de catálogo da barra, pelo nome do catálogo ("d", "tw", "tf"...).</summary>
    public static double? Dimension(Member m, string name)
    {
        if (m.Section.Profile is not { } reference
            || ProfileCatalogs.WithUser.FirstOrDefault(c => c.Name == reference.Catalog) is not { } catalog
            || !catalog.TryFind(reference.Designation, out var profile)
            || profile.Shape is not (ProfileShape.ParallelFlangeI or ProfileShape.TaperedFlangeI)
            || !profile.Dimensions.TryGetValue(name, out var mm))
        {
            return null;
        }

        return mm / 1000;
    }
}
