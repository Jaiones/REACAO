using Reacao.Core.Model;
using Reacao.Solver.Linear;

namespace Reacao.Solver;

/// <summary>Esforços de uma barra na análise de grandes deslocamentos, nos eixos que acompanham a barra deformada.</summary>
/// <param name="Axial">Esforço normal (tração positiva).</param>
/// <param name="MomentStart">Momento fletor na extremidade inicial (convenção de My: positivo traciona a face −z local).</param>
/// <param name="MomentEnd">Momento fletor na extremidade final (mesma convenção).</param>
public sealed record LargeDisplacementMember(double Axial, double MomentStart, double MomentEnd);

/// <summary>
/// Esforços e deslocamentos (eixos globais) numa seção de uma barra dividida pela análise: na ponta inicial e no fim
/// de cada trecho. O momento segue a convenção de <see cref="LargeDisplacementMember"/>.
/// </summary>
public sealed record LargeDisplacementStation(double X, double Axial, double Moment, double Ux, double Uy, double Uz);

/// <summary>Estado convergido de um passo de carga.</summary>
public sealed record LargeDisplacementStep(
    double LoadFactor,
    IReadOnlyDictionary<int, NodeDisplacement> Displacements,
    IReadOnlyDictionary<int, SupportReaction> Reactions,
    IReadOnlyDictionary<int, LargeDisplacementMember> Members,
    int Iterations)
{
    /// <summary>Esforços no centro de cada casca, nos eixos que acompanham o elemento deformado.</summary>
    public IReadOnlyDictionary<int, ShellForces> Shells { get; init; } = new Dictionary<int, ShellForces>();

    /// <summary>Tensão de Cauchy no centro de cada sólido (eixos globais).</summary>
    public IReadOnlyDictionary<int, SolidStress> Solids { get; init; } = new Dictionary<int, SolidStress>();

    /// <summary>Seções ao longo das barras divididas pela análise (com <c>memberDivisions</c> ou <c>fiberDivisions</c>).</summary>
    public IReadOnlyDictionary<int, IReadOnlyList<LargeDisplacementStation>> Stations { get; init; } =
        new Dictionary<int, IReadOnlyList<LargeDisplacementStation>>();
}

/// <summary>
/// Cabo com catenária na análise de grandes deslocamentos: a barra de treliça <paramref name="Member"/> (que dá os
/// nós e E·A) é tratada como cabo elástico com peso próprio <paramref name="WeightPerLength"/> (força por
/// comprimento indeformado, para baixo em Z) e comprimento indeformado <paramref name="UnstressedLength"/>. O peso do
/// cabo age sempre inteiro, não é multiplicado pelo fator de carga.
/// </summary>
public sealed record CableElement(Member Member, double UnstressedLength, double WeightPerLength);

/// <summary>Opções do controle por comprimento de arco.</summary>
public sealed record ArcLengthOptions
{
    /// <summary>Fator de carga do primeiro passo (previsão tangente); define o comprimento de arco inicial.</summary>
    public double InitialLoadFactor { get; init; } = 0.1;

    /// <summary>Número máximo de passos convergidos.</summary>
    public int MaxSteps { get; init; } = 100;

    /// <summary>A análise para quando o módulo do fator de carga chega a este valor.</summary>
    public double MaxLoadFactor { get; init; } = 1.0;

    /// <summary>Critério de parada do usuário, avaliado a cada passo convergido (por exemplo, um deslocamento alvo).</summary>
    public Func<LargeDisplacementStep, bool>? Stop { get; init; }

    public double Tolerance { get; init; } = 1e-9;
    public int MaxIterations { get; init; } = 30;

    /// <summary>Número de iterações que mantém o comprimento de arco; com menos ele cresce, com mais diminui.</summary>
    public int DesiredIterations { get; init; } = 4;

    /// <summary>Maior fator de crescimento do comprimento de arco de um passo para o seguinte.</summary>
    public double MaxGrowth { get; init; } = 1.5;
}

/// <summary>
/// Análise estática com grandes deslocamentos e grandes rotações (não linearidade geométrica completa), pela
/// formulação corrotacional: cada barra tem um sistema de eixos que acompanha a sua corda; nele as deformações são
/// pequenas e valem as relações lineares da barra, e toda a não linearidade vem da mudança de posição e de direção.
/// O carregamento (forças nodais de direção fixa e deslocamentos impostos) cresce em passos e cada passo é
/// equilibrado por Newton-Raphson com a rigidez tangente (material + geométrica).
/// Referências: Crisfield, Non-linear Finite Element Analysis of Solids and Structures, vol. 1, cap. 7 (viga
/// corrotacional plana) e cap. 3 (treliça); Cook, Malkus e Plesha, 3ª ed., cap. 17 (problemas não lineares).
/// </summary>
/// <remarks>
/// Aceita barras de treliça, cabos e barras de pórtico (plano ou espaço; seção variável, deformação por cortante,
/// ligações semirrígidas e liberações; sem trecho rígido próprio), cascas (ver <see cref="LargeDisplacementShell"/>)
/// e sólidos. As cargas nas barras e nas superfícies entram como cargas nodais equivalentes da geometria inicial.
/// Barras com seção de fibras e sólidos com plasticidade têm material não linear com história. Um passo que não
/// converge é dividido automaticamente. No modelo espacial as rotações são finitas: a rotação devolvida é o vetor de
/// rotação (eixo × ângulo) de cada nó, e um giro imposto num apoio é aplicado em torno de eixos fixos.
/// </remarks>
public static class LargeDisplacementAnalysis
{
    private const int Dof = 6;

    /// <param name="steps">Número de passos de carga iguais.</param>
    /// <param name="tolerance">Tolerância relativa do desequilíbrio de forças.</param>
    public static IReadOnlyList<LargeDisplacementStep> Run(
        StructuralModel model,
        LoadCase loadCase,
        int steps = 10,
        double tolerance = 1e-9,
        int maxIterations = 50,
        IReadOnlyList<CableElement>? cables = null,
        IReadOnlyDictionary<Member, FiberSection>? fibers = null,
        IReadOnlyDictionary<SolidElement, SolidPlasticMaterial>? solidMaterials = null,
        int fiberDivisions = 4,
        int memberDivisions = 1,
        IReadOnlyDictionary<ShellElement, LayeredSection>? layeredSections = null)
    {
        using var scope = AnalysisScope.Enter("grandes deslocamentos");
        return RunCore(model, loadCase, steps, tolerance, maxIterations, cables, fibers, solidMaterials, fiberDivisions, memberDivisions, layeredSections);
    }

    /// <summary>
    /// A mesma análise, com cancelamento e progresso: <paramref name="cancellationToken"/> é conferido entre passos e
    /// iterações (interrompe com <see cref="OperationCanceledException"/>) e <paramref name="progress"/> recebe o
    /// andamento (<see cref="AnalysisProgress"/>). O resultado é o mesmo da outra sobrecarga.
    /// </summary>
    public static IReadOnlyList<LargeDisplacementStep> Run(
        StructuralModel model,
        LoadCase loadCase,
        CancellationToken cancellationToken,
        IProgress<AnalysisProgress>? progress = null,
        int steps = 10,
        double tolerance = 1e-9,
        int maxIterations = 50,
        IReadOnlyList<CableElement>? cables = null,
        IReadOnlyDictionary<Member, FiberSection>? fibers = null,
        IReadOnlyDictionary<SolidElement, SolidPlasticMaterial>? solidMaterials = null,
        int fiberDivisions = 4,
        int memberDivisions = 1,
        IReadOnlyDictionary<ShellElement, LayeredSection>? layeredSections = null)
    {
        using var scope = AnalysisScope.Enter("grandes deslocamentos", cancellationToken, progress);
        return RunCore(model, loadCase, steps, tolerance, maxIterations, cables, fibers, solidMaterials, fiberDivisions, memberDivisions, layeredSections);
    }

    /// <summary>Corpo da análise (o contexto de cancelamento e progresso já está aberto).</summary>
    private static IReadOnlyList<LargeDisplacementStep> RunCore(
        StructuralModel model, LoadCase loadCase, int steps = 10, double tolerance = 1e-9, int maxIterations = 50,
        IReadOnlyList<CableElement>? cables = null, IReadOnlyDictionary<Member, FiberSection>? fibers = null,
        IReadOnlyDictionary<SolidElement, SolidPlasticMaterial>? solidMaterials = null, int fiberDivisions = 4, int memberDivisions = 1,
        IReadOnlyDictionary<ShellElement, LayeredSection>? layeredSections = null)
    {
        var problem = new Problem(model, loadCase, cables, fibers, solidMaterials, fiberDivisions, memberDivisions, layeredSections);
        var previousLambda = 0.0;
        var results = new List<LargeDisplacementStep>();
        for (var step = 1; step <= steps; step++)
        {
            var lambda = (double)step / steps;
            var increment = lambda - previousLambda;
            var iterations = 0;
            var cuts = 0;
            double[] inner = Array.Empty<double>();
            while (previousLambda < lambda - 1e-14)
            {
                // Passo que não converge é dividido ao meio (até mil vezes menor) antes de desistir.
                var target = Math.Min(lambda, previousLambda + increment);
                var saved = problem.Save();
                problem.LoadFactor = target;
                problem.Impose(target, previousLambda);
                var outcome = Equilibrate(problem, target, tolerance, maxIterations, out inner, out iterations);
                if (outcome == Outcome.Converged)
                {
                    problem.Commit();
                    previousLambda = target;
                    continue;
                }

                // Arredondamento não melhora dividindo o passo: duas tentativas bastam.
                if (++cuts > (outcome == Outcome.BelowRoundoff ? 2 : 10))
                {
                    if (outcome == Outcome.BelowRoundoff)
                    {
                        throw BelowRoundoffError(tolerance);
                    }

                    throw new InvalidOperationException(outcome == Outcome.Singular
                        ? $"A rigidez tangente ficou singular no passo {step}: a estrutura chegou a um ponto limite ou é um mecanismo. Use a análise por comprimento de arco para passar de pontos limite."
                        : outcome == Outcome.Inverted
                            ? $"A análise de grandes deslocamentos parou no passo {step} de {steps}.{InversionMessage(problem)}"
                            : $"A análise de grandes deslocamentos não convergiu no passo {step} de {steps}. Aumente o número de passos.").With(outcome == Outcome.Singular ? "GRANDES_SINGULAR" : outcome == Outcome.Inverted ? "GRANDES_SOLIDO_INVERTIDO" : "GRANDES_NAO_CONVERGIU", InversionParts(outcome == Outcome.Inverted ? problem : null, ("passo", step), ("passos", steps)));
                }

                problem.Restore(saved);
                increment /= 2;
            }

            // Controle de carga não passa de um ponto crítico: na estrutura perfeita, acima da carga de flambagem o Newton
            // ainda acha o equilíbrio da trajetória fundamental, que é instável (tangente com autovalor negativo).
            if (problem.LastTangent is { } tangent && problem.NegativeDirections(tangent) is var negative and > 0)
            {
                var stable = results.Count > 0 ? results[^1].LoadFactor : 0.0;
                throw new InvalidOperationException(
                    $"Equilíbrio instável: no passo {step} de {steps} (fator de carga {lambda:G4}) a carga passou da crítica, entre {stable:G4} e {lambda:G4} da carga do caso, e a rigidez tangente tem {negative} direção(ões) de flambagem. O equilíbrio achado não se mantém e o resultado não vale. Confira a estabilidade da estrutura ou do elemento (flambagem global, lateral com torção, de barra); para seguir além da carga crítica, ponha uma imperfeição inicial ou use o comprimento de arco.")
                    .With("GRANDES_EQUILIBRIO_INSTAVEL", ("passo", step), ("passos", steps), ("fatorEstavel", stable), ("fator", lambda), ("direcoes", negative));
            }

            previousLambda = lambda;
            results.Add(problem.Collect(inner, lambda, iterations));
            AnalysisScope.Step(step, steps, lambda);
        }

        return results;
    }

    private enum Outcome
    {
        Converged,
        NotConverged,
        Singular,

        /// <summary>Algum sólido ficou com det F abaixo de <see cref="MinimumVolumeRatio"/> num ponto de integração.</summary>
        Inverted,

        /// <summary>
        /// O resíduo parou num valor minúsculo, acima da tolerância pedida: se nem dividindo o passo fechar, a
        /// tolerância está abaixo do arredondamento.
        /// </summary>
        BelowRoundoff,
    }

    /// <summary>Resíduo relativo abaixo do qual um Newton que não fecha está parado no arredondamento, e não longe.</summary>
    private const double StagnationLevel = 1e-8;

    /// <summary>Menor resíduo relativo (norma/escala) do último Newton, para a mensagem da tolerância.</summary>
    [ThreadStatic]
    private static double _bestResidual;

    private static InvalidOperationException BelowRoundoffError(double tolerance)
    {
        // Sugestão: a potência de 10 acima de dez vezes o resíduo alcançado.
        var suggestion = Math.Pow(10, Math.Ceiling(Math.Log10(10 * _bestResidual)));
        return new InvalidOperationException(
            $"A análise de grandes deslocamentos não fecha com a tolerância {tolerance:G2}: o resíduo parou em {_bestResidual:E1} da escala das forças, no arredondamento desta malha. Use tolerância de {suggestion:G1} ou maior.")
            .With("GRANDES_TOLERANCIA_ABAIXO_DO_ARREDONDAMENTO", ("tolerancia", tolerance), ("residuo", _bestResidual), ("sugestao", suggestion));
    }

    /// <summary>
    /// Menor razão de volume det F aceita num ponto de integração de sólido. Abaixo disso o elemento está esmagado
    /// ou invertido e a iteração é recusada (o passo é refeito menor). A lei elástica dos grandes deslocamentos
    /// (Saint-Venant–Kirchhoff) vale para deformações pequenas e não distingue F de −F: sem esta verificação o
    /// equilíbrio pode convergir num elemento virado do avesso, com a tensão de sinal trocado.
    /// </summary>
    internal const double MinimumVolumeRatio = 1e-3;

    /// <summary>Partes do diagnóstico, com o sólido, o ponto e o det F da inversão quando houver.</summary>
    private static DiagnosticPart[] InversionParts(Problem? problem, params DiagnosticPart[] parts) =>
        problem?.LastInversion is { } v
            ? parts.Concat(new DiagnosticPart[] { EntityRef.Solid(v.Solid), ("ponto", v.Point + 1), ("detF", v.Det), ("minimo", MinimumVolumeRatio) }).ToArray()
            : parts;

    private static string InversionMessage(Problem problem) => problem.LastInversion is { } v
        ? $" O sólido {v.Solid} ficou esmagado ou invertido no ponto de integração {v.Point + 1} (det F = {v.Det:G4}, menor aceito {MinimumVolumeRatio:G2}): a deformação passou do que a formulação (deformações pequenas) representa."
        : string.Empty;

    /// <summary>Newton-Raphson até o equilíbrio com o fator de carga dado; não confirma o passo.</summary>
    private static Outcome Equilibrate(Problem problem, double lambda, double tolerance, int maxIterations, out double[] inner, out int iterations)
    {
        inner = Array.Empty<double>();
        iterations = 0;
        _bestResidual = double.PositiveInfinity;
        for (var iteration = 1; iteration <= maxIterations; iteration++)
        {
            AnalysisScope.Check();
            iterations = iteration;
            problem.ExactTangent = iteration > 12;
            SparseMatrix k;
            LocalConvergence.Reset();
            try
            {
                problem.Assemble(out k, out inner);
                problem.LastTangent = k;
            }
            catch (InvalidOperationException)
            {
                // Falha local de um elemento (Newton interno sem convergir, casca degenerada): o passo é dividido.
                return Outcome.NotConverged;
            }

            if (problem.Inversion is not null)
            {
                return Outcome.Inverted;
            }

            var residual = problem.Residual(lambda, inner, out var norm, out var scale);
            if (iteration > 1 && scale > 0)
            {
                _bestResidual = Math.Min(_bestResidual, norm / scale);
            }

            // Piso de arredondamento: as forças internas são diferenças de parcelas da ordem de EA.
            // Só aceita se os Newtons locais dos elementos também convergiram neste estado.
            if (iteration > 1 && norm <= Math.Max(tolerance * scale, 1e-12 * problem.Roundoff) && !LocalConvergence.Failed)
            {
                return Outcome.Converged;
            }

            if (!double.IsFinite(norm))
            {
                return Outcome.NotConverged;
            }

            double[] delta;
            try
            {
                delta = problem.Solve(k, residual);
            }
            catch (InvalidOperationException)
            {
                return Outcome.Singular;
            }

            problem.Apply(delta);
        }

        // Chegou perto do equilíbrio e parou acima da tolerância: é a tolerância que está abaixo do arredondamento.
        return _bestResidual <= StagnationLevel && _bestResidual > tolerance && !LocalConvergence.Failed
            ? Outcome.BelowRoundoff
            : Outcome.NotConverged;
    }

    /// <summary>
    /// Construção em etapas com grandes deslocamentos: cada etapa acrescenta ou retira barras, cascas e sólidos e
    /// aplica ações, e a estrutura que existe naquele momento é equilibrada na posição deformada, a partir do estado
    /// da etapa anterior. Um elemento entra sem esforço na posição em que os seus nós estão: a barra e a casca
    /// guardam as deformações desse instante como referência, e o sólido passa a ter a forma desse instante como
    /// forma sem tensão. Ao sair, o esforço do elemento some e o resto da estrutura se reequilibra. As ações das
    /// etapas se acumulam: forças (de direção fixa), temperatura e alongamento imposto nas barras, recalque de apoio
    /// e pressão seguidora. Com <paramref name="fibers"/>, as barras indicadas têm material não linear com história.
    /// Todas as barras começam fora da estrutura; cascas e sólidos que não aparecem em nenhum
    /// <see cref="ConstructionStage.AddShells"/> ou <see cref="ConstructionStage.AddSolids"/> estão presentes desde
    /// o início. Devolve o estado ao fim de cada etapa.
    /// Com <paramref name="creep"/>, as barras indicadas fluem e retraem entre uma etapa e a seguinte (instantes em
    /// <see cref="ConstructionStage.Time"/>) e da última até <paramref name="finalTime"/>, pelo método passo a passo
    /// com o módulo efetivo ajustado pela idade (coeficiente <paramref name="aging"/>), como na análise linear em
    /// etapas; depois de cada intervalo em que o tempo corre a lista devolvida ganha mais um estado. Com
    /// <paramref name="creepIntervals"/> maior que 1, cada intervalo é dividido (χ = 0,5 em cada passo). Nas barras de
    /// fibras flui cada fibra de concreto (fissuração e fluência juntas), por preditor explícito com corretor do ponto
    /// médio (2ª ordem no passo de tempo), com pelo menos 6 passos por intervalo. Com <paramref name="shellCreep"/>, as
    /// cascas indicadas fluem e retraem pelo mesmo método, sobre a deformação local da casca corrotacional (a fluência é
    /// φ vezes a deformação elástica; a retração encurta o plano do elemento). Com <paramref name="solidCreep"/>, os sólidos
    /// indicados fluem do mesmo modo em cada ponto de integração, sobre a deformação de Green (a retração entra nas três
    /// componentes normais).
    /// </summary>
    /// <param name="stepsPerStage">Passos de carga em que o incremento de cada etapa é aplicado.</param>
    /// <param name="newNodesFollow">
    /// Um nó livre (sem apoio nem restrição) que ainda não tem elemento entra acompanhando a estrutura: quando entra
    /// uma barra que liga um nó já ativo a ele, ele é levado com o deslocamento e o giro do nó ativo, como na
    /// montagem em balanço sucessivo (a barra nova sai na tangente da deformada). Falso = fica na posição inicial.
    /// </param>
    public static IReadOnlyList<LargeDisplacementStep> RunStaged(
        StructuralModel model,
        IReadOnlyList<ConstructionStage> stages,
        int stepsPerStage = 4,
        double tolerance = 1e-9,
        int maxIterations = 50,
        IReadOnlyList<CableElement>? cables = null,
        IReadOnlyDictionary<Member, FiberSection>? fibers = null,
        IReadOnlyDictionary<SolidElement, SolidPlasticMaterial>? solidMaterials = null,
        int fiberDivisions = 4,
        IReadOnlyDictionary<Member, TimeProperties>? creep = null,
        double aging = 0.8,
        double? finalTime = null,
        int memberDivisions = 1,
        bool newNodesFollow = true,
        int creepIntervals = 1,
        IReadOnlyDictionary<ShellElement, TimeProperties>? shellCreep = null,
        IReadOnlyDictionary<SolidElement, TimeProperties>? solidCreep = null,
        IReadOnlyDictionary<ShellElement, LayeredSection>? layeredSections = null)
    {
        using var scope = AnalysisScope.Enter("construção em etapas com grandes deslocamentos");
        return RunStagedCore(model, stages, stepsPerStage, tolerance, maxIterations, cables, fibers, solidMaterials, fiberDivisions, creep, aging, finalTime, memberDivisions, newNodesFollow, creepIntervals, shellCreep, solidCreep, layeredSections);
    }

    /// <summary>
    /// A mesma análise, com cancelamento e progresso: <paramref name="cancellationToken"/> é conferido entre passos e
    /// iterações (interrompe com <see cref="OperationCanceledException"/>) e <paramref name="progress"/> recebe o
    /// andamento (<see cref="AnalysisProgress"/>). O resultado é o mesmo da outra sobrecarga.
    /// </summary>
    public static IReadOnlyList<LargeDisplacementStep> RunStaged(
        StructuralModel model,
        IReadOnlyList<ConstructionStage> stages,
        CancellationToken cancellationToken,
        IProgress<AnalysisProgress>? progress = null,
        int stepsPerStage = 4,
        double tolerance = 1e-9,
        int maxIterations = 50,
        IReadOnlyList<CableElement>? cables = null,
        IReadOnlyDictionary<Member, FiberSection>? fibers = null,
        IReadOnlyDictionary<SolidElement, SolidPlasticMaterial>? solidMaterials = null,
        int fiberDivisions = 4,
        IReadOnlyDictionary<Member, TimeProperties>? creep = null,
        double aging = 0.8,
        double? finalTime = null,
        int memberDivisions = 1,
        bool newNodesFollow = true,
        int creepIntervals = 1,
        IReadOnlyDictionary<ShellElement, TimeProperties>? shellCreep = null,
        IReadOnlyDictionary<SolidElement, TimeProperties>? solidCreep = null,
        IReadOnlyDictionary<ShellElement, LayeredSection>? layeredSections = null)
    {
        using var scope = AnalysisScope.Enter("construção em etapas com grandes deslocamentos", cancellationToken, progress);
        return RunStagedCore(model, stages, stepsPerStage, tolerance, maxIterations, cables, fibers, solidMaterials, fiberDivisions, creep, aging, finalTime, memberDivisions, newNodesFollow, creepIntervals, shellCreep, solidCreep, layeredSections);
    }

