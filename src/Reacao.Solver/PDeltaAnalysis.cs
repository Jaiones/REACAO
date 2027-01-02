using Reacao.Core.Model;

namespace Reacao.Solver;

/// <summary>
/// Análise estática de 2ª ordem pelo método P-Delta: a rigidez de cada barra recebe a rigidez geométrica do seu
/// esforço normal (tração enrijece, compressão amolece) e o esforço normal é atualizado por iterações até
/// estabilizar. Vale para deslocamentos pequenos: o equilíbrio leva em conta o efeito do esforço normal sobre a
/// flexão (P-Δ entre os nós e, com as funções de forma cúbicas, P-δ ao longo da barra), mas a geometria não é
/// atualizada (não é uma análise de grandes deslocamentos).
/// Referências: Cook, Malkus e Plesha, Concepts and Applications of Finite Element Analysis, 3ª ed., cap. 14
/// (seções 14.1 e 14.2: análise em dois estágios e matriz de rigidez de tensões); Timoshenko, Strength of
/// Materials, Part II (viga-coluna). As normas pedem esta análise em ABNT NBR 8800:2008, item 4.9, e
/// ABNT NBR 6118:2023, seção 15.
/// </summary>
/// <remarks>
/// A precisão do efeito ao longo da barra depende da discretização: divida em duas ou mais barras as peças com
/// esforço normal próximo da carga crítica. Os esforços ao longo da barra são calculados com as forças de
/// extremidade (que já incluem o efeito de 2ª ordem); a parcela N·δ entre os nós não entra no diagrama.
/// Os resultados não podem ser somados aos de outros casos. Barras só de tração ou só de compressão são
/// desligadas e religadas durante as iterações.
/// </remarks>
public static class PDeltaAnalysis
{
    /// <summary>Máximo de iterações quando nada é informado.</summary>
    public const int DefaultMaxIterations = 50;

    /// <summary>Incógnitas a partir das quais a conferência por <see cref="Linear.Definiteness"/> compensa a fatoração.</summary>
    private const int LargeSystem = 5000;

    /// <summary>
    /// Encurtamento acima do qual o tirante mantido ligado (PDELTA_TIRANTES_MANTIDOS) está empurrando de verdade: aí a
    /// perda de rigidez é acusada. 5·10⁻⁵ dá 1,3 kN num redondo de 12,7 mm, cerca de 3% do escoamento.
    /// </summary>
    private const double HeldStrainLimit = 5e-5;

    /// <summary>Resolve o caso de carga com efeitos de 2ª ordem.</summary>
    /// <param name="model">Modelo estrutural.</param>
    /// <param name="loadCase">Caso de carga (já com os coeficientes de ponderação, pois o efeito não é linear).</param>
    /// <param name="tolerance">Variação relativa do esforço normal aceita entre duas iterações (maior que zero).</param>
    /// <param name="maxIterations">
    /// Máximo de iterações (1 ou mais); sem convergir nesse número, a análise falha com o diagnóstico
    /// <c>PDELTA_NAO_CONVERGIU</c>.
    /// </param>
    public static AnalysisResult Run(
        StructuralModel model,
        LoadCase loadCase,
        double tolerance = 1e-9,
        int maxIterations = DefaultMaxIterations)
    {
        using var scope = AnalysisScope.Enter("P-Delta");
        return RunCore(model, loadCase, tolerance, maxIterations);
    }

    /// <summary>
    /// A mesma análise, com cancelamento e progresso: <paramref name="cancellationToken"/> é conferido entre passos e
    /// iterações (interrompe com <see cref="OperationCanceledException"/>) e <paramref name="progress"/> recebe o
    /// andamento (<see cref="AnalysisProgress"/>). O resultado é o mesmo da outra sobrecarga.
    /// </summary>
    public static AnalysisResult Run(
        StructuralModel model,
        LoadCase loadCase,
        CancellationToken cancellationToken,
        IProgress<AnalysisProgress>? progress = null,
        double tolerance = 1e-9,
        int maxIterations = DefaultMaxIterations,
        LinearStaticAnalysis.FactorCache? factors = null)
        => Run(model, loadCase, cancellationToken, progress, tolerance, maxIterations, factors, linearTerms: null);