    /// <summary>Corpo da análise (o contexto de cancelamento e progresso já está aberto).</summary>
    private static IReadOnlyList<LargeDisplacementStep> RunStagedCore(
        StructuralModel model, IReadOnlyList<ConstructionStage> stages, int stepsPerStage = 4, double tolerance = 1e-9,
        int maxIterations = 50, IReadOnlyList<CableElement>? cables = null, IReadOnlyDictionary<Member, FiberSection>? fibers = null,
        IReadOnlyDictionary<SolidElement, SolidPlasticMaterial>? solidMaterials = null, int fiberDivisions = 4,
        IReadOnlyDictionary<Member, TimeProperties>? creep = null, double aging = 0.8, double? finalTime = null,
        int memberDivisions = 1, bool newNodesFollow = true, int creepIntervals = 1,
        IReadOnlyDictionary<ShellElement, TimeProperties>? shellCreep = null,
        IReadOnlyDictionary<SolidElement, TimeProperties>? solidCreep = null,
        IReadOnlyDictionary<ShellElement, LayeredSection>? layeredSections = null)
    {
        TimeProperties.CheckAging(aging);
        var problem = new Problem(model, new LoadCase("etapas"), cables, fibers, solidMaterials, fiberDivisions, memberDivisions, layeredSections)
        {
            LoadFactor = 1,
            NewNodesFollow = newNodesFollow,
            ShellCreep = shellCreep?.ToDictionary(kv => kv.Key.Id, kv => kv.Value),
            SolidCreep = solidCreep?.ToDictionary(kv => kv.Key.Id, kv => kv.Value),
        };
        var inactive = model.Members.Select(m => m.Id).ToHashSet();
        foreach (var id in inactive)
        {
            problem.SetActive(id, false);
        }

        var shellsOut = stages.SelectMany(st => st.AddShells).Select(sh => sh.Id).ToHashSet();
        var solidsOut = stages.SelectMany(st => st.AddSolids).Select(so => so.Id).ToHashSet();
        foreach (var id in shellsOut)
        {
            problem.SetShellActive(id, false);
        }

        foreach (var id in solidsOut)
        {
            problem.SetSolidActive(id, false);
        }

        var creepById = creep?.ToDictionary(kv => kv.Key.Id, kv => kv.Value)
            ?? (shellCreep is null && solidCreep is null ? null : new Dictionary<int, TimeProperties>());
        if (creepById is not null && (Enumerable.Range(1, stages.Count - 1).Any(i => stages[i].Time < stages[i - 1].Time)
            || (finalTime is { } last && stages.Count > 0 && last < stages[^1].Time)))
        {
            throw new ArgumentException("Os instantes das etapas não podem decrescer e o instante final não pode ser anterior à última etapa.");
        }

        // Leva um fator de 0 a 1 em passos, dividindo ao meio o passo que não converge.
        (double[] Inner, int Iterations) Advance(Action<double, double> ramp, string where)
        {
            var iterations = 0;
            double[] inner = Array.Empty<double>();
            var fraction = 0.0;
            var increment = 1.0 / stepsPerStage;
            var cuts = 0;
            while (fraction < 1 - 1e-12)
            {
                AnalysisScope.Check();
                var target = Math.Min(1.0, fraction + increment);
                var saved = problem.Save();
                ramp(target, fraction);
                var outcome = Equilibrate(problem, 1.0, tolerance, maxIterations, out inner, out iterations);
                if (outcome == Outcome.Converged)
                {
                    problem.Commit();
                    fraction = target;
                    increment = Math.Min(1.0 / stepsPerStage, 1.5 * increment);
                    continue;
                }

                if (++cuts > 40 || increment < 1e-4 / stepsPerStage)
                {
                    if (outcome == Outcome.BelowRoundoff)
                    {
                        throw BelowRoundoffError(tolerance);
                    }

                    throw new InvalidOperationException(outcome == Outcome.Singular
                        ? $"A rigidez tangente ficou singular {where}: a estrutura é um mecanismo ou chegou a um ponto limite."
                        : outcome == Outcome.Inverted
                            ? $"A construção em etapas com grandes deslocamentos parou {where}.{InversionMessage(problem)}"
                            : $"A construção em etapas com grandes deslocamentos não convergiu {where}. Aumente o número de passos por etapa.").With(outcome == Outcome.Singular ? "ETAPAS_GRANDES_SINGULAR" : outcome == Outcome.Inverted ? "ETAPAS_GRANDES_SOLIDO_INVERTIDO" : "ETAPAS_GRANDES_NAO_CONVERGIU", InversionParts(outcome == Outcome.Inverted ? problem : null, ("onde", where)));
                }

                problem.Restore(saved);
                ramp(fraction, fraction);
                increment /= 2;
            }

            return (inner, iterations);
        }

        var results = new List<LargeDisplacementStep>();
        var stageNumber = 0;
        foreach (var stage in stages)
        {
            AnalysisScope.Step(stageNumber++, stages.Count);
            foreach (var m in stage.Remove)
            {
                if (!inactive.Add(m.Id))
                {
                    throw new ArgumentException($"A etapa \"{stage.Name}\" remove a barra {m.Id}, que não está na estrutura.");
                }

                problem.SetActive(m.Id, false);
            }

            foreach (var sh in stage.RemoveShells)
            {
                if (!shellsOut.Add(sh.Id))
                {
                    throw new ArgumentException($"A etapa \"{stage.Name}\" remove a casca {sh.Id}, que não está na estrutura.");
                }

                problem.SetShellActive(sh.Id, false);
            }

            foreach (var so in stage.RemoveSolids)
            {
                if (!solidsOut.Add(so.Id))
                {
                    throw new ArgumentException($"A etapa \"{stage.Name}\" remove o sólido {so.Id}, que não está na estrutura.");
                }

                problem.SetSolidActive(so.Id, false);
            }

            foreach (var m in stage.Add)
            {
                inactive.Remove(m.Id);
                problem.SetActive(m.Id, true);
            }

            foreach (var sh in stage.AddShells)
            {
                shellsOut.Remove(sh.Id);
                problem.SetShellActive(sh.Id, true);
            }

            foreach (var so in stage.AddSolids)
            {
                solidsOut.Remove(so.Id);
                problem.SetSolidActive(so.Id, true);
            }

            var actions = problem.BeginStage(model, stage.Loads, inactive);
            var (inner, iterations) = Advance(
                (fraction, previous) => problem.RampStage(actions, fraction, previous), $"na etapa \"{stage.Name}\"");
            results.Add(problem.Collect(inner, 1.0, iterations));
            if (creepById is null)
            {
                continue;
            }

            // Fluência: o tempo corre até a etapa seguinte (ou até o instante final), com as cargas mantidas.
            var index = stages.ToList().IndexOf(stage);
            var from = stage.Time;
            var to = index + 1 < stages.Count ? stages[index + 1].Time : finalTime ?? from;
            problem.RecordCreepLoading(creepById!, from);
            if (to > from)
            {
                // Barras de fibras usam preditor explícito e corretor: o intervalo é dividido, com passos menores no começo
                // (a fluência é mais rápida logo depois do carregamento); as outras barras passam a usar χ = 0,5.
                var parts = Math.Max(creepIntervals, problem.HasFiberCreep(creepById!) ? 6 : 1);
                for (var part = 1; part <= parts; part++)
                {
                    double ta = from + (to - from) * Math.Pow((double)(part - 1) / parts, 2);
                    double tb = from + (to - from) * Math.Pow((double)part / parts, 2);
                    problem.BeginCreepInterval(creepById!, ta, tb, parts > 1 ? 0.5 : aging);
                    (inner, iterations) = Advance((fraction, _) => problem.RampCreep(fraction), $"no intervalo de fluência depois da etapa \"{stage.Name}\"");
                    problem.EndCreepInterval(ta, tb);
                    if (problem.BeginCreepCorrection(creepById!, ta, tb))
                    {
                        (inner, iterations) = Advance((fraction, _) => problem.RampCreep(fraction), $"no corretor da fluência depois da etapa \"{stage.Name}\"");
                        problem.EndCreepCorrection(ta, tb);
                    }
                }

                results.Add(problem.Collect(inner, 1.0, iterations));
            }
        }

        return results;
    }

    /// <summary>
    /// Grandes deslocamentos com controle por comprimento de arco: o fator de carga é uma incógnita a mais e cada
    /// passo avança um comprimento fixo no espaço dos deslocamentos, o que permite passar de pontos limite (carga
    /// máxima, salto dinâmico) e seguir o trecho descendente da curva carga–deslocamento. Método cilíndrico de
    /// Crisfield ("A fast incremental/iterative solution procedure that handles snap-through", Computers and
    /// Structures, 1981; Non-linear Finite Element Analysis of Solids and Structures, vol. 1, cap. 9), com a raiz
    /// escolhida pelo menor ângulo com o incremento anterior e o comprimento do arco ajustado pelo número de
    /// iterações. Só cargas nos nós (sem deslocamentos impostos).
    /// </summary>
    public static IReadOnlyList<LargeDisplacementStep> RunArcLength(
        StructuralModel model,
        LoadCase loadCase,
        ArcLengthOptions? options = null,
        IReadOnlyList<CableElement>? cables = null,
        IReadOnlyDictionary<Member, FiberSection>? fibers = null,
        IReadOnlyDictionary<SolidElement, SolidPlasticMaterial>? solidMaterials = null,
        int fiberDivisions = 4,
        int memberDivisions = 1,
        IReadOnlyDictionary<ShellElement, LayeredSection>? layeredSections = null)
    {
        using var scope = AnalysisScope.Enter("comprimento de arco");
        return RunArcLengthCore(model, loadCase, options, cables, fibers, solidMaterials, fiberDivisions, memberDivisions, layeredSections);
    }

    /// <summary>
    /// A mesma análise, com cancelamento e progresso: <paramref name="cancellationToken"/> é conferido entre passos e
    /// iterações (interrompe com <see cref="OperationCanceledException"/>) e <paramref name="progress"/> recebe o
    /// andamento (<see cref="AnalysisProgress"/>). O resultado é o mesmo da outra sobrecarga.
    /// </summary>
    public static IReadOnlyList<LargeDisplacementStep> RunArcLength(
        StructuralModel model,
        LoadCase loadCase,
        CancellationToken cancellationToken,
        IProgress<AnalysisProgress>? progress = null,
        ArcLengthOptions? options = null,
        IReadOnlyList<CableElement>? cables = null,
        IReadOnlyDictionary<Member, FiberSection>? fibers = null,
        IReadOnlyDictionary<SolidElement, SolidPlasticMaterial>? solidMaterials = null,
        int fiberDivisions = 4,
        int memberDivisions = 1,
        IReadOnlyDictionary<ShellElement, LayeredSection>? layeredSections = null)
    {
        using var scope = AnalysisScope.Enter("comprimento de arco", cancellationToken, progress);
        return RunArcLengthCore(model, loadCase, options, cables, fibers, solidMaterials, fiberDivisions, memberDivisions, layeredSections);
    }

    /// <summary>Corpo da análise (o contexto de cancelamento e progresso já está aberto).</summary>
    private static IReadOnlyList<LargeDisplacementStep> RunArcLengthCore(
        StructuralModel model, LoadCase loadCase, ArcLengthOptions? options = null, IReadOnlyList<CableElement>? cables = null,
        IReadOnlyDictionary<Member, FiberSection>? fibers = null,
        IReadOnlyDictionary<SolidElement, SolidPlasticMaterial>? solidMaterials = null, int fiberDivisions = 4, int memberDivisions = 1,
        IReadOnlyDictionary<ShellElement, LayeredSection>? layeredSections = null)
    {
        options ??= new ArcLengthOptions();
        // Temperatura, alongamento imposto e deslocamento imposto crescem com o fator de carga, como as forças: a
        // direção de carga do método passa a ser q − ∂f/∂λ, refeita a cada montagem.
        var problem = new Problem(model, loadCase, cables, fibers, solidMaterials, fiberDivisions, memberDivisions, layeredSections) { LoadFactor = 0 };

        var results = new List<LargeDisplacementStep>();
        var lambda = 0.0;
        double[]? previous = null;
        var arc = 0.0;
        var cuts = 0;
        for (var step = 1; step <= options.MaxSteps; step++)
        {
            AnalysisScope.Step(step - 1, options.MaxSteps, lambda);
            var saved = problem.Save();
            var startLambda = lambda;

            // Previsão tangente.
            problem.Assemble(out var k, out _);
            double[] tangent;
            try
            {
                // Com corpo rígido ou diafragma a carga reduzida depende da posição: é refeita a cada montagem.
                tangent = problem.Solve(k, problem.ReferenceLoad(k));
            }
            catch (InvalidOperationException)
            {
                throw new InvalidOperationException($"A rigidez tangente ficou singular no passo {step} da análise por comprimento de arco.").With("ARCO_SINGULAR", ("passo", step));
            }

            var tangentNorm = Math.Sqrt(Dot(tangent, tangent));
            if (tangentNorm == 0)
            {
                throw new ArgumentException("O caso de carga não move nenhum grau de liberdade livre.", nameof(loadCase));
            }

            if (step == 1 && arc == 0)
            {
                arc = options.InitialLoadFactor * tangentNorm;
            }

            var sign = previous is null ? Math.Sign(options.InitialLoadFactor) : Math.Sign(Dot(previous, tangent));
            if (sign == 0)
            {
                sign = 1;
            }

            var deltaLambda = sign * arc / tangentNorm;
            var total = tangent.Select(x => deltaLambda * x).ToArray();
            problem.Apply(total);
            lambda += deltaLambda;
            problem.SetFactor(lambda, startLambda);

            var converged = false;
            var iterations = 0;
            double[] inner = Array.Empty<double>();
            for (var iteration = 1; iteration <= options.MaxIterations; iteration++)
            {
                AnalysisScope.Check();
                iterations = iteration;
                problem.ExactTangent = iteration > 12;
                problem.Assemble(out k, out inner);
                if (problem.Inversion is not null)
                {
                    break;
                }

                var residual = problem.Residual(lambda, inner, out var norm, out var scale);
                if (norm <= Math.Max(options.Tolerance * scale, 1e-12 * problem.Roundoff))
                {
                    converged = true;
                    break;
                }

                double[] byResidual, byLoad;
                try
                {
                    byResidual = problem.Solve(k, residual);
                    byLoad = problem.Solve(k, problem.ReferenceLoad(k));
                }
                catch (InvalidOperationException)
                {
                    break;
                }

                // Restrição cilíndrica: |Δu + δu_r + δλ·δu_t| = arco.
                var trial = total.Zip(byResidual, (x, y) => x + y).ToArray();
                var a = Dot(byLoad, byLoad);
                var b = 2 * Dot(trial, byLoad);
                var c = Dot(trial, trial) - arc * arc;
                var discriminant = b * b - 4 * a * c;
                if (discriminant < 0)
                {
                    break;
                }

                var root = Math.Sqrt(discriminant);
                var first = (-b + root) / (2 * a);
                var second = (-b - root) / (2 * a);
                double Angle(double x) => Dot(total, trial) + x * Dot(total, byLoad);
                var change = Angle(first) >= Angle(second) ? first : second;
                var increment = new double[trial.Length];
                for (var i = 0; i < increment.Length; i++)
                {
                    increment[i] = byResidual[i] + change * byLoad[i];
                    total[i] += increment[i];
                }

                problem.Apply(increment);
                problem.SetFactor(lambda + change, lambda);
                lambda += change;
            }

            if (!converged)
            {
                // Passo recusado: volta ao estado anterior e tenta com metade do arco.
                problem.Restore(saved);
                lambda = startLambda;
                problem.LoadFactor = lambda;
                arc /= 2;
                step--;
                if (++cuts > 30)
                {
                    throw new InvalidOperationException("A análise por comprimento de arco não convergiu mesmo reduzindo o passo." + InversionMessage(problem)).With(problem.LastInversion is null ? "ARCO_NAO_CONVERGIU" : "ARCO_SOLIDO_INVERTIDO", InversionParts(problem));
                }

                continue;
            }

            cuts = 0;
            problem.Commit();
            previous = total;
            results.Add(problem.Collect(inner, lambda, iterations));
            if (options.Stop?.Invoke(results[^1]) == true || Math.Abs(lambda) >= options.MaxLoadFactor)
            {
                break;
            }

            arc *= Math.Clamp(Math.Sqrt((double)options.DesiredIterations / Math.Max(1, iterations - 1)), 0.5, options.MaxGrowth);
        }

        return results;
    }

    private static double Dot(double[] a, double[] b)
    {
        var sum = 0.0;
        for (var i = 0; i < a.Length; i++)
        {
            sum += a[i] * b[i];
        }

        return sum;
    }

    /// <summary>Estado e montagem do problema não linear, comuns ao controle de carga e ao comprimento de arco.</summary>
    private sealed class Problem
    {
        private readonly StructuralModel _model;
        private readonly bool _plane;
        private readonly List<Node> _nodes;
        private readonly Dictionary<int, int> _index;
        private readonly int _n;
        private readonly bool[] _restrained;
        private readonly bool[] _supported;
        private readonly double[] _springs;
        private readonly double[] _external;
        private readonly double[] _imposed;
        private readonly int[] _free;
        private readonly List<Element> _elements;
        private readonly Dictionary<int, Member> _parents;
        private readonly int _modelNodes;
        private double[] _pendingRelease = Array.Empty<double>();

        // Momentos de engastamento das cargas no vão dos trechos de barras divididas: os do caso (multiplicados pelo
        // fator de carga) e, na construção em etapas, os acumulados mais a fração da etapa.
        private readonly Dictionary<Element, (double Start, double End)> _spanReference = new();
        private Dictionary<Element, (double Start, double End)> _spanBefore = new();
        private Dictionary<Element, (double Start, double End)> _spanStage = new();
        private double _spanFraction;
        private bool _staged;
        private readonly List<LargeDisplacementShell> _shells;
        private const int DenseLimit = 600;
        private int[] _position = Array.Empty<int>();
        private double[][,] _rotations;
        private double[] _u;
        private double _forceScale;
        private double _holdStiffness;
        private readonly List<(int Offset, double[,] Axes, bool[] Fixes, double[] Springs)> _inclined = new();
        private readonly List<(int Master, int Slave, double[] R0)> _rigid = new();
        private readonly List<(int Master, int Slave, double[] R0)> _diaphragm = new();
        private readonly List<(int Master, int Slave)> _equal = new();
        private readonly int[] _unknown;
        private readonly int _unknowns;
        private List<(int Q, double C)>[] _t = Array.Empty<List<(int, double)>>();
        private readonly List<(SolidMatrices Matrices, int[] Map, int Id)> _solids = new();
        private readonly List<SolidElement> _solidElements = new();
        private readonly List<bool> _solidActive = new();
        private readonly List<double[]?> _solidBirth = new();
        private readonly List<SolidPlasticMaterial?> _solidLaw = new();
        private readonly List<double[][]> _solidCommitted = new();
        private readonly List<double[][]> _solidTrial = new();
        private readonly Dictionary<int, SolidStress> _solidStress = new();
        private readonly List<(int[] Nodes, double[][] Initial, double[] Pressure)> _followers = new();
        private double[] _follower;
        private double _lambda = 1.0;
        private double[] _unbalanced = Array.Empty<double>();

        /// <summary>
        /// Parcela geométrica das restrições rígidas: a força g que o nó dependente passa ao mestre dá o momento
        /// r × g, e r gira com o mestre, de modo que −∂(r × g)/∂θ = (g·r)·I − r·gᵀ entra na rigidez das rotações do
        /// mestre. Sem ela o equilíbrio convergido é o mesmo, mas o Newton perde a convergência quadrática.
        /// </summary>
        private void ConstraintGeometric(Action<int, int, double> add)
        {
            if (_unbalanced.Length != _n)
            {
                return;
            }

            void Body(int master, int slave, double[] r0, int[] components, int[] rotations)
            {
                int m = Dof * master, a = Dof * slave;
                var r = new double[3];
                var g = new double[3];
                foreach (var c in components)
                {
                    if (!_restrained[a + c])
                    {
                        r[c] = r0[c] + _u[a + c] - _u[m + c];
                        g[c] = _unbalanced[a + c];
                    }
                }

                var dot = r[0] * g[0] + r[1] * g[1] + r[2] * g[2];
                foreach (var i in rotations)
                {
                    foreach (var j in rotations)
                    {
                        int qi = _unknown[m + 3 + i], qj = _unknown[m + 3 + j];
                        if (qi >= 0 && qj >= 0)
                        {
                            add(qi, qj, (i == j ? dot : 0.0) - r[i] * g[j]);
                        }
                    }
                }
            }

            foreach (var (master, slave, r0) in _rigid)
            {
                Body(master, slave, r0, new[] { 0, 1, 2 }, new[] { 0, 1, 2 });
            }

            foreach (var (master, slave, r0) in _diaphragm)
            {
                Body(master, slave, r0, new[] { 0, 1 }, new[] { 2 });
            }
        }

        public Problem(
            StructuralModel model, LoadCase loadCase, IReadOnlyList<CableElement>? cables = null,
            IReadOnlyDictionary<Member, FiberSection>? fibers = null,
            IReadOnlyDictionary<SolidElement, SolidPlasticMaterial>? solidMaterials = null, int fiberDivisions = 1, int memberDivisions = 1,
            IReadOnlyDictionary<ShellElement, LayeredSection>? layeredSections = null)
        {
            var fiberOf = (fibers ?? new Dictionary<Member, FiberSection>()).ToDictionary(f => f.Key.Id, f => f.Value);
            foreach (var f in fibers ?? new Dictionary<Member, FiberSection>())
            {
                if (f.Key.Behavior != MemberBehavior.Frame || cables?.Any(c => c.Member.Id == f.Key.Id) == true)
                {
                    throw new ArgumentException($"Barra {f.Key.Id}: a seção de fibras vale para barras de pórtico.", nameof(fibers));
                }
            }

            var cableOf = (cables ?? Array.Empty<CableElement>()).ToDictionary(c => c.Member.Id);
            foreach (var c in cableOf.Values)
            {
                if (c.Member.Behavior != MemberBehavior.Truss || c.UnstressedLength <= 0 || c.WeightPerLength <= 0)
                {
                    throw new ArgumentException($"Cabo na barra {c.Member.Id}: a barra precisa ser de treliça, com comprimento indeformado e peso por comprimento positivos.");
                }
            }

            var issues = model.Validate().Concat(Core.Validation.ModelValidator.ValidateLoadCase(model, loadCase))
                .Where(i => i.Severity == Core.Validation.IssueSeverity.Error).ToList();
            if (issues.Count > 0)
            {
                throw new InvalidModelException(issues);
            }

            CheckScope(model, loadCase);
            _model = model;
            _plane = model.Space == ModelSpace.PlaneXZ;
            _nodes = model.Nodes.OrderBy(n => n.Id).ToList();
            _modelNodes = _nodes.Count;

            // Barras divididas em trechos iguais (as de fibras por fiberDivisions, as outras de pórtico por
            // memberDivisions), com nós internos que só existem na análise: a plasticidade se espalha ao longo da
            // barra, a carga no vão entra nos nós internos, a base elástica fica distribuída e os esforços saem ao
            // longo da barra.
            if (model.PileGroups.Count > 0)
            {
                throw new NotSupportedException("A análise de grandes deslocamentos não aceita estacas em grupo.");
            }

            var pieces = new List<(Member Piece, double Share, int[] Inner)>();
            var nextId = _nodes.Count == 0 ? 1 : _nodes[^1].Id + 1;
            var innerNodes = new HashSet<int>();
            foreach (var m in model.Members)
            {
                if (m.SectionStations is { Count: > 0 })
                {
                    // shortcut: a divisão em trechos usa só as seções das duas extremidades; para aceitar seções
                    // intermediárias, SectionAt precisa interpolar por trecho.
                    throw new NotSupportedException(
                        $"Barra {m.Id}: a análise de grandes deslocamentos aceita seção variável só entre as duas extremidades. Divida a barra nas seções intermediárias.");
                }

                var divisions = m.Behavior != MemberBehavior.Frame || cableOf.ContainsKey(m.Id)
                    ? 1
                    : Math.Max(1, fiberOf.ContainsKey(m.Id) ? fiberDivisions : memberDivisions);
                if (divisions == 1)
                {
                    pieces.Add((m, 1.0, Array.Empty<int>()));
                    continue;
                }

                if ((!m.IsPrismatic && fiberOf.ContainsKey(m.Id)) || m.AxialLimit != AxialLimit.None)
                {
                    throw new NotSupportedException(
                        $"Barra {m.Id}: a divisão da barra pela análise vale para barras sem limite de esforço normal (as de fibras, prismáticas).");
                }

                var from = m.StartPoint;
                var to = m.EndPoint;
                var chain = new List<Node> { m.Start };
                for (var i = 1; i < divisions; i++)
                {
                    var f = (double)i / divisions;
                    var node = new Node(nextId++, from.X + f * (to.X - from.X), from.Y + f * (to.Y - from.Y), from.Z + f * (to.Z - from.Z));
                    _nodes.Add(node);
                    innerNodes.Add(node.Id);
                    chain.Add(node);
                }

                chain.Add(m.End);
                var inner = chain.Skip(1).Take(divisions - 1).Select(n => n.Id).ToArray();
                for (var i = 0; i < divisions; i++)
                {
                    pieces.Add((
                        new Member(m.Id, chain[i], chain[i + 1], SectionAt(m, (double)i / divisions), m.Material, m.Behavior)
                        {
                            // Seção variável: cada trecho vai da seção interpolada no seu início à do seu fim, com a
                            // mesma lei de inércia (a raiz de ordem n de I, linear na barra, é linear em cada trecho).
                            SectionAtEnd = m.SectionAtEnd is null ? null : SectionAt(m, (double)(i + 1) / divisions),
                            InertiaVariation = m.InertiaVariation,
                            RollAngle = m.RollAngle,
                            Modifiers = m.Modifiers,
                            Foundation = m.Foundation,
                            ConnectionAtStart = i == 0 ? m.ConnectionAtStart : EndConnection.Rigid,
                            ConnectionAtEnd = i == divisions - 1 ? m.ConnectionAtEnd : EndConnection.Rigid,
                            OffsetAtStart = i == 0 ? m.OffsetAtStart : Vector3.Zero,
                            OffsetAtEnd = i == divisions - 1 ? m.OffsetAtEnd : Vector3.Zero,
                        },
                        1.0 / divisions,
                        inner));
                }
            }

            _index = _nodes.Select((n, i) => (n.Id, i)).ToDictionary(x => x.Id, x => x.i);
            _n = Dof * _nodes.Count;
            _restrained = new bool[_n];
            _springs = new double[_n];
            var hasFrame = new HashSet<int>();
            foreach (var m in model.Members.Where(m => m.Behavior == MemberBehavior.Frame))
            {
                hasFrame.Add(m.Start.Id);
                hasFrame.Add(m.End.Id);
            }

            foreach (var shellNode in model.Shells.SelectMany(sh => sh.Nodes))
            {
                hasFrame.Add(shellNode.Id);
            }

            hasFrame.UnionWith(innerNodes);

            // O mestre de um corpo rígido precisa das rotações livres: a rigidez vem dos nós ligados a ele.
            foreach (var body in model.RigidBodies)
            {
                hasFrame.Add(body.Nodes[0].Id);
            }

            foreach (var node in _nodes)
            {
                var a = Dof * _index[node.Id];
                if (_plane)
                {
                    _restrained[a + 1] = _restrained[a + 3] = _restrained[a + 5] = true;
                }

                if (!hasFrame.Contains(node.Id))
                {
                    _restrained[a + 3] = _restrained[a + 4] = _restrained[a + 5] = true;
                }
            }

            if (!_plane)
            {
                foreach (var d in model.Diaphragms)
                {
                    _restrained[Dof * _index[d.Nodes[0].Id] + 5] = false;
                }
            }

            _supported = new bool[_n];
            foreach (var s in model.Supports)
            {
                var a = Dof * _index[s.Node.Id];
                if (s.Axes is not null)
                {
                    // Apoio inclinado: os graus de liberdade do nó ficam livres nos eixos globais e a restrição
                    // entra pela transformação para os eixos do apoio.
                    _inclined.Add((a, s.Axes, s.Fixes.ToArray(), s.Springs.ToArray()));
                    continue;
                }

                for (var c = 0; c < Dof; c++)
                {
                    if (s.Fixes[c])
                    {
                        _restrained[a + c] = _supported[a + c] = true;
                    }
                    else
                    {
                        _springs[a + c] = s.Springs[c];
                    }
                }
            }


            _imposed = new double[_n];
            foreach (var sd in loadCase.SupportDisplacements)
            {
                var a = Dof * _index[sd.Node.Id];
                for (var c = 0; c < Dof; c++)
                {
                    if (sd.Values[c] != 0 && _inclined.Any(n => n.Offset == a))
                    {
                        throw new NotSupportedException(
                            $"Deslocamento imposto no nó {sd.Node.Id}: a análise de grandes deslocamentos não aceita recalque em apoio inclinado.");
                    }

                    if (sd.Values[c] != 0 && !_supported[a + c])
                    {
                        throw new NotSupportedException(
                            $"Deslocamento imposto no nó {sd.Node.Id} num grau de liberdade sem apoio fixo: na análise de grandes deslocamentos ele precisa de apoio fixo.");
                    }

                    _imposed[a + c] += sd.Values[c];
                }
            }

            _free = Enumerable.Range(0, _n).Where(d => !_restrained[d]).ToArray();
            _position = Enumerable.Repeat(-1, _n).ToArray();
            for (var i = 0; i < _free.Length; i++)
            {
                _position[_free[i]] = i;
            }

            // Variação uniforme de temperatura e alongamento imposto mudam o comprimento natural da barra; o gradiente
            // de temperatura na seção dá a curvatura natural α·ΔT' em cada plano de flexão.
            var (natural, curvature) = NaturalDeformations(loadCase);

            _elements = pieces
                .Select(x =>
                {
                    var m = x.Piece;
                    return new Element(m, Dof * _index[m.Start.Id], Dof * _index[m.End.Id], _index[m.Start.Id], _index[m.End.Id], _plane)
                    {
                        Cable = cableOf.GetValueOrDefault(m.Id),
                        Fibers = fiberOf.TryGetValue(m.Id, out var fiberSection) ? new FiberLaw(fiberSection, m) : null,
                        Share = x.Share,
                        InnerNodes = x.Inner.Select(id => _index[id]).ToArray(),
                        NaturalElongation = x.Share * natural.GetValueOrDefault(m.Id),
                        NaturalCurvatureY = curvature.GetValueOrDefault(m.Id).Y,
                        NaturalCurvatureZ = curvature.GetValueOrDefault(m.Id).Z,
                    };
                })
                .ToList();
            _parents = model.Members.ToDictionary(m => m.Id);

            // Restrições entre nós.
            double[] Arm(Node master, Node node) => new[] { node.X - master.X, node.Y - master.Y, node.Z - master.Z };
            foreach (var body in model.RigidBodies)
            {
                foreach (var node in body.Nodes.Skip(1))
                {
                    _rigid.Add((_index[body.Nodes[0].Id], _index[node.Id], Arm(body.Nodes[0], node)));
                }
            }

            foreach (var d in model.Diaphragms)
            {
                foreach (var node in d.Nodes.Skip(1))
                {
                    _diaphragm.Add((_index[d.Nodes[0].Id], _index[node.Id], Arm(d.Nodes[0], node)));
                }
            }

            foreach (var equal in model.EqualConstraints)
            {
                foreach (var node in equal.Nodes.Skip(1))
                {
                    for (var c = 0; c < Dof; c++)
                    {
                        if (equal.Dofs[c])
                        {
                            _equal.Add((Dof * _index[equal.Nodes[0].Id] + c, Dof * _index[node.Id] + c));
                        }
                    }
                }
            }

            // Incógnitas: graus de liberdade livres que não dependem de outro nó; no apoio inclinado, as
            // componentes livres nos eixos do apoio.
            var dependent = new HashSet<int>();
            foreach (var (_, slave, _) in _rigid)
            {
                for (var c = 0; c < Dof; c++)
                {
                    dependent.Add(Dof * slave + c);
                }
            }

            foreach (var (_, slave, _) in _diaphragm)
            {
                dependent.Add(Dof * slave);
                dependent.Add(Dof * slave + 1);
                dependent.Add(Dof * slave + 5);
            }

            foreach (var (_, slave) in _equal)
            {
                dependent.Add(slave);
            }

            if (_inclined.Any(n => Enumerable.Range(n.Offset, Dof).Any(dependent.Contains)))
            {
                throw new NotSupportedException("Na análise de grandes deslocamentos, um nó com apoio inclinado não pode depender de outro nó por diafragma, igualdade ou corpo rígido.");
            }

            _unknown = Enumerable.Repeat(-1, _n).ToArray();
            var inclinedOffsets = _inclined.Select(n => n.Offset).ToHashSet();
            var count = 0;
            for (var d = 0; d < _n; d++)
            {
                if (_restrained[d] || dependent.Contains(d))
                {
                    continue;
                }

                var offset = d - d % Dof;
                if (inclinedOffsets.Contains(offset))
                {
                    // A incógnita d do nó inclinado é a componente d dos eixos do apoio.
                    if (_inclined.First(n => n.Offset == offset).Fixes[d % Dof])
                    {
                        continue;
                    }
                }

                _unknown[d] = count++;
            }

            _unknowns = count;
            _shells = model.Shells.Select(sh => new LargeDisplacementShell(sh, _index, layeredSections?.GetValueOrDefault(sh))).ToList();
            foreach (var solid in model.Solids)
            {
                var map = solid.Nodes.SelectMany(n => Enumerable.Range(Dof * _index[n.Id], 3)).ToArray();
                _solids.Add((new SolidMatrices(solid), map, solid.Id));
                _solidElements.Add(solid);
                _solidActive.Add(true);
                _solidBirth.Add(null);
                var law = solidMaterials?.GetValueOrDefault(solid);
                law?.Check();
                law = law?.ForElement(solid);
                var points = law is null ? 0 : _solids[^1].Matrices.PointCount;
                _solidLaw.Add(law);
                _solidCommitted.Add(Enumerable.Range(0, points).Select(_ => new double[law!.StateSize]).ToArray());
                _solidTrial.Add(Enumerable.Range(0, points).Select(_ => new double[law!.StateSize]).ToArray());
            }

            _external = EquivalentNodalLoads(model, loadCase, null, _spanReference);
            AddFollowers(loadCase);

            // Pórtico espacial e cascas: a rotação de cada nó é guardada como matriz (rotações finitas não se somam).
            _rotations = new double[_nodes.Count][,];
            for (var i = 0; i < _nodes.Count; i++)
            {
                _rotations[i] = Rotations.Identity();
            }

            _u = new double[_n];
            _follower = new double[_n];
            FollowerLoad(null);
            _forceScale = Math.Max(_external.Max(Math.Abs), _follower.Max(Math.Abs));
            BuildTransform();
            Roundoff = model.Members.Select(m => m.Material.ElasticModulus * m.Section.Area)
                .Concat(_shells.Select(sh => sh.MembraneRigidity))
                .Concat(model.Solids.Select(so => so.Material.ElasticModulus * Math.Pow(so.Volume, 2.0 / 3)))
                .Max() * (model.Members.Any(m => m.OffsetAtStart != Vector3.Zero || m.OffsetAtEnd != Vector3.Zero) ? 1e-2 : 1e-3);
            // O braço do trecho rígido soma cancelamento na força interna: o piso do resíduo sobe 10 vezes (ponte OpenSees,
            // pórticos espaciais sorteados paravam em 1e-8 kN com forças de alguns kN).
            _holdStiffness = model.Members.Select(m => m.Material.ElasticModulus * m.Section.Area / m.Length)
                .Concat(model.Shells.Select(sh => sh.Material.ElasticModulus * sh.Thickness))
                .Concat(model.Solids.Select(so => so.Material.ElasticModulus * Math.Pow(so.Volume, 1.0 / 3)))
                .Max();
        }

        public double Roundoff { get; }

        /// <summary>Cascas com a tangente completa por diferenças (mais lenta), para quando a rápida não converge.</summary>
        public bool ExactTangent { get; set; }

        /// <summary>Carga de referência nos graus de liberdade livres.</summary>
        public double[] ReferenceLoad() => Reduce(Applied());

        /// <summary>Cargas de direção fixa aplicadas no momento (cópia).</summary>
        public double[] External => (double[])_external.Clone();

        public void SetExternal(double[] values)
        {
            values.CopyTo(_external, 0);
            _forceScale = Math.Max(_forceScale, values.Max(Math.Abs));
        }

        /// <summary>Barra que entra (sem esforço, na posição atual dos nós) ou sai da estrutura.</summary>
        public void SetActive(int memberId, bool active)
        {
            var elements = _elements.Where(e => e.Member.Id == memberId).ToList();
            if (elements.Count == 0)
            {
                throw new ArgumentException($"A barra {memberId} não está no modelo.");
            }

            if (!active)
            {
                foreach (var element in elements.Where(e => e.Active))
                {
                    Release(f => element.Assemble(_u, _rotations, new SparseMatrix(_n), f));
                    element.Active = false;
                }

                return;
            }

            var parent = _parents[memberId];
            if (NewNodesFollow)
            {
                Follow(parent);
            }

            // Os nós internos de uma barra dividida entram alinhados entre as pontas, na posição atual delas.
            var inner = elements[0].InnerNodes;
            int a = Dof * _index[parent.Start.Id], b = Dof * _index[parent.End.Id];
            for (var i = 0; i < inner.Length; i++)
            {
                var f = (i + 1.0) / (inner.Length + 1);
                for (var c = 0; c < 3; c++)
                {
                    _u[Dof * inner[i] + c] = (1 - f) * _u[a + c] + f * _u[b + c];
                }
            }

            foreach (var element in elements)
            {
                element.Activate(_u, _rotations);
            }
        }

        /// <summary>Nós livres sem elemento acompanham a estrutura quando um elemento os liga a ela (construção em etapas).</summary>
        public bool NewNodesFollow { get; init; }

        /// <summary>
        /// Barra que liga um nó já na estrutura a um nó livre que ainda não tem elemento: o nó livre é levado com o
        /// deslocamento e o giro do outro, de modo que a barra entra na tangente da deformada.
        /// </summary>
        private void Follow(Member member)
        {
            var live = LiveNodes();
            var movable = new bool[_nodes.Count];
            for (var i = 0; i < _modelNodes; i++)
            {
                movable[i] = true;
            }

            foreach (var support in _model.Supports)
            {
                movable[_index[support.Node.Id]] = false;
            }

            foreach (var node in _model.RigidBodies.SelectMany(c => c.Nodes).Concat(_model.Diaphragms.SelectMany(c => c.Nodes))
                .Concat(_model.EqualConstraints.SelectMany(c => c.Nodes)))
            {
                movable[_index[node.Id]] = false;
            }

            int s = _index[member.Start.Id], e = _index[member.End.Id];
            foreach (var (from, to) in new[] { (s, e), (e, s) })
            {
                if (!live[from] || live[to] || !movable[to])
                {
                    continue;
                }

                var f = Dof * from;
                var t = Dof * to;
                var origin = _nodes[from];
                var target = _nodes[to];
                double[] arm = { target.X - origin.X, target.Y - origin.Y, target.Z - origin.Z };
                double[] turned;
                if (_plane)
                {
                    // Giro Ry em torno de Y: leva Z para X.
                    double c = Math.Cos(_u[f + 4]), si = Math.Sin(_u[f + 4]);
                    turned = new[] { c * arm[0] + si * arm[2], arm[1], -si * arm[0] + c * arm[2] };
                }
                else
                {
                    var r = _rotations[from];
                    turned = new[]
                    {
                        r[0, 0] * arm[0] + r[0, 1] * arm[1] + r[0, 2] * arm[2],
                        r[1, 0] * arm[0] + r[1, 1] * arm[1] + r[1, 2] * arm[2],
                        r[2, 0] * arm[0] + r[2, 1] * arm[1] + r[2, 2] * arm[2],
                    };
                }

                for (var c = 0; c < 3; c++)
                {
                    if (!_restrained[t + c])
                    {
                        _u[t + c] = _u[f + c] + turned[c] - arm[c];
                    }
                }

                if (member.Behavior == MemberBehavior.Frame)
                {
                    for (var c = 3; c < Dof; c++)
                    {
                        if (!_restrained[t + c])
                        {
                            _u[t + c] = _u[f + c];
                        }
                    }

                    if (!_plane)
                    {
                        _rotations[to] = (double[,])_rotations[from].Clone();
                    }
                }
            }
        }

        /// <summary>
        /// Guarda a força interna de um elemento que sai, para ser retirada aos poucos ao longo da etapa: no início
        /// da etapa uma força externa igual a ela segura a estrutura como estava.
        /// </summary>
        private void Release(Action<double[]> assemble)
        {
            if (_pendingRelease.Length == 0)
            {
                _pendingRelease = new double[_n];
            }

            var force = new double[_n];
            assemble(force);
            for (var d = 0; d < _n; d++)
            {
                _pendingRelease[d] -= force[d];
            }
        }

        private void AddFollowers(LoadCase loadCase)
        {
            // Pressão seguidora nas cascas e nas faces dos sólidos: acompanha a superfície deformada.
            foreach (var pressure in loadCase.ShellPressures.Where(p => p.Follower))
            {
                if (pressure.Direction != ShellLoadDirection.LocalZ)
                {
                    throw new NotSupportedException("A pressão seguidora vale para a direção normal da casca.");
                }

                var initial = pressure.Shell.Nodes.Select(n => new[] { n.X, n.Y, n.Z }).ToArray();
                var values = pressure.NodeValues?.ToArray() ?? Enumerable.Repeat(pressure.Value, initial.Length).ToArray();
                // Sentido +z local: a ordem dos nós pode dar o produto vetorial no sentido contrário.
                var z = pressure.Shell.LocalAxes().Z;
                var sample = PressureForces(initial, Enumerable.Repeat(1.0, initial.Length).ToArray());
                var along = Enumerable.Range(0, initial.Length).Sum(i => sample[3 * i] * z.X + sample[3 * i + 1] * z.Y + sample[3 * i + 2] * z.Z);
                _followers.Add((pressure.Shell.Nodes.Select(n => _index[n.Id]).ToArray(), initial, values.Select(v => along >= 0 ? v : -v).ToArray()));
            }

            foreach (var pressure in loadCase.SolidPressures.Where(p => p.Follower))
            {
                var face = pressure.Solid.Faces[pressure.Face].Select(i => pressure.Solid.Nodes[i]).ToArray();
                var initial = face.Select(n => new[] { n.X, n.Y, n.Z }).ToArray();
                var outward = new SolidMatrices(pressure.Solid).OutwardNormal(pressure.Face);
                var sample = PressureForces(initial, Enumerable.Repeat(1.0, initial.Length).ToArray());
                var along = Enumerable.Range(0, initial.Length).Sum(i => sample[3 * i] * outward[0] + sample[3 * i + 1] * outward[1] + sample[3 * i + 2] * outward[2]);
                // Pressão positiva comprime: força contra a normal de fora.
                _followers.Add((face.Select(n => _index[n.Id]).ToArray(), initial, Enumerable.Repeat(along >= 0 ? -pressure.Value : pressure.Value, initial.Length).ToArray()));
            }
        }

        /// <summary>Casca que entra (sem esforço, na posição atual dos nós) ou sai da estrutura.</summary>
        public void SetShellActive(int shellId, bool active)
        {
            var shell = _shells.FirstOrDefault(sh => sh.Shell.Id == shellId)
                ?? throw new ArgumentException($"A casca {shellId} não está no modelo.");
            if (active)
            {
                shell.Activate(_u, _rotations);
            }
            else if (shell.Active)
            {
                Release(f =>
                {
                    var (force, _, map) = shell.Compute(_u, _rotations, true);
                    for (var i = 0; i < map.Length; i++)
                    {
                        f[map[i]] += force[i];
                    }
                });
                shell.Active = false;
            }
        }

        /// <summary>
        /// Sólido que entra ou sai da estrutura. Ao entrar, a posição atual dos seus nós passa a ser a forma de
        /// referência sem tensão (o elemento é refeito com essas coordenadas).
        /// </summary>
        public void SetSolidActive(int solidId, bool active)
        {
            var i = _solids.FindIndex(so => so.Id == solidId);
            if (i < 0)
            {
                throw new ArgumentException($"O sólido {solidId} não está no modelo.");
            }

            var map = _solids[i].Map;
            if (!active)
            {
                if (_solidActive[i])
                {
                    Release(f =>
                    {
                        var birthOut = _solidBirth[i];
                        var force = _solids[i].Matrices.LargeDisplacement(
                            map.Select((d, j) => _u[d] - (birthOut is null ? 0 : birthOut[j])).ToArray(), _solidLaw[i], _solidCommitted[i], _solidTrial[i],
                            SolidCreepOf(i)?.Free()).Force;
                        for (var j = 0; j < map.Length; j++)
                        {
                            f[map[j]] += force[j];
                        }
                    });
                }

                _solidActive[i] = false;
                return;
            }

            _solidActive[i] = true;
            var birth = map.Select(d => _u[d]).ToArray();
            var solid = _solidElements[i];
            var positions = solid.Nodes.Select((n, k) => new[] { n.X + birth[3 * k], n.Y + birth[3 * k + 1], n.Z + birth[3 * k + 2] }).ToArray();
            _solids[i] = (new SolidMatrices(solid, positions), map, solidId);
            _solidBirth[i] = birth;
            foreach (var state in _solidCommitted[i].Concat(_solidTrial[i]))
            {
                Array.Clear(state);
            }
        }

        private readonly Dictionary<Element, List<(double Time, double[] Change)>> _creepHistory = new();
        private readonly Dictionary<Element, double[]> _creepLast = new();
        private List<Element> _creeping = new();

        private static double[] Difference(double[] now, double[]? before) =>
            before is null || before.Length != now.Length ? (double[])now.Clone() : now.Select((x, i) => x - before[i]).ToArray();

        /// <summary>Registra, nas barras que fluem, a variação de esforços ocorrida até agora, com a idade dada.</summary>
        public void RecordCreepLoading(IReadOnlyDictionary<int, TimeProperties> properties, double time)
        {
            foreach (var sh in CreepingShells())
            {
                sh.RecordStress(time);
            }

            foreach (var (state, _) in CreepingSolids())
            {
                state.RecordStress(time);
            }

            foreach (var e in _elements.Where(e => properties.ContainsKey(e.Member.Id)))
            {
                if (!e.Active)
                {
                    // Barra fora da estrutura: leva embora a sua história.
                    _creepHistory.Remove(e);
                    _creepLast.Remove(e);
                    continue;
                }

                if (!e.CanCreep)
                {
                    throw new NotSupportedException($"Barra {e.Member.Id}: a fluência não vale para cabos nem barras de um só sentido.");
                }

                if (e.Fibers is not null)
                {
                    // Barra de fibras: cada fibra de concreto guarda a sua história de tensões.
                    e.Fibers.RecordStress(time);
                    continue;
                }

                var now = e.NaturalForces;
                if (now.Length == 0)
                {
                    continue;
                }

                if (!_creepHistory.TryGetValue(e, out var list))
                {
                    _creepHistory[e] = list = new List<(double, double[])>();
                }

                var change = Difference(now, _creepLast.GetValueOrDefault(e));
                if (change.Any(x => x != 0))
                {
                    list.Add((time, change));
                }

                _creepLast[e] = now;
            }
        }

        /// <summary>Fluência das cascas (por identificador da casca); nulo = as cascas não fluem.</summary>
        public IReadOnlyDictionary<int, TimeProperties>? ShellCreep { get; init; }

        /// <summary>Fluência dos sólidos (por identificador do sólido); nulo = os sólidos não fluem.</summary>
        public IReadOnlyDictionary<int, TimeProperties>? SolidCreep
        {
            get => _solidCreepProperties;
            init
            {
                _solidCreepProperties = value;
                if (value is null)
                {
                    return;
                }

                for (var i = 0; i < _solids.Count; i++)
                {
                    if (value.ContainsKey(_solids[i].Id))
                    {
                        _solidCreep[i] = new SolidCreepState(_solids[i].Matrices.PointCount);
                    }
                }
            }
        }

        private readonly IReadOnlyDictionary<int, TimeProperties>? _solidCreepProperties;
        private readonly Dictionary<int, SolidCreepState> _solidCreep = new();

        private SolidCreepState? SolidCreepOf(int i) => _solidCreep.GetValueOrDefault(i);

        private IEnumerable<(SolidCreepState State, TimeProperties Properties)> CreepingSolids() =>
            _solidCreep.Where(kv => _solidActive[kv.Key]).Select(kv => (kv.Value, _solidCreepProperties![_solids[kv.Key].Id]));

        private List<SolidCreepState> _creepingSolids = new();

        private IEnumerable<LargeDisplacementShell> CreepingShells() =>
            ShellCreep is null ? Enumerable.Empty<LargeDisplacementShell>() : _shells.Where(sh => sh.Active && ShellCreep.ContainsKey(sh.Shell.Id));

        private List<LargeDisplacementShell> _creepingShells = new();