    /// <summary>
    /// A mesma análise para uma combinação cujos casos já foram resolvidos em 1ª ordem: <paramref name="linearTerms"/>
    /// (resultado linear de cada caso e o seu coeficiente) dá o esforço normal de partida pela soma, sem montar e resolver
    /// a 1ª ordem de novo. Vale só para pórtico sem cascas, sólidos e partes de um só sentido; fora disso (ou sem a
    /// fatoração dos casos ainda viva), resolve a 1ª ordem como a outra sobrecarga. O resultado é o mesmo.
    /// </summary>
    public static AnalysisResult Run(
        StructuralModel model,
        LoadCase loadCase,
        CancellationToken cancellationToken,
        IProgress<AnalysisProgress>? progress,
        double tolerance,
        int maxIterations,
        LinearStaticAnalysis.FactorCache? factors,
        IReadOnlyList<(AnalysisResult Result, double Factor)>? linearTerms)
    {
        using var scope = AnalysisScope.Enter("P-Delta", cancellationToken, progress);
        if (!(tolerance > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(tolerance), "A tolerância do P-Delta precisa ser maior que zero.");
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(maxIterations, 1);
        return Solve(model, loadCase, tolerance, out _, out _, maxIterations, factors, linearTerms);
    }

    /// <summary>
    /// P-Delta com uma rigidez geométrica só, como o caso de P-Delta do SAP2000/ETABS: a combinação
    /// <paramref name="reference"/> (a de gravidade) é resolvida em 2ª ordem, e o esforço normal e a membrana dela montam
    /// K + K_g, com que cada caso de <paramref name="cases"/> é resolvido linearmente. Os resultados dos casos se somam:
    /// cada combinação sai da soma, sem iterar. Aproximação: o esforço normal de cada combinação é o da referência, e o da
    /// combinação com vento dominante, em alguns pilares, passa dele (P-Delta menor ali). Não vale com barras de um só
    /// sentido, base que descola ou sólidos (aí a combinação é caso único).
    /// </summary>
    /// <param name="referenceAxial">Esforço normal da referência em 2ª ordem (tração positiva), por barra.</param>
    public static IReadOnlyList<AnalysisResult> FixedGeometric(
        StructuralModel model,
        LoadCase reference,
        IReadOnlyList<LoadCase> cases,
        double tolerance,
        int maxIterations,
        LinearStaticAnalysis.FactorCache? factors,
        out IReadOnlyDictionary<int, double> referenceAxial)
    {
        var solved = Solve(model, reference, tolerance, out var axial, out var membrane, maxIterations, factors);
        var state = new StiffnessState(axial, membrane, ShellMembraneNodes(model, solved), null, null);
        referenceAxial = axial;
        // Todos os casos com a mesma matriz: o primeiro fatora e os outros reaproveitam pelo cache.
        var cache = factors ?? new LinearStaticAnalysis.FactorCache();
        var note = Diagnostic.Create(
            "PDELTA_RIGIDEZ_UNICA", $"2ª ordem com uma rigidez geométrica só, a da combinação \"{reference.Name}\" em P-Delta: este caso se soma aos outros.");
        return cases.Select(c =>
        {
            var r = LinearStaticAnalysis.RunOnce(model, c, StiffnessState.Options(state, factors: cache), out _);
            return r.WithNotes(r.Diagnostics.Append(note).ToList());
        }).ToList();
    }

    /// <summary>Corpo da análise (o contexto de cancelamento e progresso já está aberto).</summary>
    private static AnalysisResult RunCore(StructuralModel model, LoadCase loadCase, double tolerance, int maxIterations, LinearStaticAnalysis.FactorCache? factors = null)
    {
        if (!(tolerance > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(tolerance), "A tolerância do P-Delta precisa ser maior que zero.");
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(maxIterations, 1);
        return Solve(model, loadCase, tolerance, out _, out _, maxIterations, factors);
    }

    /// <summary>
    /// Amplificação acima da qual sai PDELTA_PERTO_DA_CRITICA: 2 = fator de flambagem 2 (B2 de 2, bem acima do 1,55 que a
    /// NBR 8800:2024, 4.10.4, aceita na análise simplificada).
    /// </summary>
    internal const double CriticalAmplification = 2.0;

    /// <summary>
    /// Maior deslocamento horizontal da 2ª ordem dividido pelo da 1ª ordem (zero sem 1ª ordem conhecida). Só o horizontal:
    /// a flecha das lajes, que quase não se amplia, esconderia o deslocamento lateral.
    /// </summary>
    private static double Amplification(StructuralModel model, AnalysisResult second, AnalysisResult? first,
        IReadOnlyList<(AnalysisResult Result, double Factor)>? terms)
    {
        static double Size(NodeDisplacement d) => Math.Sqrt(d.Ux * d.Ux + d.Uy * d.Uy);
        double FirstAt(int node)
        {
            if (first is not null)
            {
                return Size(first.Displacement(node));
            }

            double x = 0, y = 0;
            foreach (var (r, f) in terms ?? [])
            {
                var d = r.Displacement(node);
                (x, y) = (x + f * d.Ux, y + f * d.Uy);
            }

            return Math.Sqrt(x * x + y * y);
        }

        if (first is null && terms is null)
        {
            return 0;
        }

        double max1 = 0, max2 = 0;
        foreach (var n in model.Nodes)
        {
            max1 = Math.Max(max1, FirstAt(n.Id));
            max2 = Math.Max(max2, Size(second.Displacement(n.Id)));
        }

        return max1 > 0 ? max2 / max1 : 0;
    }

    internal static AnalysisResult Solve(
        StructuralModel model, LoadCase loadCase, double tolerance, out IReadOnlyDictionary<int, double> axialForces) =>
        Solve(model, loadCase, tolerance, out axialForces, out _);

    internal static AnalysisResult Solve(
        StructuralModel model,
        LoadCase loadCase,
        double tolerance,
        out IReadOnlyDictionary<int, double> axialForces,
        out IReadOnlyDictionary<int, (double Nx, double Ny, double Nxy)> shellMembrane,
        int maxIterations = DefaultMaxIterations,
        LinearStaticAnalysis.FactorCache? factors = null,
        IReadOnlyList<(AnalysisResult Result, double Factor)>? linearTerms = null)
    {
        // Barras só de tração ou só de compressão: o conjunto de barras desligadas é atualizado junto com o
        // esforço normal, até os dois estabilizarem.
        var limited = model.Members.Where(m => m.AxialLimit != AxialLimit.None).ToList();
        var inactive = new HashSet<int>();
        var data = LinearStaticAnalysis.Check(model, loadCase, factors);
        var oneSided = model.Members.Any(m => m.Foundation is { IsActive: true } f && f.Contact != FoundationContact.Both)
            || model.Shells.Any(sh => sh.FoundationModulus > 0 && sh.FoundationContact != FoundationContact.Both);
        // A rigidez muda pouco entre a 1ª ordem e as iterações (só a geométrica): a fatoração anterior (a dos casos
        // lineares, quando vem no cache) resolve a seguinte por refinamento iterativo, e só se fatora de novo quando
        // ele não converge depressa.
        Linear.Cholesky? nearby = null, ordering = null;
        AnalysisResult? result = null;
        var common = limited.Count == 0 && !oneSided && model.Solids.Count == 0 ? CommonFactor(model, linearTerms) : null;
        var predictor = common is null ? null : factors?.Predictor(model, loadCase, data, common);
        var predicted = predictor?.Predict(data, linearTerms!, tolerance);
        if (predicted is not null && predictor!.Recover(predicted, loadCase, data, factors!, linearTerms!) is { } recovered)
        {
            var started = predicted.Start();
            (axialForces, shellMembrane) = (started.Axial, started.Membrane);
            return recovered.WithNotes(Notes(recovered, predicted.Steps, null));
        }

        var guess = predicted?.Start();
        var summed = common is null || predicted is not null ? null : SummedFirstOrder(model, linearTerms!, common);
        if (predicted is not null)
        {
            nearby = predicted.Factor;
        }
        else if (summed is { } sum)
        {
            // 1ª ordem linear: o esforço normal da combinação é a soma dos casos, e a fatoração deles é a de partida.
            nearby = sum.Factor;
        }
        else if (limited.Count == 0 && !oneSided)
        {
            var first = new LinearStaticAnalysis.SolveOptions { Case = data, Factors = factors };
            result = LinearStaticAnalysis.RunOnce(model, loadCase, first, out _);
            nearby = first.Nearby;
        }
        else
        {
            result = LinearStaticAnalysis.Run(model, loadCase, factors, out nearby);
        }

        // Barras de um só sentido e base que descola: o estado parte do equilíbrio de 1ª ordem e é atualizado a cada iteração.
        var contact = result?.Active?.FoundationContact;
        IReadOnlySet<int> lifted = result?.Active?.LiftedShells ?? new HashSet<int>();
        if (result?.Active is { } state)
        {
            inactive = state.Inactive.ToHashSet();
        }

        var firstOrder = result;
        var axial = guess?.Axial ?? summed?.Axial ?? AxialForces(model, result!);
        var membrane = guess?.Membrane ?? summed?.Membrane ?? ShellMembrane(model, result!);
        var solids = result is null ? null : SolidStresses(model, result);
        var membraneNodes = guess?.MembraneNodes ?? summed?.MembraneNodes ?? ShellMembraneNodes(model, result!);
        var start = guess?.Start;
        var shared = factors ?? new LinearStaticAnalysis.FactorCache();
        // Barras só de tração frouxas que a flambagem esticaria (corrente de terça, X): mantidas ligadas (PDELTA_TIRANTES_MANTIDOS).
        var held = new HashSet<int>();
        (MechanismException Error, int Iteration)? lost = null;
        var turns = new LinearStaticAnalysis.OneSidedTurns();
        for (var iteration = 1; iteration <= maxIterations; iteration++)
        {
            AnalysisScope.Step(iteration - 1, 0);
            var sameSet = true;
            // Fatoração vizinha que resolveu esta iteração por refinamento (nula quando a matriz foi fatorada).
            Linear.Cholesky? refinedWith;
            LinearStaticAnalysis.Snapshot snapshot;
            try
            {
                var options = new LinearStaticAnalysis.SolveOptions
                {
                    AxialForces = axial, Inactive = inactive, HalvePairs = true, ShellMembrane = membrane, ShellMembraneNodes = membraneNodes, SolidStresses = solids,
                    FoundationContact = contact, LiftedShells = lifted, Case = data, Nearby = nearby, Ordering = ordering, Start = start, Shared = shared,
                };
                result = LinearStaticAnalysis.RunOnce(model, loadCase, options, out snapshot);
                refinedWith = ReferenceEquals(options.Nearby, nearby) ? nearby : null;
                start = options.Start;
                ordering = nearby = options.Nearby;
                var nextInactive = LinearStaticAnalysis.Forbidden(limited, snapshot.Elongation);
                nextInactive.ExceptWith(held);
                nextInactive.ExceptWith(turns.Neutral);
                if (!nextInactive.SetEquals(inactive))
                {
                    inactive = turns.Next(inactive, nextInactive);
                    sameSet = false;
                }

                if (oneSided)
                {
                    var nextContact = snapshot.FoundationContact;
                    var sameContact = contact is null
                        ? nextContact.Values.All(c => c.All(x => x))
                        : nextContact.All(kv => kv.Value.SequenceEqual(contact[kv.Key]));
                    if (!sameContact || !snapshot.LiftedShells.SetEquals(lifted))
                    {
                        contact = nextContact;
                        lifted = snapshot.LiftedShells;
                        sameSet = false;
                    }
                }
            }
            catch (MechanismException mechanism) when (Hold(mechanism.NodeId))
            {
                lost ??= (mechanism, iteration);
                // Sem os tirantes frouxos do nó, a compressão tira a rigidez (terça sem a corrente): na flambagem um
                // deles estica e trabalha, então ficam ligados e a iteração se repete.
                nearby = null;
                iteration--;
                continue;
            }
            catch (MechanismException mechanism)
            {
                throw Lost(mechanism, iteration);
            }

            var next = AxialForces(model, result);
            var nextMembrane = ShellMembrane(model, result);
            var nextSolids = SolidStresses(model, result);
            var usedNodes = membraneNodes;
            membraneNodes = ShellMembraneNodes(model, result);
            static double[] Components(SolidStress s) => new[] { s.Sx, s.Sy, s.Sz, s.Sxy, s.Syz, s.Szx };
            var solidScale = nextSolids?.Values.SelectMany(Components).Select(Math.Abs).DefaultIfEmpty(0).Max() ?? 0.0;
            var solidChange = nextSolids?.Select(kv => Components(kv.Value).Zip(Components(solids![kv.Key]), (a, b) => Math.Abs(a - b)).Max())
                .DefaultIfEmpty(0).Max() ?? 0.0;
            solids = nextSolids;
            var scale = next.Values.Select(Math.Abs)
                .Concat(nextMembrane.Values.SelectMany(v => new[] { Math.Abs(v.Nx), Math.Abs(v.Ny), Math.Abs(v.Nxy) }))
                .DefaultIfEmpty(0).Max();
            var change = next.Select(kv => Math.Abs(kv.Value - axial[kv.Key]))
                .Concat(nextMembrane.SelectMany(kv => new[]
                {
                    Math.Abs(kv.Value.Nx - membrane[kv.Key].Nx),
                    Math.Abs(kv.Value.Ny - membrane[kv.Key].Ny),
                    Math.Abs(kv.Value.Nxy - membrane[kv.Key].Nxy),
                }))
                .DefaultIfEmpty(0).Max();
            // Barras sem esforço normal (só fletidas, estrutura isostática): o que muda de uma iteração para outra é arredondamento,
            // desprezível diante da cortante e da rigidez da própria barra.
            bool Settled()
            {
                var forces = result.EndForces.Select(e => Math.Max(Math.Abs(e.FyI), Math.Abs(e.FzI))).DefaultIfEmpty(0).Max();
                return change <= Math.Max(1e-3 * tolerance * forces, 1e-14 * model.Members.Select(m => m.Material.ElasticModulus * m.Section.Area).DefaultIfEmpty(0).Min());
            }

            var (usedAxial, usedMembrane) = (axial, membrane);
            axial = next;
            membrane = nextMembrane;
            // Rotação travada: a trava depende da própria rigidez, e a comparação entre combinações não vale.
            bool Covered() => predicted is not null && !result.Diagnostics.Any(d => d.Code == "ROTACOES_TRAVADAS")
                && predictor!.Stability.Covers(loadCase, data, shared, predicted.Factor, usedAxial, usedMembrane, usedNodes);
            var converged = sameSet && (change <= tolerance * scale || scale == 0 || Settled()) && solidChange <= Math.Max(tolerance, 1e-9) * Math.Max(solidScale, double.Epsilon);
            if (converged && refinedWith is not null
                && !(snapshot.Stiffness.Size >= LargeSystem
                    && (Covered() || Linear.Definiteness.Confirm(snapshot.Stiffness, refinedWith))))
            {
                // O refinamento não enxerga a flambagem que a carga não excita (pilar perfeito acima da carga crítica):
                // a iteração que convergiu só vale se a rigidez for positiva definida; se isso não se confirmar (ou se o sistema for
                // pequeno, em que fatorar custa pouco), ela é refeita com a fatoração direta, que acusa a perda de rigidez.
                nearby = null;
                iteration--;
                continue;
            }

            if (converged)
            {
                var notes = Notes(result, iteration, firstOrder);
                LinearStaticAnalysis.AddSlackNotes(model, inactive, notes);
                turns.AddNotes(limited, snapshot, notes);
                if (held.Count > 0)
                {
                    var ids = held.Order().ToList();
                    var push = ids.Select(id => -axial[id]).Max();
                    // Tirante mantido que acaba comprimido de verdade não estica na flambagem: a perda de rigidez fica.
                    if (model.Members.Where(m => held.Contains(m.Id)).Any(m => -axial[m.Id] > HeldStrainLimit * m.Material.ElasticModulus * m.Section.Area))
                    {
                        throw Lost(lost!.Value.Error, lost.Value.Iteration);
                    }

                    notes.Add(Diagnostic.Create(
                        "PDELTA_TIRANTES_MANTIDOS",
                        $"Barras só de tração que estavam frouxas e ficaram ligadas na 2ª ordem, porque sem elas a compressão tirava a rigidez de um nó (na flambagem uma delas estica): {string.Join(", ", ids)}. Maior compressão nelas: {Math.Max(push, 0):0.###} kN. O travamento que elas dão vale só se existirem na obra, ligadas e sem folga: confira.",
                        Diagnostic.List(EntityKind.Member, "barras", ids).Append(("compressao", Math.Max(push, 0))).ToArray()));
                }

                axialForces = axial;
                shellMembrane = membrane;
                return result.WithNotes(notes, new ActiveState(inactive, contact, lifted));
            }
        }

        throw new InvalidOperationException("A análise P-Delta não convergiu.").With("PDELTA_NAO_CONVERGIU");

        List<Diagnostic> Notes(AnalysisResult solved, int iterations, AnalysisResult? first)
        {
            var notes = solved.Diagnostics.ToList();
            notes.Add(Diagnostic.Create(
                "PDELTA_NAO_SOMAVEL",
                $"Análise de 2ª ordem (P-Delta), {iterations} iteração(ões): os resultados deste caso não podem ser somados aos de outros casos.",
                ("iteracoes", iterations)));
            if (Amplification(model, solved, first, linearTerms) is var amp and > CriticalAmplification)
            {
                // Deslocamento amplificado por 1/(1 − 1/α_cr): α_cr = A/(A − 1).
                notes.Add(Diagnostic.Create(
                    "PDELTA_PERTO_DA_CRITICA",
                    $"A 2ª ordem multiplicou o maior deslocamento horizontal por {amp:0.0}: a carga está perto da crítica (fator de flambagem ≈ {amp / (amp - 1):0.00}). O P-Delta perde precisão aí e o resultado depende muito das imperfeições e da rigidez adotada; confira a flambagem e enrijeça a estrutura.",
                    ("amplificacao", amp), ("fatorCritico", amp / (amp - 1))));
            }

            return notes;
        }

        Exception Lost(MechanismException mechanism, int iteration)
        {
            // A 1ª ordem já resolveu (fora deste laço); aqui a rigidez sem rigidez geométrica era regular. A perda
            // de rigidez vem da compressão (flambagem) ou de uma mudança do estado: barras que só trabalham num
            // sentido saindo, base que descola. Mantém o nó e o grau de liberdade do mecanismo e a exceção original.
            var changedState = limited.Count > 0 || oneSided;
            // O nó pode ser de uma divisão feita só no cálculo, que a tela não mostra: diz onde fica e de que barras é.
            var at = model.Nodes.FirstOrDefault(n => n.Id == mechanism.NodeId);
            var bars = at is null ? [] : model.Members.Where(m => m.Start.Id == at.Id || m.End.Id == at.Id).OrderBy(m => m.Id).ToList();
            var where = at is null ? "" : string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"),
                $"O nó fica em x = {at.X:0.00}, y = {at.Y:0.00}, z = {at.Z:0.00} m{(bars.Count == 0 ? "" : $", em barra de {string.Join(", ", bars.Select(m => m.Section.Name).Distinct())}")}. ");
            return new InvalidOperationException(
                $"A estrutura perdeu a rigidez na iteração {iteration} da análise de 2ª ordem ({mechanism.Plain}) " + where
                + (changedState
                    ? "Pode ser flambagem (a compressão passa da carga crítica) ou um mecanismo criado por barras de um só sentido que saíram ou por base que descolou; confira a análise de flambagem e o estado dessas partes."
                    : "Na 1ª ordem a estrutura era estável: a compressão passa da carga crítica de flambagem."),
                mechanism).With(changedState ? "PDELTA_PERDA_DE_RIGIDEZ_ESTADO" : "PDELTA_PERDA_DE_RIGIDEZ", [(DiagnosticPart)EntityRef.Node(mechanism.NodeId), ("iteracao", iteration), ("grau", mechanism.DegreeOfFreedom),
                    .. bars.Select(m => (DiagnosticPart)EntityRef.Member(m.Id))]);
        }

        bool Hold(int node)
        {
            // Os tirantes frouxos da linha de tirantes que passa pelo nó (a corrente segue de terça em terça).
            var ties = limited.Where(m => m.AxialLimit == AxialLimit.TensionOnly).ToList();
            var reached = new HashSet<int> { node };
            var slack = new List<int>();
            for (var grew = true; grew;)
            {
                grew = false;
                foreach (var m in ties.Where(m => reached.Contains(m.Start.Id) != reached.Contains(m.End.Id)))
                {
                    reached.Add(m.Start.Id);
                    reached.Add(m.End.Id);
                    grew = true;
                }
            }

            slack.AddRange(ties.Where(m => reached.Contains(m.Start.Id) && inactive.Contains(m.Id)).Select(m => m.Id));
            if (slack.Count == 0)
            {
                // O nó do mecanismo pode ser outro (a ponta da barra que flamba): tenta com todos os frouxos.
                slack.AddRange(ties.Where(m => inactive.Contains(m.Id)).Select(m => m.Id));
            }
            if (slack.Count == 0)
            {
                return false;
            }

            held.UnionWith(slack);
            inactive.ExceptWith(slack);
            return true;
        }
    }

    /// <summary>
    /// Fatoração comum aos casos lineares da combinação; nulo quando falta algum termo, algum caso não é do mesmo modelo
    /// ou não guardou a fatoração, ou as fatorações diferem.
    /// </summary>
    private static Linear.Cholesky? CommonFactor(StructuralModel model, IReadOnlyList<(AnalysisResult Result, double Factor)>? terms)
    {
        Linear.Cholesky? factor = null;
        foreach (var (r, _) in terms ?? [])
        {
            if (r.Factor is null || !r.Factor.TryGetTarget(out var f) || (factor is not null && !ReferenceEquals(f, factor))
                || r.Active is not null || !r.IsOf(model))
            {
                return null;
            }

            factor = f;
        }

        return factor;
    }

    /// <summary>Esforço normal das barras e de membrana das cascas (no centro e nos nós) de 1ª ordem pela soma dos casos lineares.</summary>
    private static (Dictionary<int, double> Axial, Dictionary<int, (double Nx, double Ny, double Nxy)> Membrane,
        Dictionary<int, ShellForces[]> MembraneNodes, Linear.Cholesky Factor)? SummedFirstOrder(
        StructuralModel model, IReadOnlyList<(AnalysisResult Result, double Factor)> terms, Linear.Cholesky factor)
    {
        var axial = model.Members.ToDictionary(m => m.Id, m => terms.Sum(t => t.Factor * t.Result.AxialForceAt(m.Id, m.Length / 2)));
        var membrane = model.Shells.ToDictionary(sh => sh.Id, sh => (
            terms.Sum(t => t.Factor * t.Result.Shell(sh.Id).Nx),
            terms.Sum(t => t.Factor * t.Result.Shell(sh.Id).Ny),
            terms.Sum(t => t.Factor * t.Result.Shell(sh.Id).Nxy)));
        // Só a membrana entra na rigidez geométrica: o resto dos esforços nos nós fica zerado.
        var nodes = model.Shells.ToDictionary(sh => sh.Id, sh => terms[0].Result.ShellNodalResults[sh.Id].AtNodes
            .Select((_, i) => new ShellForces(sh.Id,
                terms.Sum(t => t.Factor * t.Result.ShellNodalResults[sh.Id].AtNodes[i].Nx),
                terms.Sum(t => t.Factor * t.Result.ShellNodalResults[sh.Id].AtNodes[i].Ny),
                terms.Sum(t => t.Factor * t.Result.ShellNodalResults[sh.Id].AtNodes[i].Nxy), 0, 0, 0, 0, 0)).ToArray());
        return (axial, membrane, nodes, factor);
    }

    /// <summary>Tensões no centro de cada sólido, para a rigidez geométrica; nulo quando o modelo não tem sólidos.</summary>
    internal static Dictionary<int, SolidStress>? SolidStresses(StructuralModel model, AnalysisResult result) =>
        model.Solids.Count == 0 ? null : model.Solids.ToDictionary(s => s.Id, s => result.Solid(s.Id));

    /// <summary>Esforços de membrana nos nós de cada casca (eixos locais do elemento).</summary>
    internal static Dictionary<int, ShellForces[]> ShellMembraneNodes(StructuralModel model, AnalysisResult result) =>
        model.Shells.ToDictionary(s => s.Id, s => result.ShellNodalResults[s.Id].AtNodes);

    /// <summary>Esforços de membrana no centro de cada casca (eixos locais).</summary>
    internal static Dictionary<int, (double Nx, double Ny, double Nxy)> ShellMembrane(StructuralModel model, AnalysisResult result) =>
        model.Shells.ToDictionary(s => s.Id, s => (result.Shell(s.Id).Nx, result.Shell(s.Id).Ny, result.Shell(s.Id).Nxy));

    /// <summary>Esforço normal de cada barra no meio do comprimento (tração positiva).</summary>
    internal static Dictionary<int, double> AxialForces(StructuralModel model, AnalysisResult result) =>
        model.Members.ToDictionary(m => m.Id, m => result.AxialForceAt(m.Id, m.Length / 2));
}

/// <summary>
/// Estado de um caso de rigidez (resolvido em 2ª ordem) para as análises que linearizam em torno dele — vibração,
/// espectro, harmônica e histórico no tempo: esforço normal das barras, esforços de membrana das cascas (no centro e
/// nos nós), tensões dos sólidos e o estado das partes de um só sentido (barras frouxas fora, contato com a base).
/// </summary>
internal sealed record StiffnessState(
    IReadOnlyDictionary<int, double> Axial,
    IReadOnlyDictionary<int, (double Nx, double Ny, double Nxy)> Membrane,
    IReadOnlyDictionary<int, ShellForces[]> MembraneNodes,
    IReadOnlyDictionary<int, SolidStress>? Solids,
    ActiveState? Active)
{
    public static StiffnessState From(StructuralModel model, LoadCase stiffnessCase)
    {
        var result = PDeltaAnalysis.Solve(model, stiffnessCase, 1e-9, out var axial, out var membrane);
        return new StiffnessState(
            axial, membrane, PDeltaAnalysis.ShellMembraneNodes(model, result), PDeltaAnalysis.SolidStresses(model, result), result.Active);
    }

    /// <summary>Opções de montagem com este estado (ou sem estado nenhum, quando nulo).</summary>
    public static LinearStaticAnalysis.SolveOptions Options(
        StiffnessState? state, ModalOptions? mass = null, double[]? imposed = null, LinearStaticAnalysis.FactorCache? factors = null) => new()
    {
        AxialForces = state?.Axial,
        ShellMembrane = state?.Membrane,
        ShellMembraneNodes = state?.MembraneNodes,
        SolidStresses = state?.Solids,
        Inactive = state?.Active?.Inactive ?? new HashSet<int>(),
        HalvePairs = true,
        FoundationContact = state?.Active?.FoundationContact,
        LiftedShells = state?.Active?.LiftedShells ?? new HashSet<int>(),
        Mass = mass?.Mass,
        MaterialMass = mass?.MaterialMass ?? true,
        NodalMasses = mass?.NodalMasses ?? Array.Empty<NodalMass>(),
        RotaryInertia = mass?.RotaryInertia ?? false,
        Imposed = imposed,
        Factors = factors,
    };
}