        /// <summary>
        /// Começa um intervalo de fluência de <paramref name="from"/> a <paramref name="to"/>: cada barra que flui
        /// passa a ter o módulo efetivo ajustado pela idade e recebe a deformação de fluência de todas as variações
        /// de esforço anteriores, mais a retração do intervalo.
        /// </summary>
        public void BeginCreepInterval(IReadOnlyDictionary<int, TimeProperties> properties, double from, double to, double aging)
        {
            _creepingShells = CreepingShells().ToList();
            foreach (var sh in _creepingShells)
            {
                sh.BeginCreep(ShellCreep![sh.Shell.Id], from, to);
            }

            _creepingSolids = new List<SolidCreepState>();
            foreach (var (state, p) in CreepingSolids())
            {
                state.BeginCreep(p, from, to);
                _creepingSolids.Add(state);
            }

            _creepingFibers = _elements.Where(e => e.Active && e.Fibers is not null && properties.ContainsKey(e.Member.Id)).ToList();
            foreach (var e in _creepingFibers)
            {
                e.Fibers!.BeginCreep(properties[e.Member.Id], from, to);
            }

            _creeping = _elements.Where(e => e.Active && _creepHistory.ContainsKey(e)).ToList();
            foreach (var e in _creeping)
            {
                var p = properties[e.Member.Id];
                var size = _creepLast[e].Length;
                var weighted = new double[size];
                foreach (var (time, change) in _creepHistory[e])
                {
                    var coefficient = p.Creep(to, time) - p.Creep(Math.Max(from, time), time);
                    for (var i = 0; i < size; i++)
                    {
                        weighted[i] += coefficient * change[i];
                    }
                }

                var deformation = e.Flexibility(weighted);
                if (p.Shrinkage is { } shrinkage)
                {
                    deformation[0] += (shrinkage(to) - shrinkage(from)) * e.Member.Length;
                }

                e.BeginCreep(1 / (1 + aging * p.Creep(to, from)), deformation);
            }
        }

        public void RampCreep(double fraction)
        {
            foreach (var e in _creeping)
            {
                e.CreepFraction = fraction;
            }

            foreach (var e in _creepingFibers)
            {
                e.Fibers!.CreepFraction = fraction;
            }

            foreach (var sh in _creepingShells)
            {
                sh.CreepFraction = fraction;
            }

            foreach (var state in _creepingSolids)
            {
                state.CreepFraction = fraction;
            }
        }

        private List<Element> _creepingFibers = new();

        /// <summary>Há barras de fibras que fluem (o intervalo é dividido: o método delas é passo a passo).</summary>
        public bool HasFiberCreep(IReadOnlyDictionary<int, TimeProperties> properties) =>
            _elements.Any(e => e.Fibers is { HasCreepingFibers: true } && properties.ContainsKey(e.Member.Id)) || CreepingShells().Any()
            || CreepingSolids().Any();

        /// <summary>
        /// Corretor das barras de fibras no fim do intervalo (ver <see cref="FiberLaw.BeginCorrection"/>): verdadeiro
        /// se alguma barra recebeu deformação livre a aplicar (com <see cref="RampCreep"/> e
        /// <see cref="EndCreepCorrection"/>).
        /// </summary>
        public bool BeginCreepCorrection(IReadOnlyDictionary<int, TimeProperties> properties, double from, double to)
        {
            _creepingFibers = _elements
                .Where(e => e.Active && e.Fibers is not null && properties.ContainsKey(e.Member.Id))
                .Where(e => e.Fibers!.BeginCorrection(properties[e.Member.Id], from, to))
                .ToList();
            _creepingShells = CreepingShells().Where(sh => sh.BeginCorrection(ShellCreep![sh.Shell.Id], from, to)).ToList();
            _creepingSolids = CreepingSolids().Where(x => x.State.BeginCorrection(x.Properties, from, to)).Select(x => x.State).ToList();
            _creeping = new List<Element>();
            return _creepingFibers.Count + _creepingShells.Count + _creepingSolids.Count > 0;
        }

        public void EndCreepCorrection(double from, double to)
        {
            foreach (var e in _creepingFibers)
            {
                e.Fibers!.EndCreep(from, to);
            }

            foreach (var sh in _creepingShells)
            {
                sh.EndCreep(from, to);
            }

            foreach (var state in _creepingSolids)
            {
                state.EndCreep(from, to);
            }

            _creepingFibers = new List<Element>();
            _creepingShells = new List<LargeDisplacementShell>();
            _creepingSolids = new List<SolidCreepState>();
        }

        /// <summary>Fim do intervalo: a redistribuição ocorrida fica na história, com a idade do meio do intervalo.</summary>
        public void EndCreepInterval(double from, double to)
        {
            foreach (var sh in _creepingShells)
            {
                sh.EndCreep(from, to);
            }

            foreach (var state in _creepingSolids)
            {
                state.EndCreep(from, to);
            }

            _creepingShells = new List<LargeDisplacementShell>();
            _creepingSolids = new List<SolidCreepState>();
            foreach (var e in _creepingFibers)
            {
                e.Fibers!.EndCreep(from, to);
            }

            _creepingFibers = new List<Element>();
            foreach (var e in _creeping)
            {
                var now = e.NaturalForces;
                var change = Difference(now, _creepLast[e]);
                if (change.Any(x => x != 0))
                {
                    _creepHistory[e].Add(((from + to) / 2, change));
                }

                _creepLast[e] = now;
                e.EndCreep();
            }

            _creeping = new List<Element>();
        }

        private bool[]? _dead;

        /// <summary>Incógnitas que não pertencem a nenhum nó com elemento ativo, nem diretamente nem por uma restrição.</summary>
        private bool[] DeadUnknowns()
        {
            var live = LiveNodes();
            var dead = Enumerable.Repeat(true, _unknowns).ToArray();
            for (var d = 0; d < _n; d++)
            {
                if (!live[d / Dof])
                {
                    continue;
                }

                foreach (var (q, _) in _t[d])
                {
                    dead[q] = false;
                }
            }

            return dead;
        }

        private bool[] LiveNodes()
        {
            var live = new bool[_nodes.Count];
            foreach (var e in _elements.Where(e => e.Active))
            {
                live[e.NodeA] = live[e.NodeB] = true;
            }

            foreach (var node in _shells.Where(sh => sh.Active).SelectMany(sh => sh.NodeIndices))
            {
                live[node] = true;
            }

            foreach (var d in _solids.Where((_, i) => _solidActive[i]).SelectMany(so => so.Map))
            {
                live[d / Dof] = true;
            }

            return live;
        }

        public bool AnySurfaceInactive => _shells.Any(sh => !sh.Active) || _solidActive.Contains(false);

        /// <summary>
        /// Ações de uma etapa: as forças de direção fixa viram cargas nodais equivalentes (só com as barras que
        /// existem na etapa); temperatura e alongamento imposto mudam a forma natural das barras; o recalque move os
        /// apoios; a pressão seguidora passa a acompanhar a superfície. Tudo cresce com a fração da etapa em
        /// <see cref="RampStage"/>.
        /// </summary>
        public StageActions BeginStage(StructuralModel model, LoadCase? loadCase, IReadOnlySet<int> inactive)
        {
            // Força que segura a estrutura no lugar dos elementos retirados; não vale nos nós que ficaram sem elemento.
            var release = _pendingRelease.Length == 0 ? new double[_n] : _pendingRelease;
            _pendingRelease = Array.Empty<double>();
            var dead = DeadUnknowns();
            for (var d = 0; d < _n; d++)
            {
                if (_t[d].All(term => dead[term.Q]))
                {
                    release[d] = 0;
                }
            }

            // Momentos de engastamento: o que a etapa anterior trouxe passa a ser acumulado.
            _staged = true;
            foreach (var (e, (a, b)) in _spanStage)
            {
                var (pa, pb) = _spanBefore.GetValueOrDefault(e);
                _spanBefore[e] = (pa + _spanFraction * a, pb + _spanFraction * b);
            }

            _spanStage = new Dictionary<Element, (double, double)>();
            _spanFraction = 0;
            var actions = new StageActions
            {
                ExternalBefore = (double[])_external.Clone(),
                Increment = new double[_n],
                DisplacementBefore = (double[])_u.Clone(),
                Imposed = new double[_n],
                Release = release,
            };
            if (loadCase is null)
            {
                return actions;
            }

            var stageSpan = new Dictionary<Element, (double, double)>();
            actions.Increment = EquivalentNodalLoads(model, loadCase, inactive, stageSpan);
            _spanStage = stageSpan;
            foreach (var sd in loadCase.SupportDisplacements)
            {
                var a = Dof * _index[sd.Node.Id];
                for (var c = 0; c < Dof; c++)
                {
                    if (sd.Values[c] != 0 && !_supported[a + c])
                    {
                        throw new NotSupportedException(
                            $"Deslocamento imposto no nó {sd.Node.Id} num grau de liberdade sem apoio fixo: na análise de grandes deslocamentos ele precisa de apoio fixo.");
                    }

                    actions.Imposed[a + c] += sd.Values[c];
                }
            }

            var (natural, curvature) = NaturalDeformations(loadCase);
            foreach (var e in _elements)
            {
                var (cy, cz) = curvature.GetValueOrDefault(e.Member.Id);
                var elongation = e.Share * natural.GetValueOrDefault(e.Member.Id);
                if (elongation != 0 || cy != 0 || cz != 0)
                {
                    actions.Natural.Add((e, e.NaturalElongation, e.NaturalCurvatureY, e.NaturalCurvatureZ, elongation, cy, cz));
                }
            }

            var first = _followers.Count;
            AddFollowers(loadCase);
            for (var i = first; i < _followers.Count; i++)
            {
                actions.Followers.Add((_followers[i].Pressure, (double[])_followers[i].Pressure.Clone()));
            }

            return actions;
        }

        /// <summary>Leva as ações da etapa à fração dada (0 a 1).</summary>
        public void RampStage(StageActions actions, double fraction, double previousFraction)
        {
            _spanFraction = fraction;
            for (var d = 0; d < _n; d++)
            {
                _external[d] = actions.ExternalBefore[d] + fraction * actions.Increment[d] + (1 - fraction) * actions.Release[d];
                if (actions.Imposed[d] != 0 && (_plane || d % Dof < 3))
                {
                    _u[d] = actions.DisplacementBefore[d] + fraction * actions.Imposed[d];
                }
            }

            _forceScale = Math.Max(_forceScale, _external.Max(Math.Abs));
            for (var node = 0; node < _nodes.Count && !_plane; node++)
            {
                var a = Dof * node;
                var turn = new[] { actions.Imposed[a + 3], actions.Imposed[a + 4], actions.Imposed[a + 5] };
                if (turn.Any(x => x != 0))
                {
                    var step = turn.Select(x => (fraction - previousFraction) * x).ToArray();
                    _rotations[node] = Rotations.Multiply(Rotations.Exponential(step), _rotations[node]);
                    Rotations.Logarithm(_rotations[node]).CopyTo(_u, a + 3);
                }
            }

            foreach (var (e, n0, y0, z0, dn, dy, dz) in actions.Natural)
            {
                e.NaturalElongation = n0 + fraction * dn;
                e.NaturalCurvatureY = y0 + fraction * dy;
                e.NaturalCurvatureZ = z0 + fraction * dz;
            }

            foreach (var (pressure, target) in actions.Followers)
            {
                for (var i = 0; i < pressure.Length; i++)
                {
                    pressure[i] = fraction * target[i];
                }
            }
        }

        public sealed class StageActions
        {
            public required double[] ExternalBefore { get; init; }
            public required double[] Increment { get; set; }
            public required double[] DisplacementBefore { get; init; }
            public required double[] Imposed { get; init; }
            public required double[] Release { get; init; }
            public List<(Element Element, double Elongation, double CurvatureY, double CurvatureZ, double DeltaElongation, double DeltaY, double DeltaZ)> Natural { get; } = new();
            public List<(double[] Pressure, double[] Target)> Followers { get; } = new();
        }

        /// <summary>Alongamento natural e curvaturas naturais das barras num caso (temperatura e alongamento imposto).</summary>
        private static (Dictionary<int, double> Natural, Dictionary<int, (double Y, double Z)> Curvature) NaturalDeformations(LoadCase loadCase)
        {
            var natural = new Dictionary<int, double>();
            foreach (var t in loadCase.TemperatureLoads)
            {
                var mean = 0.5 * (t.Uniform + (t.UniformAtEnd ?? t.Uniform));
                natural[t.Member.Id] = natural.GetValueOrDefault(t.Member.Id) + t.Member.Material.ThermalExpansion * mean * t.Member.Length;
            }

            foreach (var e in loadCase.Elongations)
            {
                natural[e.Member.Id] = natural.GetValueOrDefault(e.Member.Id) + e.Value;
            }

            var curvature = new Dictionary<int, (double Y, double Z)>();
            foreach (var t in loadCase.TemperatureLoads.Where(t => t.GradientY != 0 || t.GradientZ != 0))
            {
                var (y, z) = curvature.GetValueOrDefault(t.Member.Id);
                var alpha = t.Member.Material.ThermalExpansion;
                curvature[t.Member.Id] = (y + alpha * t.GradientY, z + alpha * t.GradientZ);
            }

            return (natural, curvature);
        }

        /// <summary>Carga de referência completa: a de direção fixa mais a pressão seguidora da posição atual.</summary>
        private double[] Applied()
        {
            if (_followers.Count == 0)
            {
                return _external;
            }

            var total = (double[])_external.Clone();
            for (var d = 0; d < _n; d++)
            {
                total[d] += _follower[d];
            }

            return total;
        }

        /// <summary>
        /// Forças nodais da pressão seguidora na posição atual, p·∫ N·(∂x/∂ξ × ∂x/∂η) dξ dη, para fator de carga 1.
        /// Com <paramref name="k"/>, subtrai dele a rigidez de carga λ·∂f/∂u (diferenças centrais; não é simétrica).
        /// </summary>
        private void FollowerLoad(SparseMatrix? k)
        {
            if (_followers.Count == 0)
            {
                return;
            }

            Array.Clear(_follower);
            foreach (var (nodes, initial, pressure) in _followers)
            {
                var count = nodes.Length;
                var x = new double[count][];
                for (var i = 0; i < count; i++)
                {
                    x[i] = new[] { initial[i][0] + _u[Dof * nodes[i]], initial[i][1] + _u[Dof * nodes[i] + 1], initial[i][2] + _u[Dof * nodes[i] + 2] };
                }

                var force = PressureForces(x, pressure);
                for (var i = 0; i < count; i++)
                {
                    for (var c = 0; c < 3; c++)
                    {
                        _follower[Dof * nodes[i] + c] += force[3 * i + c];
                    }
                }

                if (k is null || _lambda == 0)
                {
                    continue;
                }

                var step = 1e-6 * Math.Sqrt(Enumerable.Range(0, 3).Sum(c => Math.Pow(initial[1][c] - initial[0][c], 2)));
                for (var j = 0; j < count; j++)
                {
                    for (var cj = 0; cj < 3; cj++)
                    {
                        var saved = x[j][cj];
                        x[j][cj] = saved + step;
                        var plus = PressureForces(x, pressure);
                        x[j][cj] = saved - step;
                        var minus = PressureForces(x, pressure);
                        x[j][cj] = saved;
                        for (var i = 0; i < count; i++)
                        {
                            for (var ci = 0; ci < 3; ci++)
                            {
                                k[Dof * nodes[i] + ci, Dof * nodes[j] + cj] -= _lambda * (plus[3 * i + ci] - minus[3 * i + ci]) / (2 * step);
                            }
                        }
                    }
                }
            }
        }

        private static double[] PressureForces(double[][] x, double[] pressure) => FollowerPressure.Forces(x, pressure);

        /// <summary>Fator de carga novo: deformações impostas das barras e deslocamentos impostos dos apoios.</summary>
        public void SetFactor(double lambda, double previousLambda)
        {
            LoadFactor = lambda;
            Impose(lambda, previousLambda);
        }

        /// <summary>
        /// Direção de carga do comprimento de arco: q − ∂f/∂λ, com f as forças internas. O deslocamento imposto entra
        /// por K·u_imposto e a deformação imposta das barras (temperatura, alongamento) pela diferença das forças
        /// internas entre dois fatores de carga, que é exata porque elas são lineares no fator.
        /// </summary>
        public double[] ReferenceLoad(SparseMatrix k)
        {
            var full = (double[])Applied().Clone();
            if (_imposed.Any(x => x != 0))
            {
                foreach (var d in _free)
                {
                    foreach (var (column, value) in k.Row(d))
                    {
                        if (_supported[column] && _imposed[column] != 0)
                        {
                            full[d] -= value * _imposed[column];
                        }
                    }
                }
            }

            foreach (var e in _elements.Where(e => e.HasImposedDeformation))
            {
                var scratch = new SparseMatrix(_n);
                var now = new double[_n];
                var next = new double[_n];
                e.Assemble(_u, _rotations, scratch, now);
                e.LoadFactor += 1;
                e.Assemble(_u, _rotations, scratch, next);
                e.LoadFactor -= 1;
                e.Assemble(_u, _rotations, scratch, new double[_n]);
                foreach (var d in e.Dofs)
                {
                    full[d] -= next[d] - now[d];
                }
            }

            return Reduce(full);
        }

        /// <summary>Fator de carga do passo (para as deformações impostas das barras).</summary>
        public double LoadFactor
        {
            set
            {
                _lambda = value;
                foreach (var e in _elements)
                {
                    e.LoadFactor = value;
                }
            }
        }

        /// <summary>
        /// Cargas nodais equivalentes de todas as ações do caso (cargas nas barras, peso próprio, pressões e cargas
        /// nas cascas), montadas na geometria inicial: são forças de direção fixa aplicadas nos nós.
        /// </summary>
        private double[] EquivalentNodalLoads(StructuralModel model, LoadCase loadCase, IReadOnlySet<int>? inactive = null)
            => EquivalentNodalLoads(model, loadCase, inactive, new Dictionary<Element, (double, double)>());

        /// <param name="span">Recebe, por trecho de barra dividida, os momentos de engastamento das cargas no vão.</param>
        private double[] EquivalentNodalLoads(
            StructuralModel model, LoadCase loadCase, IReadOnlySet<int>? inactive, Dictionary<Element, (double Start, double End)> span)
        {
            var external = new double[_n];
            var onlyNodal = !loadCase.IncludeSelfWeight && loadCase.UniformLoads.Count + loadCase.DistributedLoads.Count
                + loadCase.PointLoads.Count + loadCase.PointMoments.Count + loadCase.DistributedMoments.Count
                + loadCase.ShellPressures.Count(p => !p.Follower) + loadCase.ShellPointLoads.Count + loadCase.ShellEdgeLoads.Count
                + loadCase.SolidFaceLoads.Count + loadCase.SolidPressures.Count(p => !p.Follower) == 0;
            if (onlyNodal)
            {
                foreach (var nl in loadCase.NodalLoads)
                {
                    var a = Dof * _index[nl.Node.Id];
                    var values = new[] { nl.Fx, nl.Fy, nl.Fz, nl.Mx, nl.My, nl.Mz };
                    for (var c = 0; c < Dof; c++)
                    {
                        external[a + c] += values[c];
                    }
                }

                return external;
            }

            var forces = new LoadCase(loadCase.Name, loadCase.IncludeSelfWeight) { SelfWeightFactor = loadCase.SelfWeightFactor };
            foreach (var l in loadCase.NodalLoads) forces.Add(l);
            foreach (var l in loadCase.UniformLoads) forces.Add(l);
            foreach (var l in loadCase.DistributedLoads) forces.Add(l);
            foreach (var l in loadCase.PointLoads) forces.Add(l);
            foreach (var l in loadCase.PointMoments) forces.Add(l);
            foreach (var l in loadCase.DistributedMoments) forces.Add(l);
            foreach (var l in loadCase.ShellPressures.Where(p => !p.Follower)) forces.Add(l);
            foreach (var l in loadCase.SolidFaceLoads) forces.Add(l);
            foreach (var l in loadCase.SolidPressures.Where(p => !p.Follower)) forces.Add(l);
            foreach (var l in loadCase.ShellPointLoads) forces.Add(l);
            foreach (var l in loadCase.ShellEdgeLoads) forces.Add(l);

            // Barras divididas: saem da montagem do modelo e cada trecho recebe a sua parte da carga.
            var divided = _elements.Where(e => e.InnerNodes.Length > 0).Select(e => e.Member.Id).ToHashSet();
            var excluded = new HashSet<int>(inactive ?? new HashSet<int>());
            excluded.UnionWith(divided);
            LinearStaticAnalysis.RunOnce(
                model, forces,
                new LinearStaticAnalysis.SolveOptions
                {
                    AssembleOnly = true, Inactive = excluded,
                    ShellsWithoutSelfWeight = _shells.Where(sh => !sh.Active).Select(sh => sh.Shell.Id).ToHashSet(),
                    SolidsWithoutSelfWeight = _solids.Where((_, i) => !_solidActive[i]).Select(so => so.Id).ToHashSet(),
                },
                out var snapshot);
            snapshot.NodalLoad.CopyTo(external, 0);
            foreach (var group in _elements.Where(e => divided.Contains(e.Member.Id) && inactive?.Contains(e.Member.Id) != true).GroupBy(e => e.Member.Id))
            {
                var parent = _parents[group.Key];
                var start = 0.0;
                foreach (var piece in group)
                {
                    var length = piece.Member.Length;
                    var (part, spanStart, spanEnd) = PieceLoads(model, loadCase, parent, piece.Member, start, start + length);
                    start += length;
                    span[piece] = (spanStart, spanEnd);
                    foreach (var (node, offset) in new[] { (piece.Member.Start, 0), (piece.Member.End, 6) })
                    {
                        var a = Dof * _index[node.Id];
                        for (var c = 0; c < Dof; c++)
                        {
                            external[a + c] += part[offset + c];
                        }
                    }
                }
            }

            // A montagem linear deixa as cargas dos nós com apoio inclinado nos eixos do apoio: volta aos globais.
            foreach (var (offset, axes) in snapshot.InclinedNodes)
            {
                for (var block = 0; block < 2; block++)
                {
                    var o = offset + 3 * block;
                    var local = new[] { external[o], external[o + 1], external[o + 2] };
                    for (var c = 0; c < 3; c++)
                    {
                        external[o + c] = axes[0, c] * local[0] + axes[1, c] * local[1] + axes[2, c] * local[2];
                    }
                }
            }

            return external;
        }

        /// <summary>
        /// Forças nodais equivalentes (12, eixos globais) das cargas de uma barra dividida que caem no trecho de
        /// <paramref name="from"/> a <paramref name="to"/> (distâncias ao longo da barra original), com o peso
        /// próprio, pela montagem linear de um modelo só com esse trecho.
        /// </summary>
        private static (double[] Nodal, double MomentStart, double MomentEnd) PieceLoads(
            StructuralModel model, LoadCase loadCase, Member parent, Member piece, double from, double to)
        {
            var last = Math.Abs(to - parent.Length) < 1e-9 * parent.Length;
            var mini = model.Space == ModelSpace.PlaneXZ ? StructuralModel.Plane() : new StructuralModel();
            var a = mini.AddNode(1, piece.Start.X, piece.Start.Y, piece.Start.Z);
            var b = mini.AddNode(2, piece.End.X, piece.End.Y, piece.End.Z);
            var copy = mini.AddMember(new Member(1, a, b, piece.Section, piece.Material, piece.Behavior)
            {
                RollAngle = piece.RollAngle,
                OffsetAtStart = piece.OffsetAtStart,
                OffsetAtEnd = piece.OffsetAtEnd,
            });
            mini.AddSupport(Support.Fixed(a));
            mini.AddSupport(Support.Fixed(b));
            var lc = new LoadCase("trecho", loadCase.IncludeSelfWeight) { SelfWeightFactor = loadCase.SelfWeightFactor };
            bool Inside(double x) => x >= from && (x < to || (last && x <= to));
            (double Start, double End)? Overlap(double s0, double s1)
            {
                var lo = Math.Max(s0, from);
                var hi = Math.Min(s1, to);
                return hi > lo ? (lo, hi) : null;
            }

            double Interpolate(double v0, double v1, double s0, double s1, double x) => s1 > s0 ? v0 + (v1 - v0) * (x - s0) / (s1 - s0) : v0;
            foreach (var l in loadCase.UniformLoads.Where(l => l.Member.Id == parent.Id))
            {
                lc.Add(new MemberUniformLoad(copy, l.Direction, l.Value, l.Projected));
            }

            foreach (var l in loadCase.DistributedLoads.Where(l => l.Member.Id == parent.Id))
            {
                var s1 = l.EndPosition ?? parent.Length;
                if (Overlap(l.StartPosition, s1) is { } o)
                {
                    lc.Add(new MemberDistributedLoad(
                        copy, l.Direction, Interpolate(l.StartValue, l.EndValue, l.StartPosition, s1, o.Start),
                        Interpolate(l.StartValue, l.EndValue, l.StartPosition, s1, o.End), o.Start - from, o.End - from, l.Projected));
                }
            }

            foreach (var l in loadCase.DistributedMoments.Where(l => l.Member.Id == parent.Id))
            {
                var s1 = l.EndPosition ?? parent.Length;
                if (Overlap(l.StartPosition, s1) is { } o)
                {
                    lc.Add(new MemberDistributedMoment(
                        copy, l.Direction, Interpolate(l.StartValue, l.EndValue, l.StartPosition, s1, o.Start),
                        Interpolate(l.StartValue, l.EndValue, l.StartPosition, s1, o.End), o.Start - from, o.End - from));
                }
            }

            foreach (var l in loadCase.PointLoads.Where(l => l.Member.Id == parent.Id && Inside(l.Position)))
            {
                lc.Add(new MemberPointLoad(copy, l.Direction, l.Value, Math.Min(l.Position - from, piece.Length)));
            }

            foreach (var l in loadCase.PointMoments.Where(l => l.Member.Id == parent.Id && Inside(l.Position)))
            {
                lc.Add(new MemberPointMoment(copy, l.Direction, l.Value, Math.Min(l.Position - from, piece.Length)));
            }

            // Trecho biengastado: as forças nodais equivalentes e os momentos de engastamento (convenção de My), que
            // somados aos da barra corrotacional dão o momento verdadeiro nas pontas do trecho.
            var fixedEnd = LinearStaticAnalysis.RunOnce(mini, lc, new LinearStaticAnalysis.SolveOptions(), out var snapshot);
            return (snapshot.NodalLoad.Take(12).ToArray(), fixedEnd.InternalForcesAt(1, 0).My, fixedEnd.InternalForcesAt(1, copy.Length).My);
        }

        /// <summary>
        /// Transformação u = T·q do estado atual: cada grau de liberdade livre como combinação das incógnitas. Nos
        /// corpos rígidos e diafragmas o braço é o da posição deformada (δu = δu_m + δθ_m × r).
        /// </summary>
        private void BuildTransform()
        {
            var t = new List<(int, double)>[_n];
            for (var d = 0; d < _n; d++)
            {
                t[d] = new List<(int, double)>();
                if (_unknown[d] >= 0)
                {
                    t[d].Add((_unknown[d], 1.0));
                }
            }

            foreach (var (offset, axes, fixes, _) in _inclined)
            {
                for (var block = 0; block < 2; block++)
                {
                    var o = offset + 3 * block;
                    for (var c = 0; c < 3; c++)
                    {
                        t[o + c].Clear();
                    }

                    for (var c = 0; c < 3; c++)
                    {
                        if (_restrained[o + c])
                        {
                            continue;
                        }

                        for (var i = 0; i < 3; i++)
                        {
                            if (_unknown[o + i] >= 0 && axes[i, c] != 0)
                            {
                                t[o + c].Add((_unknown[o + i], axes[i, c]));
                            }
                        }
                    }
                }
            }

            void Slave(int dof, params (int Master, double C)[] terms)
            {
                if (_restrained[dof])
                {
                    return;
                }

                foreach (var (master, c) in terms)
                {
                    if (c != 0 && _unknown[master] >= 0)
                    {
                        t[dof].Add((_unknown[master], c));
                    }
                }
            }

            double[] Current(int master, int slave, double[] r0) => new[]
            {
                r0[0] + _u[Dof * slave] - _u[Dof * master],
                r0[1] + _u[Dof * slave + 1] - _u[Dof * master + 1],
                r0[2] + _u[Dof * slave + 2] - _u[Dof * master + 2],
            };

            foreach (var (master, slave, r0) in _rigid)
            {
                int m = Dof * master, a = Dof * slave;
                var r = Current(master, slave, r0);
                Slave(a, (m, 1.0), (m + 4, r[2]), (m + 5, -r[1]));
                Slave(a + 1, (m + 1, 1.0), (m + 5, r[0]), (m + 3, -r[2]));
                Slave(a + 2, (m + 2, 1.0), (m + 3, r[1]), (m + 4, -r[0]));
                Slave(a + 3, (m + 3, 1.0));
                Slave(a + 4, (m + 4, 1.0));
                Slave(a + 5, (m + 5, 1.0));
            }

            foreach (var (master, slave, r0) in _diaphragm)
            {
                int m = Dof * master, a = Dof * slave;
                var r = Current(master, slave, r0);
                Slave(a, (m, 1.0), (m + 5, -r[1]));
                Slave(a + 1, (m + 1, 1.0), (m + 5, r[0]));
                Slave(a + 5, (m + 5, 1.0));
            }

            foreach (var (master, slave) in _equal)
            {
                Slave(slave, (master, 1.0));
            }

            _t = t;
        }

        /// <summary>Tᵀ·v: vetor de forças nos graus de liberdade levado às incógnitas.</summary>
        private double[] Reduce(double[] full)
        {
            var reduced = new double[_unknowns];
            foreach (var d in _free)
            {
                foreach (var (q, c) in _t[d])
                {
                    reduced[q] += c * full[d];
                }
            }

            return reduced;
        }

        /// <summary>Recoloca os nós dependentes exatamente na posição dada pelo mestre (rotação finita).</summary>
        private void Enforce()
        {
            foreach (var (master, slave, r0) in _rigid)
            {
                int m = Dof * master, a = Dof * slave;
                double[] r;
                if (_plane)
                {
                    // Giro Ry do mestre: δu = θ × r.
                    double c = Math.Cos(_u[m + 4]), s = Math.Sin(_u[m + 4]);
                    r = new[] { c * r0[0] + s * r0[2], r0[1], -s * r0[0] + c * r0[2] };
                    if (!_restrained[a + 4])
                    {
                        _u[a + 4] = _u[m + 4];
                    }
                }
                else
                {
                    var rm = _rotations[master];
                    r = new double[3];
                    for (var i = 0; i < 3; i++)
                    {
                        r[i] = rm[i, 0] * r0[0] + rm[i, 1] * r0[1] + rm[i, 2] * r0[2];
                    }

                    if (!_restrained[a + 3])
                    {
                        _rotations[slave] = (double[,])rm.Clone();
                        Rotations.Logarithm(rm).CopyTo(_u, a + 3);
                    }
                }

                for (var i = 0; i < 3; i++)
                {
                    if (!_restrained[a + i])
                    {
                        _u[a + i] = _u[m + i] + r[i] - r0[i];
                    }
                }
            }

            foreach (var (master, slave, r0) in _diaphragm)
            {
                int m = Dof * master, a = Dof * slave;
                double c = Math.Cos(_u[m + 5]), s = Math.Sin(_u[m + 5]);
                if (!_restrained[a])
                {
                    _u[a] = _u[m] + c * r0[0] - s * r0[1] - r0[0];
                }

                if (!_restrained[a + 1])
                {
                    _u[a + 1] = _u[m + 1] + s * r0[0] + c * r0[1] - r0[1];
                }
            }

            foreach (var (master, slave) in _equal)
            {
                if (!_restrained[slave] && slave % Dof < 3)
                {
                    _u[slave] = _u[master];
                }
            }
        }

        /// <summary>Aplica os deslocamentos impostos do fator de carga dado.</summary>
        public void Impose(double lambda, double previousLambda)
        {
            for (var d = 0; d < _n; d++)
            {
                if (_supported[d])
                {
                    _u[d] = lambda * _imposed[d];
                }
            }

            if (_plane)
            {
                return;
            }

            for (var node = 0; node < _nodes.Count; node++)
            {
                var a = Dof * node;
                var increment = new double[3];
                for (var c = 0; c < 3; c++)
                {
                    increment[c] = _supported[a + 3 + c] ? (lambda - previousLambda) * _imposed[a + 3 + c] : 0.0;
                }

                if (increment.Any(x => x != 0))
                {
                    _rotations[node] = Rotations.Multiply(Rotations.Exponential(increment), _rotations[node]);
                    Rotations.Logarithm(_rotations[node]).CopyTo(_u, a + 3);
                }
            }
        }

        /// <summary>Sólido, ponto de integração e det F do pior elemento esmagado ou invertido na última montagem.</summary>
        public (int Solid, int Point, double Det)? Inversion { get; private set; }

        /// <summary>O último esmagamento ou inversão encontrado (para a mensagem de erro, sobrevive à volta do passo).</summary>
        public (int Solid, int Point, double Det)? LastInversion { get; private set; }

        /// <summary>
        /// Barras em paralelo: a tangente por diferenças centrais é o grosso do custo nos pórticos grandes. Cada lote
        /// de barras monta numa matriz própria, e os lotes são somados na ordem (resultado igual em cada máquina).
        /// O sinal dos Newtons locais é por thread, por isso é levado de volta à thread da montagem.
        /// </summary>
        private void AssembleMembers(SparseMatrix k, double[] inner)
        {
            var count = _elements.Count;
            var chunks = Math.Min(Environment.ProcessorCount, count / 64);
            if (chunks <= 1)
            {
                foreach (var e in _elements)
                {
                    e.Assemble(_u, _rotations, k, inner);
                }

                return;
            }

            var ks = new SparseMatrix[chunks];
            var fs = new double[chunks][];
            var failed = new string?[chunks];
            var (u, rotations, n) = (_u, _rotations, _n);
            try
            {
                Parallel.For(0, chunks, c =>
                {
                    LocalConvergence.Reset();
                    ks[c] = new SparseMatrix(n);
                    fs[c] = new double[n];
                    for (var e = c * count / chunks; e < (c + 1) * count / chunks; e++)
                    {
                        _elements[e].Assemble(u, rotations, ks[c], fs[c]);
                    }

                    failed[c] = LocalConvergence.Failed ? LocalConvergence.Detail ?? string.Empty : null;
                    LocalConvergence.Reset();
                });
            }
            catch (AggregateException e) when (e.InnerExceptions.Count > 0)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerExceptions[0]).Throw();
            }

            for (var c = 0; c < chunks; c++)
            {
                if (failed[c] is { } detail)
                {
                    LocalConvergence.Fail(detail);
                }

                for (var i = 0; i < n; i++)
                {
                    inner[i] += fs[c][i];
                    foreach (var (j, value) in ks[c].Row(i))
                    {
                        k[i, j] += value;
                    }
                }
            }
        }

        public void Assemble(out SparseMatrix k, out double[] inner)
        {
            Inversion = null;
            k = new SparseMatrix(_n);
            inner = new double[_n];
            AssembleMembers(k, inner);

            // Construção em etapas: incógnita que não recebe nenhum elemento ativo fica onde está (rigidez na resolução).
            _dead = _elements.Any(e => !e.Active) || AnySurfaceInactive ? DeadUnknowns() : null;

            // Cascas: cada elemento é calculado em paralelo (diferenças centrais) e somado em seguida.
            var parts = new (double[] Force, double[,] Tangent, int[] Map)[_shells.Count];
            var u = _u;
            var rotations = _rotations;
            var exact = ExactTangent;
            Parallel.For(0, _shells.Count, i => parts[i] = _shells[i].Compute(u, rotations, exact));
            foreach (var (force, tangent, map) in parts)
            {
                for (var i = 0; i < map.Length; i++)
                {
                    inner[map[i]] += force[i];
                    for (var j = 0; j < map.Length; j++)
                    {
                        k[map[i], map[j]] += tangent[i, j];
                    }
                }
            }

            if (_solids.Count > 0)
            {
                var solidParts = new (double[] Force, double[,] Tangent, SolidStress Center)[_solids.Count];
                var displacement = _u;
                Parallel.For(0, _solids.Count, i =>
                {
                    if (!_solidActive[i])
                    {
                        return;
                    }

                    var birth = _solidBirth[i];
                    var creepState = SolidCreepOf(i);
                    solidParts[i] = _solids[i].Matrices.LargeDisplacement(
                        _solids[i].Map.Select((d, j) => displacement[d] - (birth is null ? 0 : birth[j])).ToArray(),
                        _solidLaw[i], _solidCommitted[i], _solidTrial[i], creepState?.Free(), creepState?.TrialStrain);
                });
                for (var s = 0; s < _solids.Count; s++)
                {
                    var map = _solids[s].Map;
                    if (!_solidActive[s])
                    {
                        _solidStress[_solids[s].Id] = new SolidStress(_solids[s].Id, 0, 0, 0, 0, 0, 0);
                        continue;
                    }

                    var (det, point) = _solids[s].Matrices.LargestCompression;
                    if (!(det >= MinimumVolumeRatio) && (Inversion is null || det < Inversion.Value.Det))
                    {
                        Inversion = (_solids[s].Id, point, det);
                        LastInversion = Inversion;
                    }

                    _solidStress[_solids[s].Id] = solidParts[s].Center;
                    for (var i = 0; i < map.Length; i++)
                    {
                        inner[map[i]] += solidParts[s].Force[i];
                        for (var j = 0; j < map.Length; j++)
                        {
                            k[map[i], map[j]] += solidParts[s].Tangent[i, j];
                        }
                    }
                }
            }

            FollowerLoad(k);
            for (var d = 0; d < _n; d++)
            {
                if (_springs[d] != 0)
                {
                    inner[d] += _springs[d] * _u[d];
                    k[d, d] += _springs[d];
                }
            }

            // Molas dos apoios inclinados, nos eixos do apoio: K = Aᵀ·diag(k)·A.
            foreach (var (offset, axes, fixes, springs) in _inclined)
            {
                for (var block = 0; block < 2; block++)
                {
                    var o = offset + 3 * block;
                    for (var c = 0; c < 3; c++)
                    {
                        var stiffness = fixes[3 * block + c] ? 0.0 : springs[3 * block + c];
                        if (stiffness == 0)
                        {
                            continue;
                        }

                        var local = axes[c, 0] * _u[o] + axes[c, 1] * _u[o + 1] + axes[c, 2] * _u[o + 2];
                        for (var i = 0; i < 3; i++)
                        {
                            inner[o + i] += stiffness * axes[c, i] * local;
                            for (var j = 0; j < 3; j++)
                            {
                                k[o + i, o + j] += stiffness * axes[c, i] * axes[c, j];
                            }
                        }
                    }
                }
            }

            BuildTransform();
        }

        /// <summary>Desequilíbrio nos graus de liberdade livres, a sua maior componente e a escala de forças.</summary>
        public double[] Residual(double lambda, double[] inner, out double norm, out double scale)
        {
            var full = new double[_n];
            var applied = Applied();
            foreach (var d in _free)
            {
                full[d] = lambda * applied[d] - inner[d];
            }

            _unbalanced = full;
            var residual = Reduce(full);
            norm = residual.Length == 0 ? 0.0 : residual.Max(Math.Abs);
            scale = Math.Abs(lambda) * _forceScale;

            for (var d = 0; d < _n; d++)
            {
                if (_restrained[d])
                {
                    scale = Math.Max(scale, Math.Abs(inner[d]));
                }
            }

            return residual;
        }

        /// <summary>
        /// Resolve K·x = b nos graus de liberdade livres. Até <see cref="DenseLimit"/> incógnitas usa a tangente
        /// completa (matriz cheia, com pivotamento). Acima disso usa a parte simétrica da tangente em perfil
        /// esparso: a tangente só deixa de ser simétrica fora do equilíbrio, de modo que o Newton continua
        /// convergindo para o mesmo estado (o resíduo é sempre o exato), com alguma iteração a mais.
        /// </summary>
        /// <summary>Última tangente montada pelo Newton (a do estado convergido, depois que ele fecha).</summary>
        public SparseMatrix? LastTangent { get; set; }

        /// <summary>
        /// Número de autovalores negativos da parte simétrica da tangente nas incógnitas (0 = equilíbrio estável;
        /// −1 = tangente singular, que já para o Newton por outro caminho).
        /// </summary>
        public int NegativeDirections(SparseMatrix k)
        {
            if (_unknowns == 0)
            {
                return 0;
            }

            var symmetric = Symmetric(k);
            if (Cholesky.TryFactor(symmetric, out _, 1e-9) is not null)
            {
                return 0;
            }

            try
            {
                return SkylineLdl.Factor(symmetric).NegativePivots;
            }
            catch (InvalidOperationException)
            {
                return -1;
            }
        }

        public double[] Solve(SparseMatrix k, double[] rhs)
        {
            if (_unknowns == 0)
            {
                return Array.Empty<double>();
            }

            // Rigidez nas incógnitas: Tᵀ·K·T.
            if (_unknowns <= DenseLimit)
            {
                var kq = new double[_unknowns, _unknowns];
                foreach (var d in _free)
                {
                    foreach (var (column, value) in k.Row(d))
                    {
                        foreach (var (qi, ci) in _t[d])
                        {
                            foreach (var (qj, cj) in _t[column])
                            {
                                kq[qi, qj] += ci * value * cj;
                            }
                        }
                    }
                }

                ConstraintGeometric((i, j, value) => kq[i, j] += value);
                for (var i = 0; i < _unknowns && _dead is not null; i++)
                {
                    if (_dead[i])
                    {
                        kq[i, i] += _holdStiffness;
                    }
                }

                StabilizeFreeRotations((i, j) => kq[i, j], (i, j, value) => kq[i, j] += value);
                return DenseLu.Solve(kq, rhs);
            }

            var symmetric = Symmetric(k);
            // Positiva definida: fatoração esparsa multifrontal, em paralelo (laje de 9 216 cascas, 2 passos: 109 → 24 s; a de
            // perfil, num núcleo só, não terminava o prédio de 8 pavimentos em 45 min). Com tolerância 100 vezes a do perfil,
            // só passa o que o perfil também aceitaria; o resto (perto da flambagem, pós-flambagem) segue pelo L·D·Lᵀ.
            return Cholesky.TryFactor(symmetric, out _, 1e-9)?.Solve(rhs) ?? SkylineLdl.Factor(symmetric).Solve(rhs);
        }

        /// <summary>Parte simétrica da tangente nas incógnitas (Tᵀ·K·T), com as rigidezes de apoio dos giros livres.</summary>
        private SparseMatrix Symmetric(SparseMatrix k)
        {
            var symmetric = new SparseMatrix(_unknowns);
            for (var i = 0; i < _unknowns && _dead is not null; i++)
            {
                if (_dead[i])
                {
                    symmetric[i, i] += _holdStiffness;
                }
            }

            ConstraintGeometric((i, j, value) =>
            {
                symmetric[i, j] += 0.5 * value;
                symmetric[j, i] += 0.5 * value;
            });
            foreach (var d in _free)
            {
                foreach (var (column, value) in k.Row(d))
                {
                    foreach (var (qi, ci) in _t[d])
                    {
                        foreach (var (qj, cj) in _t[column])
                        {
                            symmetric[qi, qj] += 0.5 * ci * value * cj;
                            symmetric[qj, qi] += 0.5 * ci * value * cj;
                        }
                    }
                }
            }

            StabilizeFreeRotations((i, j) => symmetric[i, j], (i, j, value) => symmetric[i, j] += value);
            return symmetric;
        }

        /// <summary>
        /// Giro de nó sem rigidez nenhuma (nó em que todas as barras chegam rotuladas): a direção de giro livre
        /// recebe uma rigidez fictícia, que não altera o resultado porque nenhum esforço chega a ela.
        /// </summary>
        private void StabilizeFreeRotations(Func<int, int, double> get, Action<int, int, double> add)
        {
            var inclined = _inclined.Select(n => n.Offset).ToHashSet();
            for (var node = 0; node < _nodes.Count; node++)
            {
                var a = Dof * node;
                if (inclined.Contains(a))
                {
                    continue;
                }

                var q = new[] { _unknown[a + 3], _unknown[a + 4], _unknown[a + 5] };
                if (q.All(x => x < 0))
                {
                    continue;
                }

                // Bloco 3 × 3 das rotações (parte simétrica); os giros que não são incógnita ficam desacoplados.
                var block = new double[3, 3];
                var largest = 0.0;
                for (var i = 0; i < 3; i++)
                {
                    for (var j = 0; j < 3; j++)
                    {
                        if (q[i] >= 0 && q[j] >= 0)
                        {
                            block[i, j] = 0.5 * (get(q[i], q[j]) + get(q[j], q[i]));
                            largest = Math.Max(largest, Math.Abs(block[i, j]));
                        }
                    }
                }

                if (largest == 0)
                {
                    foreach (var x in q.Where(x => x >= 0))
                    {
                        add(x, x, 1.0);
                    }

                    continue;
                }

                for (var i = 0; i < 3; i++)
                {
                    if (q[i] < 0)
                    {
                        block[i, i] = largest;
                    }
                }

                var (values, vectors) = JacobiEigen(block);
                for (var m = 0; m < 3; m++)
                {
                    if (Math.Abs(values[m]) > 1e-12 * largest)
                    {
                        continue;
                    }

                    for (var i = 0; i < 3; i++)
                    {
                        for (var j = 0; j < 3; j++)
                        {
                            if (q[i] >= 0 && q[j] >= 0)
                            {
                                add(q[i], q[j], largest * vectors[i, m] * vectors[j, m]);
                            }
                        }
                    }
                }
            }
        }

        /// <summary>Autovalores e autovetores (colunas) de uma matriz simétrica 3 × 3, por rotações de Jacobi.</summary>
        private static (double[] Values, double[,] Vectors) JacobiEigen(double[,] matrix)
        {
            var a = (double[,])matrix.Clone();
            var v = new double[,] { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };
            for (var sweep = 0; sweep < 50; sweep++)
            {
                var off = Math.Abs(a[0, 1]) + Math.Abs(a[0, 2]) + Math.Abs(a[1, 2]);
                if (off < 1e-300)
                {
                    break;
                }

                foreach (var (p, r) in new[] { (0, 1), (0, 2), (1, 2) })
                {
                    if (a[p, r] == 0)
                    {
                        continue;
                    }

                    var theta = (a[r, r] - a[p, p]) / (2 * a[p, r]);
                    var t = Math.Sign(theta == 0 ? 1 : theta) / (Math.Abs(theta) + Math.Sqrt(theta * theta + 1));
                    var c = 1 / Math.Sqrt(t * t + 1);
                    var sn = t * c;
                    for (var k = 0; k < 3; k++)
                    {
                        var akp = a[k, p];
                        var akr = a[k, r];
                        a[k, p] = c * akp - sn * akr;
                        a[k, r] = sn * akp + c * akr;
                    }

                    for (var k = 0; k < 3; k++)
                    {
                        var apk = a[p, k];
                        var ark = a[r, k];
                        a[p, k] = c * apk - sn * ark;
                        a[r, k] = sn * apk + c * ark;
                        var vkp = v[k, p];
                        var vkr = v[k, r];
                        v[k, p] = c * vkp - sn * vkr;
                        v[k, r] = sn * vkp + c * vkr;
                    }
                }
            }

            return (new[] { a[0, 0], a[1, 1], a[2, 2] }, v);
        }

        /// <summary>Soma um incremento aos deslocamentos livres; as rotações são compostas (giro em eixos fixos).</summary>
        public void Apply(double[] delta)
        {
            var spin = new double[_n];
            foreach (var d in _free)
            {
                foreach (var (q, c) in _t[d])
                {
                    spin[d] += c * delta[q];
                }

                _u[d] += spin[d];
            }

            if (_plane)
            {
                Enforce();
                return;
            }

            for (var node = 0; node < _nodes.Count; node++)
            {
                var a = Dof * node;
                var increment = new[] { spin[a + 3], spin[a + 4], spin[a + 5] };
                if (increment.Any(x => x != 0))
                {
                    _rotations[node] = Rotations.Multiply(Rotations.Exponential(increment), _rotations[node]);
                    Rotations.Logarithm(_rotations[node]).CopyTo(_u, a + 3);
                }
            }

            Enforce();
        }

        public void Commit()
        {
            foreach (var e in _elements)
            {
                e.Commit();
            }

            foreach (var sh in _shells)
            {
                sh.Commit();
            }

            for (var i = 0; i < _solids.Count; i++)
            {
                for (var g = 0; g < _solidTrial[i].Length && _solidActive[i]; g++)
                {
                    _solidTrial[i][g].CopyTo(_solidCommitted[i][g], 0);
                }

                if (_solidActive[i])
                {
                    SolidCreepOf(i)?.Commit();
                }
            }
        }

        public (double[] U, double[][,] Rotations) Save() => ((double[])_u.Clone(), (double[][,])_rotations.Clone());

        public void Restore((double[] U, double[][,] Rotations) saved)
        {
            _u = (double[])saved.U.Clone();
            _rotations = (double[][,])saved.Rotations.Clone();
        }

        /// <summary>
        /// Seção de uma barra de seção variável na fração t do comprimento: área, constante de torção, áreas de
        /// cisalhamento e Cw lineares; inércias pela lei da barra (raiz de ordem n linear), como na análise linear.
        /// </summary>
        private static Section SectionAt(Member m, double t)
        {
            if (m.SectionAtEnd is not { } b || t == 0)
            {
                return m.Section;
            }

            var a = m.Section;
            var n = (double)(int)m.InertiaVariation;
            double Linear(double x, double y) => x + (y - x) * t;
            double Root(double x, double y) => Math.Pow(Math.Pow(x, 1 / n) * (1 - t) + Math.Pow(y, 1 / n) * t, n);
            return new Section(
                $"{a.Name}@{t:0.###}", Linear(a.Area, b.Area), Root(a.InertiaY, b.InertiaY), Root(a.InertiaZ, b.InertiaZ),
                Linear(a.TorsionConstant, b.TorsionConstant), Linear(a.ShearAreaY, b.ShearAreaY), Linear(a.ShearAreaZ, b.ShearAreaZ),
                Linear(a.WarpingConstant, b.WarpingConstant));
        }

        /// <summary>Momentos de engastamento atuais das cargas no vão de um trecho de barra dividida.</summary>
        private (double Start, double End) Span(Element e)
        {
            if (!_staged)
            {
                var (a, b) = _spanReference.GetValueOrDefault(e);
                return (_lambda * a, _lambda * b);
            }

            var (sa, sb) = _spanBefore.GetValueOrDefault(e);
            var (ia, ib) = _spanStage.GetValueOrDefault(e);
            return (sa + _spanFraction * ia, sb + _spanFraction * ib);
        }

        public LargeDisplacementStep Collect(double[] inner, double lambda, int iterations)
        {
            var displacements = _nodes.Take(_modelNodes).ToDictionary(
                node => node.Id,
                node =>
                {
                    var a = Dof * _index[node.Id];
                    return new NodeDisplacement(node.Id, _u[a], _u[a + 1], _u[a + 2], _u[a + 3], _u[a + 4], _u[a + 5]);
                });
            // Força que os nós dependentes passam ao mestre (restrições): entra na reação do mestre.
            var transferred = new double[_n];
            var appliedNow = Applied();
            double Out(int d) => _restrained[d] ? 0.0 : inner[d] - lambda * appliedNow[d];
            foreach (var (master, slave, r0) in _rigid)
            {
                int m = Dof * master, a = Dof * slave;
                var g = new[] { Out(a), Out(a + 1), Out(a + 2) };
                var arm = new[] { r0[0] + _u[a] - _u[m], r0[1] + _u[a + 1] - _u[m + 1], r0[2] + _u[a + 2] - _u[m + 2] };
                for (var c = 0; c < 3; c++)
                {
                    transferred[m + c] += g[c];
                    transferred[m + 3 + c] += Out(a + 3 + c);
                }

                transferred[m + 3] += arm[1] * g[2] - arm[2] * g[1];
                transferred[m + 4] += arm[2] * g[0] - arm[0] * g[2];
                transferred[m + 5] += arm[0] * g[1] - arm[1] * g[0];
            }

            foreach (var (master, slave, r0) in _diaphragm)
            {
                int m = Dof * master, a = Dof * slave;
                double gx = Out(a), gy = Out(a + 1);
                transferred[m] += gx;
                transferred[m + 1] += gy;
                transferred[m + 5] += Out(a + 5) + (r0[0] + _u[a] - _u[m]) * gy - (r0[1] + _u[a + 1] - _u[m + 1]) * gx;
            }

            foreach (var (master, slave) in _equal)
            {
                transferred[master] += Out(slave);
            }

            var reactions = new Dictionary<int, SupportReaction>();
            foreach (var s in _model.Supports)
            {
                var a = Dof * _index[s.Node.Id];
                var r = new double[Dof];
                if (s.Axes is { } axes)
                {
                    // Reação nos eixos do apoio: componentes fixas pelo equilíbrio do nó, molas por −k·u.
                    for (var c = 0; c < Dof; c++)
                    {
                        var o = a + 3 * (c / 3);
                        var i = c % 3;
                        double Local(double[] v, double factor) =>
                            factor * (axes[i, 0] * v[o] + axes[i, 1] * v[o + 1] + axes[i, 2] * v[o + 2]);
                        r[c] = s.Fixes[c]
                            ? Local(inner, 1) - Local(appliedNow, lambda)
                            : -s.Springs[c] * Local(_u, 1);
                    }

                    reactions[s.Node.Id] = new SupportReaction(s.Node.Id, r[0], r[1], r[2], r[3], r[4], r[5]);
                    continue;
                }

                for (var c = 0; c < Dof; c++)
                {
                    var d = a + c;
                    r[c] = _supported[d] ? inner[d] - lambda * appliedNow[d] + transferred[d] : -_springs[d] * _u[d];
                }

                reactions[s.Node.Id] = new SupportReaction(s.Node.Id, r[0], r[1], r[2], r[3], r[4], r[5]);
            }

            return new LargeDisplacementStep(
                lambda, displacements, reactions,
                _elements.GroupBy(e => e.Member.Id).ToDictionary(
                    g => g.Key, g => new LargeDisplacementMember(g.First().Forces.Axial, g.First().Forces.MomentStart, g.Last().Forces.MomentEnd)),
                iterations)
            {
                Shells = _shells.ToDictionary(sh => sh.Shell.Id, sh => sh.Forces),
                Stations = _elements.Where(e => e.InnerNodes.Length > 0).GroupBy(e => e.Member.Id).ToDictionary(
                    g => g.Key,
                    g =>
                    {
                        var list = new List<LargeDisplacementStation>();
                        var x = 0.0;
                        double[] At(int node) => new[] { _u[Dof * node], _u[Dof * node + 1], _u[Dof * node + 2] };
                        foreach (var e in g)
                        {
                            var d = At(e.NodeA);
                            list.Add(new LargeDisplacementStation(x, e.Forces.Axial, e.Forces.MomentStart + Span(e).Start, d[0], d[1], d[2]));
                            x += e.Member.Length;
                        }

                        var tail = g.Last();
                        var end = At(tail.NodeB);
                        list.Add(new LargeDisplacementStation(x, tail.Forces.Axial, tail.Forces.MomentEnd + Span(tail).End, end[0], end[1], end[2]));
                        return (IReadOnlyList<LargeDisplacementStation>)list;
                    }),
                Solids = new Dictionary<int, SolidStress>(_solidStress),
            };
        }
    }

    private static void CheckScope(StructuralModel model, LoadCase loadCase)
    {
        if (loadCase.ShellTemperatures.Count + loadCase.SolidTemperatures.Count > 0 || model.Shells.Any(sh => sh.FoundationModulus > 0))
        {
            throw new NotSupportedException(
                "A análise de grandes deslocamentos não aceita temperatura em cascas e sólidos nem cascas sobre base elástica.");
        }

        foreach (var m in model.Members)
        {
            var offsets = m.OffsetAtStart != Vector3.Zero || m.OffsetAtEnd != Vector3.Zero;
            if (offsets && (m.Behavior == MemberBehavior.Truss || m.AxialLimit != AxialLimit.None))
            {
                throw new NotSupportedException(
                    $"Barra {m.Id}: na análise de grandes deslocamentos o trecho rígido vale para barras de pórtico sem limite de esforço normal.");
            }
        }
    }

    /// <summary>Barra corrotacional: treliça no espaço ou pórtico no plano XZ.</summary>
    private sealed class Element
    {
        private readonly int _a;
        private readonly int _b;
        private readonly double _l0;
        private readonly double _ea;
        private readonly double _ei;
        private readonly double _beta0;
        private double _alpha;
        private double _alphaTrial;

        private readonly int _nodeA;
        private readonly int _nodeB;

        // Trechos rígidos nas pontas (eixos globais, geometria inicial): acompanham o giro finito do nó.
        private readonly double[] _offA;
        private readonly double[] _offB;
        private readonly bool _hasOffsets;
        private readonly bool _plane;
        private readonly double[,] _axes0;
        private readonly double _gj;
        private readonly double _eiz;

        public Element(Member member, int a, int b, int nodeA, int nodeB, bool plane)
        {
            Member = member;
            _a = a;
            _b = b;
            _nodeA = nodeA;
            _nodeB = nodeB;
            _plane = plane;
            _axes0 = member.LocalAxes();
            _l0 = member.Length;
            var factors = member.Modifiers ?? new StiffnessModifiers();
            var (start, end) = (member.ConnectionAtStart, member.ConnectionAtEnd);
            if (member.Behavior == MemberBehavior.Truss)
            {
                // Treliça: só o esforço normal; as liberações de momento não se aplicam.
                (start, end) = (EndConnection.Rigid, EndConnection.Rigid);
            }

            // Molas das ligações em série com a barra: axial e torção direto; flexão pela condensação de cada ponta.
            static double Series(double bar, double first, double second)
            {
                if (first <= 0 || second <= 0)
                {
                    return 0;
                }

                return 1 / (1 / bar + (double.IsPositiveInfinity(first) ? 0 : 1 / first) + (double.IsPositiveInfinity(second) ? 0 : 1 / second));
            }

            static double[,] Bending(double ei, double length, double first, double second)
            {
                double[,] k = { { 4 * ei / length, 2 * ei / length }, { 2 * ei / length, 4 * ei / length } };
                foreach (var (index, spring) in new[] { (0, first), (1, second) })
                {
                    if (double.IsPositiveInfinity(spring))
                    {
                        continue;
                    }

                    // Mola c em série no grau de liberdade i: K' = K − K·eᵢ·eᵢᵀ·K/(c + Kᵢᵢ).
                    var column = new[] { k[0, index], k[1, index] };
                    var pivot = Math.Max(spring, 0) + k[index, index];
                    for (var i = 0; i < 2; i++)
                    {
                        for (var j = 0; j < 2; j++)
                        {
                            k[i, j] -= column[i] * column[j] / pivot;
                        }
                    }
                }

                return k;
            }

            _ea = _l0 * Series(factors.Axial * member.Material.ElasticModulus * member.Section.Area / _l0, start.Fx, end.Fx);
            _gj = _l0 * Series(Math.Max(factors.Torsion * member.Material.ShearModulus * member.Section.TorsionConstant, double.Epsilon) / _l0, start.Mx, end.Mx);
            _ei = factors.BendingY * member.Material.ElasticModulus * member.Section.InertiaY;
            _eiz = factors.BendingZ * member.Material.ElasticModulus * member.Section.InertiaZ;
            _kby = Bending(_ei, _l0, start.My, end.My);
            _kbz = Bending(_eiz, _l0, start.Mz, end.Mz);
            static bool Slides(EndConnection c) => !double.IsPositiveInfinity(c.Fy) || !double.IsPositiveInfinity(c.Fz);
            var sheared = member.Material.ShearModulus > 0 && (member.Section.ShearAreaY > 0 || member.Section.ShearAreaZ > 0);
            if (member.Behavior == MemberBehavior.Frame && (!member.IsPrismatic || sheared || Slides(start) || Slides(end)))
            {
                // Seção variável, deformação por cortante ou liberação de cortante: as rigidezes das deformações naturais (alongamento, torção
                // e rotações das pontas em relação à corda) são lidas da matriz local da análise linear, já com as
                // ligações. Com as translações transversais nulas nas duas pontas, são os próprios coeficientes dos
                // graus de liberdade de rotação e do axial.
                var stiffness = MemberMatrices.Stiffness(member);
                var local = MemberMatrices.ApplyConnections(
                    member, stiffness.GJ, MemberMatrices.LocalStiffness(stiffness), new double[MemberMatrices.Size]).K;
                // A matriz da análise linear já tem os fatores de rigidez (Modifiers): multiplicar de novo dava 0,16·EI com 0,4.
                _ea = local[6, 6] * _l0;
                _gj = local[9, 9] * _l0;
                _kby = new[,] { { local[4, 4], local[4, 10] }, { local[10, 4], local[10, 10] } };
                _kbz = new[,] { { local[5, 5], local[5, 11] }, { local[11, 5], local[11, 11] } };
            }
            _beta0 = Math.Atan2(member.EndPoint.Z - member.StartPoint.Z, member.EndPoint.X - member.StartPoint.X);
            _offA = new[] { member.OffsetAtStart.X, member.OffsetAtStart.Y, member.OffsetAtStart.Z };
            _offB = new[] { member.OffsetAtEnd.X, member.OffsetAtEnd.Y, member.OffsetAtEnd.Z };
            _hasOffsets = member.OffsetAtStart != Vector3.Zero || member.OffsetAtEnd != Vector3.Zero;
            // Sentido do z local em relação à normal à barra no plano XZ (giro de X para Z).
            _planeSign = Math.Sign(-Math.Sin(_beta0) * _axes0[2, 0] + Math.Cos(_beta0) * _axes0[2, 2]);
            if (_planeSign == 0)
            {
                _planeSign = 1;
            }
        }

        private readonly double[,] _kby;
        private readonly double[,] _kbz;
        private readonly double _planeSign;

        /// <summary>Curvatura natural com fator de carga 1 (gradiente de temperatura): α·ΔT' ao longo de y e de z locais.</summary>
        public double NaturalCurvatureY { get; set; }

        public double NaturalCurvatureZ { get; set; }

        public bool HasImposedDeformation => NaturalElongation != 0 || NaturalCurvatureY != 0 || NaturalCurvatureZ != 0;

        public IEnumerable<int> Dofs => Enumerable.Range(_a, 6).Concat(Enumerable.Range(_b, 6));

        public Member Member { get; }

        public LargeDisplacementMember Forces { get; private set; } = new(0, 0, 0);

        private bool _verticalSlack;

        private (double[] Natural, double[] Forces, double[,] Tangent)? _fiberBase;
        private (double Twist, double Torque, double Stiffness)? _torsionBase;

        /// <summary>Seção de fibras: substitui a rigidez elástica de flexão e axial pela resposta do material.</summary>
        public FiberLaw? Fibers { get; init; }

        public void Commit()
        {
            _alpha = _alphaTrial;
            Fibers?.Commit();
            _deformationCommitted = _deformationTrial;
            _forceCommitted = _forceTrial;
            if (Cable is not null && _verticalSlack)
            {
                throw new NotSupportedException(
                    $"Cabo na barra {Member.Id}: cabo vertical frouxo (a ponta de baixo ficou comprimida). Afaste as pontas ou use um comprimento indeformado menor.");
            }
        }

        // Fluência por intervalos: a lei da barra passa a ser Q = Q0 + s·K·(d − d0 − f·d_fl), com (Q0, d0) o estado do
        // início do intervalo, s = 1/(1 + χ·φ) e d_fl a deformação de fluência (e retração) do intervalo. Fora dos
        // intervalos s = 1 e a mesma forma continua valendo a partir do último estado confirmado.
        private double _creepScale = 1.0;
        private double[]? _referenceForce;
        private double[]? _referenceDeformation;
        private double[]? _creepDeformation;
        private double[] _deformationTrial = Array.Empty<double>();
        private double[] _forceTrial = Array.Empty<double>();
        private double[] _deformationCommitted = Array.Empty<double>();
        private double[] _forceCommitted = Array.Empty<double>();

        /// <summary>Fração (0 a 1) da deformação de fluência do intervalo já aplicada.</summary>
        public double CreepFraction { get; set; }

        /// <summary>Esforços naturais do último estado confirmado (N; ou N, M1, M2; ou os sete do pórtico espacial).</summary>
        public double[] NaturalForces => (double[])_forceCommitted.Clone();

        /// <summary>Deformação efetiva para a lei elástica: d − d0 − f·d_fl. Guarda d para a confirmação do passo.</summary>
        private double[] Effective(double[] deformation, bool record)
        {
            if (record)
            {
                _deformationTrial = (double[])deformation.Clone();
            }

            if (_referenceDeformation is null)
            {
                return deformation;
            }

            var effective = new double[deformation.Length];
            for (var i = 0; i < deformation.Length; i++)
            {
                effective[i] = deformation[i] - _referenceDeformation[i] - (_creepDeformation is null ? 0 : CreepFraction * _creepDeformation[i]);
            }

            return effective;
        }

        /// <summary>Esforços da lei com fluência a partir dos elásticos da deformação efetiva: Q0 + s·K·d_ef.</summary>
        private double[] Total(double[] elastic, bool record)
        {
            var total = new double[elastic.Length];
            for (var i = 0; i < elastic.Length; i++)
            {
                total[i] = (_referenceForce is null ? 0 : _referenceForce[i]) + _creepScale * elastic[i];
            }

            if (record)
            {
                _forceTrial = total;
            }

            return total;
        }

        /// <summary>Começa um intervalo de fluência a partir do último estado confirmado.</summary>
        public void BeginCreep(double scale, double[] creepDeformation)
        {
            _referenceForce = (double[])_forceCommitted.Clone();
            _referenceDeformation = (double[])_deformationCommitted.Clone();
            _creepScale = scale;
            _creepDeformation = creepDeformation;
            CreepFraction = 0;
        }

        /// <summary>Fim do intervalo: a lei volta ao módulo instantâneo, a partir do estado a que se chegou.</summary>
        public void EndCreep()
        {
            _referenceForce = (double[])_forceCommitted.Clone();
            _referenceDeformation = (double[])_deformationCommitted.Clone();
            _creepScale = 1.0;
            _creepDeformation = null;
            CreepFraction = 0;
        }

        public bool CanCreep => Cable is null && Member.AxialLimit == AxialLimit.None;

        /// <summary>
        /// Deformações naturais que um conjunto de esforços naturais produz na barra prismática (flexibilidade):
        /// L/EA no alongamento, L/GJ na torção e L/(6EI)·[2 −1; −1 2] nos giros das pontas. É o que a fluência
        /// multiplica pelo coeficiente φ.
        /// </summary>
        public double[] Flexibility(double[] forces)
        {
            var axial = _l0 / _ea;
            if (forces.Length == 1)
            {
                return new[] { axial * forces[0] };
            }

            var bending = _l0 / (6 * _ei);
            if (forces.Length == 3)
            {
                return new[] { axial * forces[0], bending * (2 * forces[1] - forces[2]), bending * (2 * forces[2] - forces[1]) };
            }

            var lateral = _l0 / (6 * _eiz);
            var twist = _l0 / _gj * forces[4];
            return new[]
            {
                axial * forces[0], -twist / 2, bending * (2 * forces[2] - forces[5]), lateral * (2 * forces[3] - forces[6]),
                twist / 2, bending * (2 * forces[5] - forces[2]), lateral * (2 * forces[6] - forces[3]),
            };
        }

        /// <summary>Fração do comprimento da barra do modelo que este trecho representa.</summary>
        public double Share { get; init; } = 1.0;

        /// <summary>Nós internos da barra dividida (índices na malha da análise), iguais em todos os trechos.</summary>
        public int[] InnerNodes { get; init; } = Array.Empty<int>();

        public int NodeA => _nodeA;

        public int NodeB => _nodeB;

        public double AxialStiffness => _ea / _l0;

        /// <summary>Falso = a barra não está na estrutura (construção em etapas).</summary>
        public bool Active { get; set; } = true;

        // Deformações naturais no instante em que a barra entrou: são a sua referência sem esforço.
        private double _birthStretch;
        private double _birthFirst;
        private double _birthSecond;
        private double[]? _birthLocal;

        /// <summary>Trecho rígido girado: R·o, com R do nó (no plano, o giro Ry em torno de Y).</summary>
        private double[] Turn(double[] offset, double[] u, int dof, double[,]? rotation)
        {
            if (offset[0] == 0 && offset[1] == 0 && offset[2] == 0)
            {
                return offset;
            }

            if (_plane || rotation is null)
            {
                double c = Math.Cos(u[dof + 4]), si = Math.Sin(u[dof + 4]);
                return new[] { c * offset[0] + si * offset[2], offset[1], -si * offset[0] + c * offset[2] };
            }

            var r = rotation;
            return new[]
            {
                r[0, 0] * offset[0] + r[0, 1] * offset[1] + r[0, 2] * offset[2],
                r[1, 0] * offset[0] + r[1, 1] * offset[1] + r[1, 2] * offset[2],
                r[2, 0] * offset[0] + r[2, 1] * offset[1] + r[2, 2] * offset[2],
            };
        }

        /// <summary>Corda atual entre as pontas da parte deformável (com os trechos rígidos girados).</summary>
        private double[] Chord(double[] u, double[][,]? rotations)
        {
            var a = Turn(_offA, u, _a, rotations?[_nodeA]);
            var b = Turn(_offB, u, _b, rotations?[_nodeB]);
            return new[]
            {
                (Member.End.X - Member.Start.X) + (u[_b] - u[_a]) + (b[0] - a[0]),
                (Member.End.Y - Member.Start.Y) + (u[_b + 1] - u[_a + 1]) + (b[1] - a[1]),
                (Member.End.Z - Member.Start.Z) + (u[_b + 2] - u[_a + 2]) + (b[2] - a[2]),
            };
        }

        /// <summary>A barra entra na estrutura sem esforço, na posição atual dos seus nós.</summary>
        public void Activate(double[] u, double[][,] rotations)
        {
            Active = true;
            _birthStretch = _birthFirst = _birthSecond = 0;
            _birthLocal = null;
            _referenceForce = _referenceDeformation = _creepDeformation = null;
            _creepScale = 1.0;
            _deformationTrial = _forceTrial = _deformationCommitted = _forceCommitted = Array.Empty<double>();
            if (Cable is not null)
            {
                return;
            }

            var chord = Chord(u, _plane ? null : rotations);
            double dx = chord[0], dy = chord[1], dz = chord[2];
            var l = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            _birthStretch = (l * l - _l0 * _l0) / (l + _l0);
            if (Member.Behavior == MemberBehavior.Truss)
            {
                return;
            }

            if (_plane)
            {
                var raw = Math.Atan2(dz, dx) - _beta0;
                var alpha = raw + 2 * Math.PI * Math.Round((_alpha - raw) / (2 * Math.PI));
                _alpha = _alphaTrial = alpha;
                _birthFirst = -u[_a + 4] - alpha;
                _birthSecond = -u[_b + 4] - alpha;
                return;
            }

            var position = new[]
            {
                Member.Start.X + u[_a], Member.Start.Y + u[_a + 1], Member.Start.Z + u[_a + 2],
                Member.End.X + u[_b], Member.End.Y + u[_b + 1], Member.End.Z + u[_b + 2],
            };
            _birthLocal = LocalDeformations(position, rotations[_nodeA], rotations[_nodeB]);
        }

        public void Assemble(double[] u, double[][,] rotations, SparseMatrix k, double[] f)
        {
            if (!Active)
            {
                // Fora da estrutura: sem esforço (os nós que ficam sem nenhum elemento são seguros na montagem).
                Forces = new LargeDisplacementMember(0, 0, 0);
                _alphaTrial = _alpha;
                return;
            }

            Foundation(u, k, f);
            if (Cable is null && Member.AxialLimit != AxialLimit.None && IsSlack(u))
            {
                // Barra de um só sentido com o esforço proibido: fora da estrutura neste estado. Fica uma rigidez
                // desprezível para um nó preso só por ela não virar mecanismo.
                Forces = new LargeDisplacementMember(0, 0, 0);
                _alphaTrial = _alpha;
                var tiny = 1e-10 * _ea / _l0;
                for (var c = 0; c < 3; c++)
                {
                    k[_a + c, _a + c] += tiny;
                    k[_b + c, _b + c] += tiny;
                    k[_a + c, _b + c] -= tiny;
                    k[_b + c, _a + c] -= tiny;
                }

                return;
            }

            if (Cable is not null)
            {
                Catenary(u, k, f);
            }
            else if (Member.Behavior == MemberBehavior.Truss)
            {
                Truss(u, k, f);
            }
            else if (!_plane)
            {
                SpaceFrame(u, rotations, k, f);
            }
            else
            {
                Frame(u, k, f);
            }
        }

        public CableElement? Cable { get; init; }

        private bool IsSlack(double[] u)
        {
            double dx = Member.End.X - Member.Start.X + u[_b] - u[_a];
            double dy = Member.End.Y - Member.Start.Y + u[_b + 1] - u[_a + 1];
            double dz = Member.End.Z - Member.Start.Z + u[_b + 2] - u[_a + 2];
            var l = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            var stretch = (l * l - _l0 * _l0) / (l + _l0) - LoadFactor * NaturalElongation - _birthStretch;
            return Member.AxialLimit == AxialLimit.TensionOnly ? stretch < 0 : stretch > 0;
        }

        /// <summary>
        /// Base elástica de Winkler em grandes deslocamentos: molas presas ao terreno, concentradas nos dois nós da
        /// barra (comprimento de influência de cada um), nas direções dos eixos locais iniciais. A base de um só
        /// lado só reage no nó que se desloca contra ela. Converge com a divisão da barra.
        /// </summary>
        private void Foundation(double[] u, SparseMatrix k, double[] f)
        {
            if (Member.Foundation is not { IsActive: true } foundation)
            {
                return;
            }

            var k0 = foundation.At(0);
            var k1 = foundation.At(1);
            foreach (var (offset, first, second) in new[] { (_a, 2.0, 1.0), (_b, 1.0, 2.0) })
            {
                for (var c = 0; c < 3; c++)
                {
                    var stiffness = _l0 / 6 * (first * k0[c] + second * k1[c]);
                    var local = _axes0[c, 0] * u[offset] + _axes0[c, 1] * u[offset + 1] + _axes0[c, 2] * u[offset + 2];
                    if (c == 2 && ((foundation.Contact == FoundationContact.BelowOnly && local > 0)
                        || (foundation.Contact == FoundationContact.AboveOnly && local < 0)))
                    {
                        continue;
                    }

                    for (var i = 0; i < 3; i++)
                    {
                        f[offset + i] += stiffness * _axes0[c, i] * local;
                        for (var j = 0; j < 3; j++)
                        {
                            k[offset + i, offset + j] += stiffness * _axes0[c, i] * _axes0[c, j];
                        }
                    }
                }
            }
        }

        /// <summary>Aumento do comprimento natural da barra com fator de carga 1 (temperatura uniforme, alongamento imposto).</summary>
        public double NaturalElongation { get; set; }

        public double LoadFactor { get; set; } = 1.0;

        private double _cableH;
        private double _cableV;

        /// <summary>
        /// Forças que os nós exercem sobre o cabo (I e J, 3 componentes cada) para as posições dadas: catenária
        /// elástica de Irvine (Cable Structures, 1981, cap. 1), com H e V da extremidade I obtidos por Newton das
        /// equações h(H, V) e v(H, V). O peso do cabo já está nas forças (soma vertical = peso).
        /// </summary>
        private double[] CableForces(double[] p, ref double hGuess, ref double vGuess, out double tension)
        {
            var cable = Cable!;
            double l0 = cable.UnstressedLength, w = cable.WeightPerLength, weight = w * l0;
            // v é o desnível para baixo de I para J (convenção de Irvine: z positivo para baixo).
            double dx = p[3] - p[0], dy = p[4] - p[1], v = p[2] - p[5];
            var h = Math.Sqrt(dx * dx + dy * dy);
            if (h < 1e-9 * l0)
            {
                throw new NotSupportedException($"Cabo na barra {Member.Id}: cabo vertical não é aceito (use uma barra de treliça).");
            }

            (double H, double V) Span(double hh, double vv)
            {
                var a = vv / hh;
                var b = (vv - weight) / hh;
                return (
                    hh * l0 / _ea + hh / w * (Math.Asinh(a) - Math.Asinh(b)),
                    weight * l0 / _ea * (vv / weight - 0.5) + hh / w * (Math.Sqrt(1 + a * a) - Math.Sqrt(1 + b * b)));
            }

            if (hGuess <= 0)
            {
                // Partida de Peyrot e Goulois (1979).
                var chord2 = l0 * l0 - v * v;
                var lambda = chord2 > h * h ? Math.Sqrt(3 * (chord2 / (h * h) - 1)) : 0.2;
                hGuess = w * h / (2 * lambda);
                vGuess = w / 2 * (l0 + v / Math.Tanh(lambda));
            }

            double hh0 = hGuess, vv0 = vGuess;
            for (var iteration = 0; ; iteration++)
            {
                var (sh, sv) = Span(hh0, vv0);
                double rh = h - sh, rv = v - sv;
                if (Math.Abs(rh) + Math.Abs(rv) < 1e-13 * l0)
                {
                    break;
                }

                // Sem convergência as forças não seriam as da catenária na posição atual: o estado não pode ser aceito.
                if (iteration >= 100)
                {
                    LocalConvergence.Fail($"catenária do cabo da barra {Member.Id} (erro de fechamento {Math.Abs(rh) + Math.Abs(rv):G3})");
                    break;
                }

                // Jacobiano exato das equações de Irvine.
                double qa = vv0 / hh0, qb = (vv0 - weight) / hh0;
                double ra = Math.Sqrt(1 + qa * qa), rb = Math.Sqrt(1 + qb * qb);
                var j11 = l0 / _ea + (Math.Asinh(qa) - Math.Asinh(qb) - qa / ra + qb / rb) / w;
                var j12 = (1 / ra - 1 / rb) / w;
                var j21 = j12;
                var j22 = l0 / _ea + (qa / ra - qb / rb) / w;
                var det = j11 * j22 - j12 * j21;
                var dH = (rh * j22 - j12 * rv) / det;
                var dV = (j11 * rv - j21 * rh) / det;
                // Passo amortecido: H continua positivo e o desequilíbrio não aumenta.
                var scale = 1.0;
                var current = Math.Abs(rh) + Math.Abs(rv);
                for (var cut = 0; cut < 40; cut++)
                {
                    if (hh0 + scale * dH > 0)
                    {
                        var (th, tv) = Span(hh0 + scale * dH, vv0 + scale * dV);
                        if (Math.Abs(h - th) + Math.Abs(v - tv) < current || cut == 39)
                        {
                            break;
                        }
                    }

                    scale /= 2;
                }

                hh0 += scale * dH;
                vv0 += scale * dV;
            }

            hGuess = hh0;
            vGuess = vv0;
            tension = Math.Sqrt(hh0 * hh0 + Math.Max(vv0 * vv0, (weight - vv0) * (weight - vv0)));
            double ex = dx / h, ey = dy / h;
            return new[] { -hh0 * ex, -hh0 * ey, vv0, hh0 * ex, hh0 * ey, weight - vv0 };
        }

        private void Catenary(double[] u, SparseMatrix k, double[] f)
        {
            var p = new[]
            {
                Member.Start.X + u[_a], Member.Start.Y + u[_a + 1], Member.Start.Z + u[_a + 2],
                Member.End.X + u[_b], Member.End.Y + u[_b + 1], Member.End.Z + u[_b + 2],
            };
            int[] map = { _a, _a + 1, _a + 2, _b, _b + 1, _b + 2 };
            if (Math.Sqrt(Math.Pow(p[3] - p[0], 2) + Math.Pow(p[4] - p[1], 2)) < 1e-2 * Cable!.UnstressedLength)
            {
                VerticalCable(p, map, k, f);
                return;
            }

            _verticalSlack = false;
            var force = CableForces(p, ref _cableH, ref _cableV, out var tension);
            Forces = new LargeDisplacementMember(tension, 0, 0);
            for (var i = 0; i < 6; i++)
            {
                f[map[i]] += force[i];
            }

            // Rigidez tangente por diferenças centrais (cada avaliação é uma solução 2 × 2).
            var step = 1e-6 * Cable!.UnstressedLength;
            for (var j = 0; j < 6; j++)
            {
                if (_plane && j % 3 == 1)
                {
                    continue;
                }

                var plus = (double[])p.Clone();
                var minus = (double[])p.Clone();
                plus[j] += step;
                minus[j] -= step;
                double h1 = _cableH, v1 = _cableV, h2 = _cableH, v2 = _cableV;
                var fp = CableForces(plus, ref h1, ref v1, out _);
                var fm = CableForces(minus, ref h2, ref v2, out _);
                for (var i = 0; i < 6; i++)
                {
                    k[map[i], map[j]] += (fp[i] - fm[i]) / (2 * step);
                }
            }
        }

        /// <summary>
        /// Cabo a prumo ou quase (desvio horizontal até 1% do comprimento): fio pendurado, esticado pelo próprio peso
        /// e pela força da ponta de baixo. O comprimento esticado é l0 + (T_b·l0 + w·l0²/2)/EA, de onde sai a tração
        /// na ponta de baixo, T_b; em cima a tração é T_b + w·l0. Com uma força horizontal H embaixo, a inclinação a
        /// uma altura s é H/(T_b + w·s), e o desvio é (H/w)·ln(1 + w·l0/T_b): daí a rigidez lateral.
        /// </summary>
        private double[] SteepCableForces(double[] p, out double bottom)
        {
            var cable = Cable!;
            double l0 = cable.UnstressedLength, w = cable.WeightPerLength, weight = w * l0;
            double dx = p[3] - p[0], dy = p[4] - p[1], drop = p[2] - p[5];
            var length = Math.Sqrt(dx * dx + dy * dy + drop * drop);
            bottom = _ea * (length - l0) / l0 - weight / 2;
            var lateral = w / Math.Log(1 + weight / Math.Max(bottom, 0.05 * weight));
            var vertical = bottom * Math.Abs(drop) / length;
            // Forças que os nós exercem sobre o cabo: o de cima segura T_b + peso; o de baixo puxa T_b para baixo.
            var upper = drop > 0 ? 0 : 3;
            var lower = 3 - upper;
            var force = new double[6];
            force[upper + 2] = vertical + weight;
            force[lower + 2] = -vertical;
            force[0] = -lateral * dx;
            force[1] = -lateral * dy;
            force[3] = lateral * dx;
            force[4] = lateral * dy;
            return force;
        }

        private void VerticalCable(double[] p, int[] map, SparseMatrix k, double[] f)
        {
            var force = SteepCableForces(p, out var bottom);
            // Durante as iterações a ponta de baixo pode ficar comprimida; só o estado convergido precisa estar esticado.
            _verticalSlack = bottom < 0;
            Forces = new LargeDisplacementMember(bottom + Cable!.WeightPerLength * Cable.UnstressedLength, 0, 0);
            for (var i = 0; i < 6; i++)
            {
                f[map[i]] += force[i];
            }

            var step = 1e-7 * Cable.UnstressedLength;
            for (var j = 0; j < 6; j++)
            {
                if (_plane && j % 3 == 1)
                {
                    continue;
                }

                var plus = (double[])p.Clone();
                var minus = (double[])p.Clone();
                plus[j] += step;
                minus[j] -= step;
                var fp = SteepCableForces(plus, out _);
                var fm = SteepCableForces(minus, out _);
                for (var i = 0; i < 6; i++)
                {
                    k[map[i], map[j]] += (fp[i] - fm[i]) / (2 * step);
                }
            }
        }

        private void Truss(double[] u, SparseMatrix k, double[] f)
        {
            var d = new[]
            {
                Member.End.X - Member.Start.X + u[_b] - u[_a],
                Member.End.Y - Member.Start.Y + u[_b + 1] - u[_a + 1],
                Member.End.Z - Member.Start.Z + u[_b + 2] - u[_a + 2],
            };
            var l = Math.Sqrt(d[0] * d[0] + d[1] * d[1] + d[2] * d[2]);
            var effective = Effective(new[] { (l * l - _l0 * _l0) / (l + _l0) - LoadFactor * NaturalElongation - _birthStretch }, true);
            var axial = Total(new[] { _ea * effective[0] / _l0 }, true)[0];
            Forces = new LargeDisplacementMember(axial, 0, 0);
            for (var i = 0; i < 3; i++)
            {
                var ni = d[i] / l;
                f[_a + i] -= axial * ni;
                f[_b + i] += axial * ni;
                for (var j = 0; j < 3; j++)
                {
                    var nj = d[j] / l;
                    var value = _creepScale * _ea / _l0 * ni * nj + axial / l * ((i == j ? 1.0 : 0.0) - ni * nj);
                    k[_a + i, _a + j] += value;
                    k[_b + i, _b + j] += value;
                    k[_a + i, _b + j] -= value;
                    k[_b + i, _a + j] -= value;
                }
            }
        }

        /// <summary>
        /// Barra de pórtico espacial corrotacional (Crisfield, vol. 2, cap. 17): o sistema da barra tem x na corda
        /// atual e y, z pela média das orientações dos dois nós; as rotações locais de cada nó em relação a esse
        /// sistema são pequenas e nelas valem as relações lineares da barra. A matriz que liga as deformações
        /// locais aos deslocamentos e giros dos nós e a rigidez tangente são obtidas por diferenças centrais, o que
        /// dispensa as expressões fechadas (longas) sem alterar o equilíbrio convergido.
        /// </summary>
        private void SpaceFrame(double[] u, double[][,] rotations, SparseMatrix k, double[] f)
        {
            var position = new double[6];
            position[0] = Member.Start.X + u[_a];
            position[1] = Member.Start.Y + u[_a + 1];
            position[2] = Member.Start.Z + u[_a + 2];
            position[3] = Member.End.X + u[_b];
            position[4] = Member.End.Y + u[_b + 1];
            position[5] = Member.End.Z + u[_b + 2];
            var r1 = rotations[_nodeA];
            var r2 = rotations[_nodeB];

            var force = InternalForce(position, r1, r2, out var local, record: true);
            Forces = new LargeDisplacementMember(local[0], local[2], -local[5]);
            int[] map = { _a, _a + 1, _a + 2, _a + 3, _a + 4, _a + 5, _b, _b + 1, _b + 2, _b + 3, _b + 4, _b + 5 };
            for (var i = 0; i < 12; i++)
            {
                f[map[i]] += force[i];
            }

            // Rigidez tangente por diferenças centrais da força interna.
            for (var j = 0; j < 12; j++)
            {
                var step = j % 6 < 3 ? 1e-6 * _l0 : 1e-6;
                var plus = Perturbed(position, r1, r2, j, step);
                var minus = Perturbed(position, r1, r2, j, -step);
                for (var i = 0; i < 12; i++)
                {
                    k[map[i], map[j]] += (plus[i] - minus[i]) / (2 * step);
                }
            }
        }

        private double[] Perturbed(double[] position, double[,] r1, double[,] r2, int dof, double step)
        {
            var (p, a, b) = Perturb(position, r1, r2, dof, step);
            return InternalForce(p, a, b, out _);
        }

        private static (double[] Position, double[,] R1, double[,] R2) Perturb(
            double[] position, double[,] r1, double[,] r2, int dof, double step)
        {
            var p = (double[])position.Clone();
            var node = dof / 6;
            var component = dof % 6;
            if (component < 3)
            {
                p[3 * node + component] += step;
                return (p, r1, r2);
            }

            var spin = new double[3];
            spin[component - 3] = step;
            var turn = Rotations.Exponential(spin);
            return node == 0 ? (p, Rotations.Multiply(turn, r1), r2) : (p, r1, Rotations.Multiply(turn, r2));
        }

        /// <summary>Força interna nos 12 graus de liberdade: Bᵀ·f_local, com B por diferenças centrais.</summary>
        private double[] InternalForce(double[] position, double[,] r1, double[,] r2, out double[] local, bool record = false)
        {
            var q = LocalDeformations(position, r1, r2);
            if (_birthLocal is not null)
            {
                for (var i = 0; i < q.Length; i++)
                {
                    q[i] -= _birthLocal[i];
                }
            }

            // Rotações naturais da barra curvada pelo gradiente: face +z mais quente arqueia para +z (giro −y no
            // início); face +y mais quente arqueia para +y (giro +z no início).
            var ny = -LoadFactor * NaturalCurvatureZ * _l0 / 2;
            var nz = LoadFactor * NaturalCurvatureY * _l0 / 2;
            var natural7 = Effective(new[] { q[0] - LoadFactor * NaturalElongation, q[1], q[2] - ny, q[3] - nz, q[4], q[5] + ny, q[6] + nz }, record);
            var axial = _ea * natural7[0] / _l0;
            var torque = _gj / _l0 * (natural7[4] - natural7[1]);
            if (Fibers is { HasTorsionLaw: true })
            {
                // Torção pela lei da seção; nas avaliações perturbadas, linearizada em torno do ponto da montagem.
                var twist = natural7[4] - natural7[1];
                if (record || _torsionBase is null)
                {
                    var (t0, k0) = Fibers.Torsion(twist, record);
                    _torsionBase = (twist, t0, k0);
                    torque = t0;
                }
                else
                {
                    var (x0, t0, k0) = _torsionBase.Value;
                    torque = t0 + k0 * (twist - x0);
                }
            }

            double y1 = natural7[2], y2 = natural7[5], z1 = natural7[3], z2 = natural7[6];
            local = Total(
                new[]
                {
                    axial,
                    -torque,
                    _kby[0, 0] * y1 + _kby[0, 1] * y2,
                    _kbz[0, 0] * z1 + _kbz[0, 1] * z2,
                    torque,
                    _kby[1, 0] * y1 + _kby[1, 1] * y2,
                    _kbz[1, 0] * z1 + _kbz[1, 1] * z2,
                },
                record);
            if (Fibers is not null)
            {
                // A resposta das fibras é calculada uma vez por montagem; nas avaliações perturbadas (rigidez tangente
                // por diferenças) entra linearizada em torno desse ponto, com a tangente do material.
                double[] natural = { natural7[0], y1, y2, z1, z2 };
                double[] ff;
                if (record || _fiberBase is null)
                {
                    var (f0, k0) = Fibers.Evaluate(natural[0], y1, y2, z1, z2, record);
                    _fiberBase = (natural, f0, k0);
                    ff = f0;
                }
                else
                {
                    var (n0, f0, k0) = _fiberBase.Value;
                    ff = (double[])f0.Clone();
                    for (var i = 0; i < 5; i++)
                    {
                        for (var j = 0; j < 5; j++)
                        {
                            ff[i] += k0[i, j] * (natural[j] - n0[j]);
                        }
                    }
                }

                local[0] = ff[0];
                local[2] = ff[1];
                local[5] = ff[2];
                if (Fibers.IsBiaxial)
                {
                    // Seção com fibras numa só direção: a flexão lateral continua elástica.
                    local[3] = ff[3];
                    local[6] = ff[4];
                }
            }

            var force = new double[12];
            for (var j = 0; j < 12; j++)
            {
                var step = j % 6 < 3 ? 1e-7 * _l0 : 1e-7;
                var (pp, ap, bp) = Perturb(position, r1, r2, j, step);
                var (pm, am, bm) = Perturb(position, r1, r2, j, -step);
                var plus = LocalDeformations(pp, ap, bp);
                var minus = LocalDeformations(pm, am, bm);
                for (var i = 0; i < 7; i++)
                {
                    force[j] += (plus[i] - minus[i]) / (2 * step) * local[i];
                }
            }

            return force;
        }

        /// <summary>Deformações locais: alongamento e rotações (x, y, z) de cada nó em relação ao sistema da barra.</summary>
        private double[] LocalDeformations(double[] p, double[,] r1, double[,] r2)
        {
            if (_hasOffsets)
            {
                // Pontas da parte deformável: nó mais o trecho rígido girado com o nó.
                var a = Turn(_offA, Array.Empty<double>(), 0, r1);
                var b = Turn(_offB, Array.Empty<double>(), 0, r2);
                p = new[] { p[0] + a[0], p[1] + a[1], p[2] + a[2], p[3] + b[0], p[4] + b[1], p[5] + b[2] };
            }

            double[] e1 = { p[3] - p[0], p[4] - p[1], p[5] - p[2] };
            var l = Math.Sqrt(e1[0] * e1[0] + e1[1] * e1[1] + e1[2] * e1[2]);
            for (var i = 0; i < 3; i++)
            {
                e1[i] /= l;
            }

            // Eixos do nó: rotação do nó aplicada aos eixos locais iniciais da barra.
            double[] Axis(double[,] r, int axis) => new[]
            {
                r[0, 0] * _axes0[axis, 0] + r[0, 1] * _axes0[axis, 1] + r[0, 2] * _axes0[axis, 2],
                r[1, 0] * _axes0[axis, 0] + r[1, 1] * _axes0[axis, 1] + r[1, 2] * _axes0[axis, 2],
                r[2, 0] * _axes0[axis, 0] + r[2, 1] * _axes0[axis, 1] + r[2, 2] * _axes0[axis, 2],
            };
            static double[] Cross(double[] a, double[] b) =>
                new[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] };
            static double Dot(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];

            var n1 = new[] { Axis(r1, 0), Axis(r1, 1), Axis(r1, 2) };
            var n2 = new[] { Axis(r2, 0), Axis(r2, 1), Axis(r2, 2) };
            double[] mean = { n1[1][0] + n2[1][0], n1[1][1] + n2[1][1], n1[1][2] + n2[1][2] };
            var e3 = Cross(e1, mean);
            var norm = Math.Sqrt(Dot(e3, e3));
            for (var i = 0; i < 3; i++)
            {
                e3[i] /= norm;
            }

            var e2 = Cross(e3, e1);
            // A parte antissimétrica de Eᵀ·N dá o seno da rotação local em cada eixo (Crisfield, eq. 17.19).
            double[] Local(double[][] n) => new[]
            {
                Math.Asin(Math.Clamp(0.5 * (Dot(e3, n[1]) - Dot(e2, n[2])), -1, 1)),
                Math.Asin(Math.Clamp(0.5 * (Dot(e1, n[2]) - Dot(e3, n[0])), -1, 1)),
                Math.Asin(Math.Clamp(0.5 * (Dot(e2, n[0]) - Dot(e1, n[1])), -1, 1)),
            };
            var t1 = Local(n1);
            var t2 = Local(n2);
            return new[] { (l * l - _l0 * _l0) / (l + _l0), t1[0], t1[1], t1[2], t2[0], t2[1], t2[2] };
        }

        private void Frame(double[] u, SparseMatrix k, double[] f)
        {
            // Graus de liberdade no plano: (Ux, Uz, θ) por nó, com θ = −Ry (giro de X para Z).
            int[] map = { _a, _a + 2, _a + 4, _b, _b + 2, _b + 4 };
            double[] sign = { 1, 1, -1, 1, 1, -1 };
            var chord = Chord(u, null);
            var dx = chord[0];
            var dz = chord[2];
            var l = Math.Sqrt(dx * dx + dz * dz);
            var c = dx / l;
            var s = dz / l;

            // Giro de corpo rígido da corda, acompanhado sem saltos de 2π a partir do último estado convergido.
            var raw = Math.Atan2(dz, dx) - _beta0;
            var alpha = raw + 2 * Math.PI * Math.Round((_alpha - raw) / (2 * Math.PI));
            _alphaTrial = alpha;

            var stretch = (l * l - _l0 * _l0) / (l + _l0) - LoadFactor * NaturalElongation - _birthStretch;
            // Gradiente com a face +z mais quente: a barra arqueia para +z (rotação natural positiva no início).
            var natural = _planeSign * LoadFactor * NaturalCurvatureZ * _l0 / 2;
            var natural3 = Effective(new[] { stretch, -u[_a + 4] - alpha - natural - _birthFirst, -u[_b + 4] - alpha + natural - _birthSecond }, true);
            stretch = natural3[0];
            var t1 = natural3[1];
            var t2 = natural3[2];
            var total3 = Total(new[] { _ea * stretch / _l0, _kby[0, 0] * t1 + _kby[0, 1] * t2, _kby[1, 0] * t1 + _kby[1, 1] * t2 }, true);
            var axial = total3[0];
            var m1 = total3[1];
            var m2 = total3[2];
            double[,] kl =
            {
                { _creepScale * _ea / _l0, 0, 0 },
                { 0, _creepScale * _kby[0, 0], _creepScale * _kby[0, 1] },
                { 0, _creepScale * _kby[1, 0], _creepScale * _kby[1, 1] },
            };
            if (Fibers is not null)
            {
                // Giro em torno do y local: −θ quando o z local coincide com a normal à barra no plano.
                var (ff, kf) = Fibers.Evaluate(stretch, -_planeSign * t1, -_planeSign * t2, 0, 0, record: true);
                axial = ff[0];
                m1 = -_planeSign * ff[1];
                m2 = -_planeSign * ff[2];
                double[] turn = { 1, -_planeSign, -_planeSign };
                for (var i = 0; i < 3; i++)
                {
                    for (var j = 0; j < 3; j++)
                    {
                        kl[i, j] = turn[i] * turn[j] * kf[i, j];
                    }
                }
            }

            // Momento fletor (convenção de My: positivo traciona a face −z local) nas duas extremidades, a partir dos
            // momentos de extremidade em θ (anti-horários): M(0) = −m1 e M(L) = m2.
            Forces = new LargeDisplacementMember(axial, -m1, m2);

            double[] r = { -c, -s, 0, c, s, 0 };
            double[] z = { s, -c, 0, -s, c, 0 };
            var b = new double[3, 6];
            for (var j = 0; j < 6; j++)
            {
                b[0, j] = r[j];
                b[1, j] = -z[j] / l;
                b[2, j] = -z[j] / l;
            }

            b[1, 2] += 1;
            b[2, 5] += 1;
            double[] q = { axial, m1, m2 };
            var fe = new double[6];
            var ke = new double[6, 6];
            for (var i = 0; i < 6; i++)
            {
                for (var p = 0; p < 3; p++)
                {
                    fe[i] += b[p, i] * q[p];
                }

                for (var j = 0; j < 6; j++)
                {
                    var value = axial / l * z[i] * z[j] + (m1 + m2) / (l * l) * (r[i] * z[j] + z[i] * r[j]);
                    for (var p = 0; p < 3; p++)
                    {
                        for (var w = 0; w < 3; w++)
                        {
                            value += b[p, i] * kl[p, w] * b[w, j];
                        }
                    }

                    ke[i, j] = value;
                }
            }

            if (_hasOffsets)
            {
                // Das pontas da parte deformável para os nós (θ = −Ry): u' = u + o(θ) − o0, com
                // ∂o'x/∂θ = −o'z e ∂o'z/∂θ = o'x; a 2ª derivada dá a parcela f·∂²o/∂θ² na rigidez.
                var j6 = new double[6, 6];
                var extra = new double[6, 6];
                foreach (var (offset, dof, at) in new[] { (_offA, _a, 0), (_offB, _b, 3) })
                {
                    var turned = Turn(offset, u, dof, null);
                    j6[at, at] = j6[at + 1, at + 1] = j6[at + 2, at + 2] = 1;
                    j6[at, at + 2] = -turned[2];
                    j6[at + 1, at + 2] = turned[0];
                    extra[at + 2, at + 2] = -fe[at] * turned[0] - fe[at + 1] * turned[2];
                }

                var fn = new double[6];
                var kn = new double[6, 6];
                for (var i = 0; i < 6; i++)
                {
                    for (var a = 0; a < 6; a++)
                    {
                        fn[i] += j6[a, i] * fe[a];
                    }
                }

                for (var i = 0; i < 6; i++)
                {
                    for (var j = 0; j < 6; j++)
                    {
                        var value = extra[i, j];
                        for (var a = 0; a < 6; a++)
                        {
                            for (var w = 0; w < 6; w++)
                            {
                                value += j6[a, i] * ke[a, w] * j6[w, j];
                            }
                        }

                        kn[i, j] = value;
                    }
                }

                fe = fn;
                ke = kn;
            }

            for (var i = 0; i < 6; i++)
            {
                f[map[i]] += sign[i] * fe[i];
                for (var j = 0; j < 6; j++)
                {
                    k[map[i], map[j]] += sign[i] * sign[j] * ke[i, j];
                }
            }
        }
    }
}

/// <summary>
/// Seção de fibras como lei das deformações naturais da barra corrotacional (alongamento e rotações das pontas em
/// relação à corda): elemento formulado em deslocamentos, com três seções de Gauss–Lobatto, deformação axial
/// constante e curvatura linear. Cada fibra guarda a sua história. Com as leis de torção e de cortante da seção
/// (<see cref="FiberSection.TorsionLaw"/>, <see cref="FiberSection.ShearLawZ"/>, <see cref="FiberSection.ShearLawY"/>),
/// a torção segue a lei com o giro por unidade de comprimento e o cortante entra como uma distorção γ uniforme no
/// elemento, em série com a flexão (θ = θ_flexão + γ): γ é achado por Newton a cada avaliação, com a condição de
/// equilíbrio M1 + M2 = L·V(γ), e condensado da tangente.
/// </summary>
internal sealed class FiberLaw
{
    private static readonly double[] Points = { -1, 0, 1 };
    private static readonly double[] Weights = { 1.0 / 3, 4.0 / 3, 1.0 / 3 };
    private readonly FiberSection _section;
    private readonly FiberSection[] _points;
    private readonly double _length;
    private readonly double[,] _virgin;
    private FiberState[][] _committed;
    private FiberState[][] _trial;

    public FiberLaw(FiberSection section, Member member)
    {
        _section = section;
        _length = member.Length;
        _points = section.ForPoints(_length);
        _virgin = section.Evaluate(0, 0, 0, null, null).Tangent;
        _committed = Enumerable.Range(0, 3).Select(_ => new FiberState[section.Fibers.Count]).ToArray();
        _trial = Enumerable.Range(0, 3).Select(_ => new FiberState[section.Fibers.Count]).ToArray();
    }

    public bool IsBiaxial => _section.IsBiaxial;

    // Estados das leis de torção e de cortante (z e y) e as distorções da última avaliação.
    private readonly FiberState[] _springCommitted = new FiberState[3];
    private readonly FiberState[] _springTrial = new FiberState[3];
    private readonly double[] _gamma = new double[2];

    public bool HasTorsionLaw => _section.TorsionLaw is not null;

    /// <summary>Momento de torção e rigidez (por unidade de giro relativo) para o giro relativo das pontas.</summary>
    public (double Torque, double Stiffness) Torsion(double twist, bool record)
    {
        var law = _section.TorsionLaw!;
        var (torque, tangent, state) = law.Evaluate(twist / _length, _springCommitted[0]);
        if (record)
        {
            _springTrial[0] = state;
        }

        return (torque, Math.Max(tangent, 1e-6 * law.InitialModulus) / _length);
    }

    /// <summary>
    /// Esforços conjugados de (alongamento, giro y no início, giro y no fim, giro z no início, giro z no fim) e a
    /// rigidez tangente 5 × 5, com o cortante não linear condensado (ver a descrição da classe).
    /// </summary>
    public (double[] Forces, double[,] Tangent) Evaluate(double stretch, double ya, double yb, double za, double zb, bool record, bool tangent = true)
    {
        var laws = new[] { _section.ShearLawZ, IsBiaxial ? _section.ShearLawY : null };
        if (laws.All(l => l is null))
        {
            return EvaluateFibers(stretch, ya, yb, za, zb, record, tangent);
        }

        // Pares de giros de cada plano: (1, 2) com a lei em z e (3, 4) com a lei em y.
        var pairs = new[] { (1, 2), (3, 4) };
        var gamma = (double[])_gamma.Clone();
        double[] f = Array.Empty<double>();
        double[,] k = new double[5, 5];
        var v = new double[2];
        var kv = new double[2];
        var states = new FiberState[2];
        for (var iteration = 0; iteration < 50; iteration++)
        {
            (f, k) = EvaluateFibers(stretch, ya - gamma[0], yb - gamma[0], za - gamma[1], zb - gamma[1], false, true);
            var h = new double[2];
            var dh = new double[2, 2];
            for (var p = 0; p < 2; p++)
            {
                if (laws[p] is not { } law)
                {
                    continue;
                }

                var (shear, slope, state) = law.Evaluate(gamma[p], _springCommitted[1 + p]);
                v[p] = shear;
                kv[p] = Math.Max(slope, 1e-6 * law.InitialModulus);
                states[p] = state;
                var (a, b) = pairs[p];
                h[p] = f[a] + f[b] - _length * shear;
                for (var q = 0; q < 2; q++)
                {
                    if (laws[q] is null)
                    {
                        continue;
                    }

                    var (c, d) = pairs[q];
                    dh[p, q] = -(k[a, c] + k[a, d] + k[b, c] + k[b, d]) - (p == q ? _length * kv[p] : 0);
                }
            }

            var scale = Math.Max(Math.Abs(f[1]) + Math.Abs(f[2]) + Math.Abs(f[3]) + Math.Abs(f[4]), 1e-9);
            if (Math.Abs(h[0]) + Math.Abs(h[1]) <= 1e-11 * scale && iteration > 0)
            {
                break;
            }

            // Sem convergência a distorção de cortante não equilibra M1 + M2 = L·V(γ): o estado não pode ser aceito.
            if (iteration == 49)
            {
                LocalConvergence.Fail($"cortante da barra de fibras (resíduo {Math.Abs(h[0]) + Math.Abs(h[1]):G3} contra {scale:G3})");
            }

            // Newton 2 × 2 (só nos planos com lei).
            if (laws[0] is not null && laws[1] is not null)
            {
                var det = dh[0, 0] * dh[1, 1] - dh[0, 1] * dh[1, 0];
                gamma[0] -= (dh[1, 1] * h[0] - dh[0, 1] * h[1]) / det;
                gamma[1] -= (-dh[1, 0] * h[0] + dh[0, 0] * h[1]) / det;
            }
            else
            {
                var p = laws[0] is not null ? 0 : 1;
                gamma[p] -= h[p] / dh[p, p];
            }
        }

        // Estado das fibras e das leis no ponto final.
        (f, k) = EvaluateFibers(stretch, ya - gamma[0], yb - gamma[0], za - gamma[1], zb - gamma[1], record, tangent);
        if (record)
        {
            gamma.CopyTo(_gamma, 0);
            for (var p = 0; p < 2; p++)
            {
                if (laws[p] is not null)
                {
                    _springTrial[1 + p] = states[p];
                }
            }
        }

        if (!tangent)
        {
            return (f, k);
        }

        // Condensação: K = Kf·(I − E·∂γ/∂x), com ∂γ/∂x = −(∂h/∂γ)⁻¹·∂h/∂x e ∂h/∂x = Eᵀ·Kf.
        var e = new double[5, 2];
        for (var p = 0; p < 2; p++)
        {
            if (laws[p] is not null)
            {
                e[pairs[p].Item1, p] = 1;
                e[pairs[p].Item2, p] = 1;
            }
        }

        var kgg = new double[2, 2];
        var kgx = new double[2, 5];
        for (var p = 0; p < 2; p++)
        {
            for (var q = 0; q < 2; q++)
            {
                for (var i = 0; i < 5; i++)
                {
                    for (var j = 0; j < 5; j++)
                    {
                        kgg[p, q] += e[i, p] * k[i, j] * e[j, q];
                    }
                }
            }

            kgg[p, p] += laws[p] is null ? 1 : _length * kv[p];
            for (var j = 0; j < 5; j++)
            {
                for (var i = 0; i < 5; i++)
                {
                    kgx[p, j] += e[i, p] * k[i, j];
                }
            }
        }

        var detg = kgg[0, 0] * kgg[1, 1] - kgg[0, 1] * kgg[1, 0];
        double[,] inv = { { kgg[1, 1] / detg, -kgg[0, 1] / detg }, { -kgg[1, 0] / detg, kgg[0, 0] / detg } };
        var condensed = (double[,])k.Clone();
        for (var i = 0; i < 5; i++)
        {
            for (var j = 0; j < 5; j++)
            {
                for (var p = 0; p < 2; p++)
                {
                    for (var q = 0; q < 2; q++)
                    {
                        // k·E·(EᵀkE + L·kv)⁻¹·Eᵀ·k
                        condensed[i, j] -= kgx[p, i] * inv[p, q] * kgx[q, j];
                    }
                }
            }
        }

        return (f, condensed);
    }

    // Fluência por fibra (método passo a passo explícito): deformação livre acumulada, acréscimo do intervalo e a
    // história das variações de tensão de cada fibra que flui.
    private double[][]? _free;
    private double[][]? _freeBase;
    private double[][]? _freeIncrement;
    private double[][] _stressTrial = Array.Empty<double[]>();
    private double[][] _stress = Array.Empty<double[]>();
    private double[][]? _recorded;
    private readonly List<(double Time, double[][] Change)> _history = new();

    /// <summary>Fração (0 a 1) do acréscimo de deformação livre do intervalo já aplicada.</summary>
    public double CreepFraction { get; set; }

    public bool HasCreepingFibers => _section.Fibers.Any(f => f.Material.Creeps);

    private double[][] NewArrays() => Enumerable.Range(0, 3).Select(_ => new double[_section.Fibers.Count]).ToArray();

    private double[]? Free(int g)
    {
        if (_free is null)
        {
            return null;
        }

        if (_freeIncrement is null)
        {
            return _free[g];
        }

        var value = new double[_section.Fibers.Count];
        for (var i = 0; i < value.Length; i++)
        {
            value[i] = _freeBase![g][i] + CreepFraction * _freeIncrement[g][i];
        }

        return value;
    }

    /// <summary>Registra a variação de tensão das fibras que fluem desde o último registro, com a idade dada.</summary>
    public void RecordStress(double time)
    {
        if (_stress.Length == 0)
        {
            return;
        }

        _recorded ??= NewArrays();
        var change = NewArrays();
        var any = false;
        for (var g = 0; g < 3; g++)
        {
            for (var i = 0; i < _section.Fibers.Count; i++)
            {
                if (!_section.Fibers[i].Material.Creeps)
                {
                    continue;
                }

                change[g][i] = _stress[g][i] - _recorded[g][i];
                _recorded[g][i] = _stress[g][i];
                any |= change[g][i] != 0;
            }
        }

        if (any)
        {
            _history.Add((time, change));
        }
    }

    /// <summary>
    /// Começa um intervalo: o acréscimo de deformação livre de cada fibra que flui é Σ Δσ_k·[φ(t_b, τ_k) − φ(t_a, τ_k)]/E
    /// mais a retração do intervalo.
    /// </summary>
    public void BeginCreep(TimeProperties properties, double from, double to)
    {
        _free ??= NewArrays();
        _freeBase = _free.Select(a => (double[])a.Clone()).ToArray();
        _freeIncrement = NewArrays();
        var shrinkage = properties.Shrinkage is { } sh ? sh(to) - sh(from) : 0.0;
        for (var i = 0; i < _section.Fibers.Count; i++)
        {
            var material = _section.Fibers[i].Material;
            if (!material.Creeps)
            {
                continue;
            }

            var modulus = material.InitialModulus;
            for (var g = 0; g < 3; g++)
            {
                var sum = 0.0;
                foreach (var (time, change) in _history)
                {
                    sum += change[g][i] * (properties.Creep(to, time) - properties.Creep(Math.Max(from, time), time));
                }

                _freeIncrement[g][i] = sum / modulus + shrinkage;
            }
        }

        CreepFraction = 0;
    }

    /// <summary>
    /// Corretor do intervalo (regra do ponto médio, Bažant, "Numerical determination of long-range stress history
    /// from strain history in concrete", Materials and Structures, 1972): a variação de tensão ocorrida dentro do
    /// intervalo, registrada com a idade do meio t_m, já flui até o fim dele, Δσ·φ(t_b, t_m)/E. O preditor explícito só
    /// conhece as variações anteriores; com o corretor o método passa de 1ª para 2ª ordem no passo de tempo.
    /// Devolve falso se não houve variação no intervalo.
    /// </summary>
    public bool BeginCorrection(TimeProperties properties, double from, double to)
    {
        var middle = (from + to) / 2;
        if (_history.Count == 0 || _history[^1].Time != middle)
        {
            return false;
        }

        var change = _history[^1].Change;
        _freeBase = _free!.Select(a => (double[])a.Clone()).ToArray();
        _freeIncrement = NewArrays();
        for (var i = 0; i < _section.Fibers.Count; i++)
        {
            var material = _section.Fibers[i].Material;
            if (!material.Creeps)
            {
                continue;
            }

            var factor = properties.Creep(to, middle) / material.InitialModulus;
            for (var g = 0; g < 3; g++)
            {
                _freeIncrement[g][i] = change[g][i] * factor;
            }
        }

        CreepFraction = 0;
        return true;
    }

    /// <summary>Fim do intervalo: o acréscimo passa a fazer parte da deformação livre e a redistribuição entra na história.</summary>
    public void EndCreep(double from, double to)
    {
        for (var g = 0; g < 3; g++)
        {
            for (var i = 0; i < _section.Fibers.Count; i++)
            {
                _free![g][i] = _freeBase![g][i] + _freeIncrement![g][i];
            }
        }

        _freeIncrement = null;
        _freeBase = null;
        CreepFraction = 0;
        RecordStress((from + to) / 2);
    }

    public void Commit()
    {
        for (var g = 0; g < 3; g++)
        {
            _trial[g].CopyTo(_committed[g], 0);
        }

        _springTrial.CopyTo(_springCommitted, 0);

        if (_stressTrial.Length > 0)
        {
            _stress = _stressTrial.Select(a => (double[])a.Clone()).ToArray();
        }
    }

    /// <summary>
    /// Esforços conjugados de (alongamento, giro y no início, giro y no fim, giro z no início, giro z no fim) e a
    /// rigidez tangente 5 × 5. Com <paramref name="record"/> o estado das fibras fica guardado para a confirmação
    /// do passo.
    /// </summary>
    private (double[] Forces, double[,] Tangent) EvaluateFibers(
        double stretch, double ya, double yb, double za, double zb, bool record, bool tangent = true)
    {
        var f = new double[5];
        var k = new double[5, 5];
        var scratch = record ? null : new FiberState[_section.Fibers.Count];
        for (var g = 0; g < 3; g++)
        {
            var xi = Points[g];
            double first = (3 * xi - 1) / _length, second = (3 * xi + 1) / _length;
            var b = new double[3, 5];
            b[0, 0] = 1 / _length;
            b[1, 1] = -first;
            b[1, 2] = -second;
            b[2, 3] = first;
            b[2, 4] = second;
            if (record && _stressTrial.Length == 0)
            {
                _stressTrial = NewArrays();
            }

            var (forces, d) = _points[g].Evaluate(
                stretch / _length, -first * ya - second * yb, first * za + second * zb, _committed[g], record ? _trial[g] : scratch,
                Free(g), record ? _stressTrial[g] : null);
            var weight = Weights[g] * _length / 2;
            for (var i = 0; i < 5; i++)
            {
                for (var r = 0; r < 3; r++)
                {
                    f[i] += weight * b[r, i] * forces[r];
                }

                if (!tangent)
                {
                    continue;
                }

                for (var j = 0; j < 5; j++)
                {
                    for (var r = 0; r < 3; r++)
                    {
                        for (var c = 0; c < 3; c++)
                        {
                            // Piso de rigidez (só na tangente): seção toda no patamar não deixa a matriz singular.
                            k[i, j] += weight * b[r, i] * (d[r, c] + 1e-6 * _virgin[r, c]) * b[c, j];
                        }
                    }
                }
            }
        }

        return (f, k);
    }
}

/// <summary>Rotações finitas: matriz de rotação a partir do vetor de rotação (fórmula de Rodrigues) e o inverso.</summary>
internal static class Rotations
{
    public static double[,] Identity() => new double[,] { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };

    public static double[,] Multiply(double[,] a, double[,] b)
    {
        var c = new double[3, 3];
        for (var i = 0; i < 3; i++)
        {
            for (var j = 0; j < 3; j++)
            {
                c[i, j] = a[i, 0] * b[0, j] + a[i, 1] * b[1, j] + a[i, 2] * b[2, j];
            }
        }

        return c;
    }

    public static double[,] Exponential(double[] v)
    {
        var angle = Math.Sqrt(v[0] * v[0] + v[1] * v[1] + v[2] * v[2]);
        var r = Identity();
        if (angle == 0)
        {
            return r;
        }

        double[,] s = { { 0, -v[2], v[1] }, { v[2], 0, -v[0] }, { -v[1], v[0], 0 } };
        var a = Math.Sin(angle) / angle;
        var b = (1 - Math.Cos(angle)) / (angle * angle);
        var s2 = Multiply(s, s);
        for (var i = 0; i < 3; i++)
        {
            for (var j = 0; j < 3; j++)
            {
                r[i, j] += a * s[i, j] + b * s2[i, j];
            }
        }

        return r;
    }

    /// <summary>Vetor de rotação (eixo × ângulo, ângulo entre 0 e π) de uma matriz de rotação.</summary>
    public static double[] Logarithm(double[,] r)
    {
        var cos = Math.Clamp((r[0, 0] + r[1, 1] + r[2, 2] - 1) / 2, -1, 1);
        double[] axis = { r[2, 1] - r[1, 2], r[0, 2] - r[2, 0], r[1, 0] - r[0, 1] };
        var norm = Math.Sqrt(axis[0] * axis[0] + axis[1] * axis[1] + axis[2] * axis[2]);
        // atan2 e não arco cosseno: perto de 0 o cosseno não guarda o ângulo (erro de 1e-16/ângulo).
        var angle = Math.Atan2(norm / 2, cos);
        if (norm < 1e-12)
        {
            if (angle < 1e-6)
            {
                return axis.Select(x => x / 2).ToArray();
            }

            // Ângulo de 180°: o eixo sai da diagonal de (R + I)/2.
            var d = new[] { Math.Sqrt(Math.Max(0, (r[0, 0] + 1) / 2)), Math.Sqrt(Math.Max(0, (r[1, 1] + 1) / 2)), Math.Sqrt(Math.Max(0, (r[2, 2] + 1) / 2)) };
            var largest = Array.IndexOf(d, d.Max());
            for (var i = 0; i < 3; i++)
            {
                if (i != largest && r[largest, i] + r[i, largest] < 0)
                {
                    d[i] = -d[i];
                }
            }

            return d.Select(x => x * angle).ToArray();
        }

        return axis.Select(x => x / norm * angle).ToArray();
    }
}

/// <summary>
/// Fluência de um sólido na análise de grandes deslocamentos, ponto a ponto (método passo a passo com corretor do ponto
/// médio, como nas fibras): deformação livre nas componentes de Green; a deformação elástica é a total menos a livre.
/// </summary>
internal sealed class SolidCreepState
{
    private readonly int _points;
    private double[][] _free;
    private double[][]? _base;
    private double[][]? _increment;
    private double[][] _committed;
    private double[][]? _recorded;
    private readonly List<(double Time, double[][] Change)> _history = new();

    public SolidCreepState(int points)
    {
        _points = points;
        _free = New();
        _committed = New();
        TrialStrain = New();
    }

    private double[][] New() => Enumerable.Range(0, _points).Select(_ => new double[6]).ToArray();

    /// <summary>Deformação de Green total de cada ponto no último estado avaliado.</summary>
    public double[][] TrialStrain { get; }

    public double CreepFraction { get; set; }

    public double[][] Free()
    {
        if (_increment is null)
        {
            return _free;
        }

        var value = New();
        for (var g = 0; g < _points; g++)
        {
            for (var r = 0; r < 6; r++)
            {
                value[g][r] = _base![g][r] + CreepFraction * _increment[g][r];
            }
        }

        return value;
    }

    public void Commit()
    {
        for (var g = 0; g < _points; g++)
        {
            TrialStrain[g].CopyTo(_committed[g], 0);
        }
    }

    public void RecordStress(double time)
    {
        _recorded ??= New();
        var change = New();
        var any = false;
        for (var g = 0; g < _points; g++)
        {
            for (var r = 0; r < 6; r++)
            {
                var elastic = _committed[g][r] - _free[g][r];
                change[g][r] = elastic - _recorded[g][r];
                _recorded[g][r] = elastic;
                any |= change[g][r] != 0;
            }
        }

        if (any)
        {
            _history.Add((time, change));
        }
    }

    public void BeginCreep(TimeProperties properties, double from, double to)
    {
        _base = _free.Select(a => (double[])a.Clone()).ToArray();
        _increment = New();
        var shrinkage = properties.Shrinkage is { } sh ? sh(to) - sh(from) : 0.0;
        foreach (var (time, change) in _history)
        {
            var coefficient = properties.Creep(to, time) - properties.Creep(Math.Max(from, time), time);
            for (var g = 0; g < _points; g++)
            {
                for (var r = 0; r < 6; r++)
                {
                    _increment[g][r] += coefficient * change[g][r];
                }
            }
        }

        for (var g = 0; g < _points; g++)
        {
            for (var r = 0; r < 3; r++)
            {
                _increment[g][r] += shrinkage;
            }
        }

        CreepFraction = 0;
    }

    public bool BeginCorrection(TimeProperties properties, double from, double to)
    {
        var middle = (from + to) / 2;
        if (_history.Count == 0 || _history[^1].Time != middle)
        {
            return false;
        }

        _base = _free.Select(a => (double[])a.Clone()).ToArray();
        var factor = properties.Creep(to, middle);
        _increment = _history[^1].Change.Select(a => a.Select(x => x * factor).ToArray()).ToArray();
        CreepFraction = 0;
        return true;
    }

    public void EndCreep(double from, double to)
    {
        for (var g = 0; g < _points; g++)
        {
            for (var r = 0; r < 6; r++)
            {
                _free[g][r] = _base![g][r] + _increment![g][r];
            }
        }

        _base = null;
        _increment = null;
        CreepFraction = 0;
        RecordStress((from + to) / 2);
    }
}
