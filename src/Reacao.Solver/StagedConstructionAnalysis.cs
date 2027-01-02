using Reacao.Core.Model;

namespace Reacao.Solver;

/// <summary>
/// Etapa de construção: barras que entram, barras que saem e cargas aplicadas na etapa (as cargas das etapas
/// anteriores continuam atuando).
/// </summary>
public sealed record ConstructionStage(string Name)
{
    public IReadOnlyList<Member> Add { get; init; } = Array.Empty<Member>();
    public IReadOnlyList<Member> Remove { get; init; } = Array.Empty<Member>();
    /// <summary>Cascas que entram nesta etapa (na análise linear e na de grandes deslocamentos; fora dela, até a etapa, não têm rigidez nem peso).</summary>
    public IReadOnlyList<ShellElement> AddShells { get; init; } = Array.Empty<ShellElement>();

    /// <summary>Cascas que saem nesta etapa (só na análise em etapas com grandes deslocamentos).</summary>
    public IReadOnlyList<ShellElement> RemoveShells { get; init; } = Array.Empty<ShellElement>();

    /// <summary>Sólidos que entram nesta etapa (só na análise em etapas com grandes deslocamentos).</summary>
    public IReadOnlyList<SolidElement> AddSolids { get; init; } = Array.Empty<SolidElement>();

    /// <summary>Sólidos que saem nesta etapa (só na análise em etapas com grandes deslocamentos).</summary>
    public IReadOnlyList<SolidElement> RemoveSolids { get; init; } = Array.Empty<SolidElement>();

    internal bool StagesSurfaces => AddShells.Count + RemoveShells.Count + AddSolids.Count + RemoveSolids.Count > 0;

    public LoadCase? Loads { get; init; }

    /// <summary>Instante da etapa (na mesma escala de tempo das funções de fluência), para a análise com fluência.</summary>
    public double Time { get; init; }
}

/// <summary>
/// Fluência e retração de uma barra ao longo do tempo. <paramref name="Creep"/>(t, t0) é o coeficiente de fluência
/// no instante t para tensão aplicada em t0 (zero para t = t0); a idade do concreto entra na própria função.
/// Os valores vêm da norma ou de ensaio — por exemplo, do anexo A da ABNT NBR 6118:2014 —; o motor não os calcula.
/// </summary>
public sealed record TimeProperties(Func<double, double, double> Creep)
{
    /// <summary>
    /// Coeficiente de fluência conferido a cada uso: o valor fornecido precisa ser finito e não negativo (a mesma
    /// regra para barras, cascas e sólidos; com ele 1/(1 + χ·φ) fica sempre definido).
    /// </summary>
    public Func<double, double, double> Creep { get; init; } = Checked(Creep);

    private static Func<double, double, double> Checked(Func<double, double, double> creep)
    {
        ArgumentNullException.ThrowIfNull(creep);
        return (t, t0) =>
        {
            var phi = creep(t, t0);
            if (!double.IsFinite(phi) || phi < 0)
            {
                throw new ArgumentException($"O coeficiente de fluência φ({t}, {t0}) = {phi} precisa ser finito e não negativo.");
            }

            return phi;
        };
    }

    /// <summary>Coeficiente de envelhecimento χ de Trost–Bažant: entre 0 e 1.</summary>
    internal static void CheckAging(double aging)
    {
        if (!(double.IsFinite(aging) && aging >= 0 && aging <= 1))
        {
            throw new ArgumentException($"O coeficiente de envelhecimento χ precisa estar entre 0 e 1 (recebeu {aging}).");
        }
    }

    /// <summary>Deformação de retração acumulada até o instante t (negativa = encurta); nulo = sem retração.</summary>
    public Func<double, double>? Shrinkage { get; init; }
}

/// <summary>Estado da estrutura num instante da construção com fluência.</summary>
public sealed record StagedCreepState(string Name, double Time, StagedCreepResult State);

/// <summary>
/// Estado acumulado da construção em etapas com fluência: soma dos incrementos elásticos das etapas e dos
/// incrementos de cada intervalo de tempo, com os esforços das barras corrigidos da deformação de fluência.
/// </summary>
public sealed class StagedCreepResult : IResultState
{
    private readonly IReadOnlyList<AnalysisResult> _parts;
    private readonly IReadOnlyDictionary<int, Dictionary<AnalysisResult, double>> _members;

    private readonly IReadOnlyDictionary<int, Dictionary<AnalysisResult, double>> _shells;
    private readonly IReadOnlyDictionary<int, Dictionary<AnalysisResult, double>> _solids;

    private readonly StructuralModel _model;
    private readonly IReadOnlyDictionary<int, Dictionary<AnalysisResult, double>> _curvatures;

    internal StagedCreepResult(
        IReadOnlyList<AnalysisResult> parts,
        IReadOnlyDictionary<int, Dictionary<AnalysisResult, double>> members,
        IReadOnlyDictionary<int, Dictionary<AnalysisResult, double>> shells,
        IReadOnlyDictionary<int, Dictionary<AnalysisResult, double>> solids,
        StructuralModel model,
        IReadOnlyDictionary<int, Dictionary<AnalysisResult, double>> curvatures)
    {
        _model = model;
        _curvatures = curvatures;
        _parts = parts;
        _members = members;
        _shells = shells;
        _solids = solids;
    }

    /// <summary>Tensões no centro de um sólido (eixos globais).</summary>
    public SolidStress Solid(int solidId)
    {
        var v = new double[6];
        foreach (var (result, factor) in _solids[solidId])
        {
            var d = result.Solid(solidId);
            Add(v, factor, d.Sx, d.Sy, d.Sz, d.Sxy, d.Syz, d.Szx);
        }

        return new SolidStress(solidId, v[0], v[1], v[2], v[3], v[4], v[5]);
    }

    /// <summary>
    /// Deslocamento de um ponto do eixo da barra, com a deformação de fluência e de retração ao longo dela (inclusive
    /// a da parcela de engastamento das cargas aplicadas no vão, que não mexe nos nós).
    /// </summary>
    public MemberPointDisplacement DeflectionAt(int memberId, double x)
    {
        var m = _model.GetMember(memberId);
        var terms = _curvatures.GetValueOrDefault(memberId) ?? new Dictionary<AnalysisResult, double>();
        InternalForces Effective(double t)
        {
            var v = new double[6];
            foreach (var (result, factor) in terms)
            {
                var d = result.InternalForcesAt(memberId, t);
                Add(v, factor, d.N, d.Vy, d.Vz, d.T, d.My, d.Mz);
            }

            return new InternalForces(t, v[0], v[1], v[2], v[3], v[4], v[5]);
        }

        return MemberDeflection.At(m, x, Displacement(m.Start.Id), Displacement(m.End.Id), Effective,
            breaks: terms.Keys.SelectMany(r => r.LoadBreakpoints(memberId)));
    }

    public NodeDisplacement Displacement(int nodeId)
    {
        var v = new double[6];
        foreach (var d in _parts.Select(p => p.Displacement(nodeId)))
        {
            Add(v, 1, d.Ux, d.Uy, d.Uz, d.Rx, d.Ry, d.Rz);
        }

        return new NodeDisplacement(nodeId, v[0], v[1], v[2], v[3], v[4], v[5]);
    }

    public SupportReaction Reaction(int nodeId)
    {
        var v = new double[6];
        foreach (var d in _parts.Select(p => p.Reaction(nodeId)))
        {
            Add(v, 1, d.Fx, d.Fy, d.Fz, d.Mx, d.My, d.Mz);
        }

        return new SupportReaction(nodeId, v[0], v[1], v[2], v[3], v[4], v[5]);
    }

    /// <summary>Esforços internos da barra na seção x; nulos para barra fora da estrutura.</summary>
    public InternalForces InternalForcesAt(int memberId, double x)
    {
        var v = new double[6];
        if (_members.TryGetValue(memberId, out var terms))
        {
            foreach (var (result, factor) in terms)
            {
                var d = result.InternalForcesAt(memberId, x);
                Add(v, factor, d.N, d.Vy, d.Vz, d.T, d.My, d.Mz);
            }
        }

        return new InternalForces(x, v[0], v[1], v[2], v[3], v[4], v[5]);
    }

    public ShellForces Shell(int shellId)
    {
        var v = new double[8];
        foreach (var (result, factor) in _shells[shellId])
        {
            var d = result.Shell(shellId);
            var values = new[] { d.Nx, d.Ny, d.Nxy, d.Mx, d.My, d.Mxy, d.Qx, d.Qy };
            for (var i = 0; i < 8; i++)
            {
                v[i] += factor * values[i];
            }
        }

        return new ShellForces(shellId, v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7]);
    }

    private static void Add(double[] v, double factor, params double[] values)
    {
        for (var i = 0; i < 6; i++)
        {
            v[i] += factor * values[i];
        }
    }
}

/// <summary>
/// Construção em etapas (análise incremental linear): cada etapa é resolvida na estrutura que existe naquele
/// momento e os resultados se acumulam. Uma barra entra sem esforço, na posição deformada dos seus nós; ao sair,
/// as forças que ela recebia dos nós passam para o resto da estrutura. Barras que nunca entraram não existem.
/// Referência: princípio da superposição aplicado por etapas (Martha, Métodos Básicos da Análise de Estruturas,
/// cap. 4); validado pelo Exemplo 1-027 do manual de verificação do SAP2000.
/// </summary>
public static class StagedConstructionAnalysis
{
    /// <summary>Devolve o estado acumulado ao fim de cada etapa.</summary>
    public static IReadOnlyList<CombinedResult> Run(
        StructuralModel model,
        IReadOnlyList<ConstructionStage> stages)
    {
        using var scope = AnalysisScope.Enter("construção em etapas");
        return RunCore(model, stages);
    }

    /// <summary>
    /// A mesma análise, com cancelamento e progresso: <paramref name="cancellationToken"/> é conferido entre passos e
    /// iterações (interrompe com <see cref="OperationCanceledException"/>) e <paramref name="progress"/> recebe o
    /// andamento (<see cref="AnalysisProgress"/>). O resultado é o mesmo da outra sobrecarga.
    /// </summary>
    public static IReadOnlyList<CombinedResult> Run(
        StructuralModel model,
        IReadOnlyList<ConstructionStage> stages,
        CancellationToken cancellationToken,
        IProgress<AnalysisProgress>? progress = null)
    {
        using var scope = AnalysisScope.Enter("construção em etapas", cancellationToken, progress);
        return RunCore(model, stages);
    }

    /// <summary>Corpo da análise (o contexto de cancelamento e progresso já está aberto).</summary>
    private static IReadOnlyList<CombinedResult> RunCore(StructuralModel model, IReadOnlyList<ConstructionStage> stages)
    {
        if (stages.Any(st => st.RemoveShells.Count + st.AddSolids.Count + st.RemoveSolids.Count > 0))
        {
            throw new NotSupportedException(
                "Na construção em etapas linear as cascas só entram (não saem) e os sólidos estão na estrutura desde o início; para os outros casos use LargeDisplacementAnalysis.RunStaged.");
        }

        var inactive = model.Members.Select(m => m.Id).ToHashSet();
        // Cascas citadas em alguma etapa ficam fora até a sua; as outras estão na estrutura desde o início.
        var shellsOut = stages.SelectMany(st => st.AddShells).Select(sh => sh.Id).ToHashSet();
        var parts = new List<(AnalysisResult, double, IReadOnlySet<int>)>();
        var results = new List<CombinedResult>();
        foreach (var stage in stages)
        {
            AnalysisScope.Step(results.Count, stages.Count);
            var before = new CombinedResult(stage.Name, parts.ToList(), new HashSet<int>(inactive), Array.Empty<Diagnostic>());
            var loadCase = new LoadCase(stage.Name, stage.Loads?.IncludeSelfWeight ?? false);
            if (stage.Loads is not null)
            {
                CopyLoads(stage.Loads, loadCase);
            }

            foreach (var m in stage.Remove)
            {
                if (inactive.Contains(m.Id))
                {
                    throw new ArgumentException($"A etapa \"{stage.Name}\" remove a barra {m.Id}, que não está na estrutura.");
                }

                // O que os nós entregavam à barra passa a carregar o resto da estrutura.
                var f = before.NodeForces(m.Id);
                loadCase.Add(new NodalLoad(m.Start, f[0], f[1], f[2], f[3], f[4], f[5]));
                loadCase.Add(new NodalLoad(m.End, f[6], f[7], f[8], f[9], f[10], f[11]));
                inactive.Add(m.Id);
            }

            foreach (var m in stage.Add)
            {
                inactive.Remove(m.Id);
            }

            foreach (var sh in stage.AddShells)
            {
                shellsOut.Remove(sh.Id);
            }

            var active = new HashSet<int>(inactive);
            var shellsNow = new HashSet<int>(shellsOut);
            var increment = LinearStaticAnalysis.RunOnce(
                model, loadCase, new LinearStaticAnalysis.SolveOptions
                {
                    Inactive = active,
                    InactiveShells = shellsNow,
                    ShellScale = shellsNow.ToDictionary(id => id, _ => 0.0),
                    ShellsWithoutSelfWeight = shellsNow,
                }, out _);
            parts.Add((increment, 1.0, active));
            results.Add(new CombinedResult(stage.Name, parts.ToList(), active, increment.Diagnostics));
        }

        return results;
    }

    /// <summary>
    /// Construção em etapas com fluência e retração. Cada etapa acontece no instante <see cref="ConstructionStage.Time"/>
    /// (incremento elástico na estrutura daquele momento); entre uma etapa e a seguinte, e da última até
    /// <paramref name="finalTime"/>, o tempo corre com o esquema estático e as cargas mantidos.
    /// </summary>
    /// <remarks>
    /// Método passo a passo com o módulo efetivo ajustado pela idade em cada intervalo (Bažant, ACI Journal, 1972;
    /// Ghali, Favre e Elbadry, Concrete Structures: Stresses and Deformations, 3ª ed., cap. 5): no intervalo de t_a a
    /// t_b, cada barra tem E/(1 + χ·φ(t_b, t_a)) e recebe a deformação imposta Σ Δσ_k·[φ(t_b, τ_k) − φ(t_a, τ_k)]/E de
    /// todas as variações de tensão anteriores, mais a retração do intervalo. As variações de tensão são as das
    /// etapas (aplicadas no instante da etapa) e as redistribuições de cada intervalo (tratadas, nos intervalos
    /// seguintes, como aplicadas no meio do intervalo em que ocorreram). Com <paramref name="intervals"/> maior que
    /// 1 cada intervalo é dividido, com passos menores no começo, e cada passo usa χ = 0,5 (regra do trapézio) em
    /// vez de <paramref name="aging"/>: o resultado converge com o número de passos e deixa de depender de χ. Barras sem propriedades (aço) não fluem. Uma barra
    /// que sai leva embora a sua história. Cascas e sólidos fluem do mesmo modo quando recebem propriedades
    /// (<paramref name="shellProperties"/> e <paramref name="solidProperties"/>); a retração deles é uma
    /// deformação livre igual em todas as direções do plano (cascas) ou do volume (sólidos).
    /// </remarks>
    public static IReadOnlyList<StagedCreepState> RunWithCreep(
        StructuralModel model,
        IReadOnlyList<ConstructionStage> stages,
        IReadOnlyDictionary<Member, TimeProperties> properties,
        double finalTime,
        double aging = 0.8,
        int intervals = 1,
        IReadOnlyDictionary<ShellElement, TimeProperties>? shellProperties = null,
        IReadOnlyDictionary<SolidElement, TimeProperties>? solidProperties = null)
    {
        using var scope = AnalysisScope.Enter("construção em etapas com fluência");
        return RunWithCreepCore(model, stages, properties, finalTime, aging, intervals, shellProperties, solidProperties);
    }

    /// <summary>
    /// A mesma análise, com cancelamento e progresso: <paramref name="cancellationToken"/> é conferido entre passos e
    /// iterações (interrompe com <see cref="OperationCanceledException"/>) e <paramref name="progress"/> recebe o
    /// andamento (<see cref="AnalysisProgress"/>). O resultado é o mesmo da outra sobrecarga.
    /// </summary>
    public static IReadOnlyList<StagedCreepState> RunWithCreep(
        StructuralModel model,
        IReadOnlyList<ConstructionStage> stages,
        IReadOnlyDictionary<Member, TimeProperties> properties,
        double finalTime,
        CancellationToken cancellationToken,
        IProgress<AnalysisProgress>? progress = null,
        double aging = 0.8,
        int intervals = 1,
        IReadOnlyDictionary<ShellElement, TimeProperties>? shellProperties = null,
        IReadOnlyDictionary<SolidElement, TimeProperties>? solidProperties = null)
    {
        using var scope = AnalysisScope.Enter("construção em etapas com fluência", cancellationToken, progress);
        return RunWithCreepCore(model, stages, properties, finalTime, aging, intervals, shellProperties, solidProperties);
    }

    /// <summary>Corpo da análise (o contexto de cancelamento e progresso já está aberto).</summary>
    private static IReadOnlyList<StagedCreepState> RunWithCreepCore(
        StructuralModel model,
        IReadOnlyList<ConstructionStage> stages,
        IReadOnlyDictionary<Member, TimeProperties> properties,
        double finalTime,
        double aging = 0.8,
        int intervals = 1,
        IReadOnlyDictionary<ShellElement, TimeProperties>? shellProperties = null,
        IReadOnlyDictionary<SolidElement, TimeProperties>? solidProperties = null)
    {
        TimeProperties.CheckAging(aging);
        if (model.Members.Any(m => m.AxialLimit != AxialLimit.None || m.Foundation is { Contact: not FoundationContact.Both })
            || model.Shells.Any(sh => sh.FoundationModulus > 0 && sh.FoundationContact != FoundationContact.Both))
        {
            throw new NotSupportedException("A construção em etapas com fluência não aceita barras de um só sentido nem base que descola.");
        }

        if (stages.Any(st => st.StagesSurfaces))
        {
            throw new NotSupportedException(
                "Na construção em etapas linear as cascas e os sólidos estão na estrutura desde o início; para fazê-los entrar e sair por etapa use LargeDisplacementAnalysis.RunStaged.");
        }

        if (intervals < 1 || stages.Count == 0 || finalTime < stages[^1].Time
            || Enumerable.Range(1, stages.Count - 1).Any(i => stages[i].Time < stages[i - 1].Time))
        {
            throw new ArgumentException("As etapas precisam estar em ordem de tempo e o instante final não pode ser anterior à última.");
        }

        var props = properties.ToDictionary(kv => kv.Key.Id, kv => kv.Value);
        var inactive = model.Members.Select(m => m.Id).ToHashSet();
        var parts = new List<AnalysisResult>();
        var totals = new Dictionary<int, Dictionary<AnalysisResult, double>>();
        // História de tensões de cada barra: instante, combinação de resultados que dá o diagrama e forças nos nós.
        var history = new Dictionary<int, List<(double Time, Dictionary<AnalysisResult, double> Terms, double[] Nodal)>>();
        var states = new List<StagedCreepState>();
        // Cascas e sólidos estão na estrutura desde o início; a história de cada um é guardada como a das barras.
        var areaProps = (shellProperties ?? new Dictionary<ShellElement, TimeProperties>()).ToDictionary(kv => kv.Key.Id, kv => kv.Value);
        var volumeProps = (solidProperties ?? new Dictionary<SolidElement, TimeProperties>()).ToDictionary(kv => kv.Key.Id, kv => kv.Value);
        var shellTotals = model.Shells.ToDictionary(sh => sh.Id, _ => new Dictionary<AnalysisResult, double>());
        var solidTotals = model.Solids.ToDictionary(so => so.Id, _ => new Dictionary<AnalysisResult, double>());
        var shellHistory = areaProps.Keys.ToDictionary(id => id, _ => new List<(double Time, Dictionary<AnalysisResult, double> Terms, double[] Nodal)>());
        var solidHistory = volumeProps.Keys.ToDictionary(id => id, _ => new List<(double Time, Dictionary<AnalysisResult, double> Terms, double[] Nodal)>());

        static void Accumulate(Dictionary<AnalysisResult, double> target, Dictionary<AnalysisResult, double> source, double factor)
        {
            foreach (var (result, value) in source)
            {
                target[result] = target.GetValueOrDefault(result) + factor * value;
            }
        }

        static Dictionary<int, Dictionary<AnalysisResult, double>> Clone(Dictionary<int, Dictionary<AnalysisResult, double>> source) =>
            source.ToDictionary(kv => kv.Key, kv => new Dictionary<AnalysisResult, double>(kv.Value));
        // Deformações acumuladas de cada barra, como combinação de resultados: deformação = Σ c·esforço/rigidez
        // original (para os deslocamentos ao longo da barra). Guardam também a fluência da parcela de engastamento.
        var curvatures = new Dictionary<int, Dictionary<AnalysisResult, double>>();
        var curvatureHistory = new Dictionary<int, List<(double Time, Dictionary<AnalysisResult, double> Full)>>();
        StagedCreepResult Snapshot() => new(parts.ToList(), Clone(totals), Clone(shellTotals), Clone(solidTotals), model, Clone(curvatures));

        for (var index = 0; index < stages.Count; index++)
        {
            var stage = stages[index];
            var loadCase = new LoadCase(stage.Name, stage.Loads?.IncludeSelfWeight ?? false)
            {
                SelfWeightFactor = stage.Loads?.SelfWeightFactor ?? 1.0,
            };
            var mechanical = new LoadCase(stage.Name, stage.Loads?.IncludeSelfWeight ?? false)
            {
                SelfWeightFactor = stage.Loads?.SelfWeightFactor ?? 1.0,
            };
            if (stage.Loads is { } loads)
            {
                CopyLoads(loads, loadCase);
                foreach (var l in loads.UniformLoads) mechanical.Add(l);
                foreach (var l in loads.DistributedLoads) mechanical.Add(l);
                foreach (var l in loads.PointLoads) mechanical.Add(l);
                foreach (var l in loads.PointMoments) mechanical.Add(l);
                foreach (var l in loads.DistributedMoments) mechanical.Add(l);
                foreach (var l in loads.ShellPressures) mechanical.Add(l);
                foreach (var l in loads.ShellPointLoads) mechanical.Add(l);
                foreach (var l in loads.ShellEdgeLoads) mechanical.Add(l);
            }

            foreach (var m in stage.Remove)
            {
                if (inactive.Contains(m.Id))
                {
                    throw new ArgumentException($"A etapa \"{stage.Name}\" remove a barra {m.Id}, que não está na estrutura.");
                }

                var f = new double[12];
                foreach (var (result, factor) in totals[m.Id])
                {
                    var nodal = result.NodeForces[m.Id];
                    for (var i = 0; i < 12; i++)
                    {
                        f[i] += factor * nodal[i];
                    }
                }

                loadCase.Add(new NodalLoad(m.Start, f[0], f[1], f[2], f[3], f[4], f[5]));
                loadCase.Add(new NodalLoad(m.End, f[6], f[7], f[8], f[9], f[10], f[11]));
                inactive.Add(m.Id);
                totals.Remove(m.Id);
                history.Remove(m.Id);
                curvatures.Remove(m.Id);
                curvatureHistory.Remove(m.Id);
            }

            foreach (var m in stage.Add)
            {
                inactive.Remove(m.Id);
                totals[m.Id] = new Dictionary<AnalysisResult, double>();
                history[m.Id] = new List<(double, Dictionary<AnalysisResult, double>, double[])>();
                curvatures[m.Id] = new Dictionary<AnalysisResult, double>();
                curvatureHistory[m.Id] = new List<(double, Dictionary<AnalysisResult, double>)>();
            }

            var active = new HashSet<int>(inactive);
            var increment = LinearStaticAnalysis.RunOnce(
                model, loadCase, new LinearStaticAnalysis.SolveOptions { Inactive = active }, out var snapshot);
            // Parcela de engastamento das cargas aplicadas ao longo das barras: não gera incompatibilidade nos nós
            // ao fluir, por isso fica fora da história de tensões.
            var hasSpanLoads = mechanical.IncludeSelfWeight || mechanical.UniformLoads.Count + mechanical.DistributedLoads.Count
                + mechanical.PointLoads.Count + mechanical.PointMoments.Count + mechanical.DistributedMoments.Count
                + mechanical.ShellPressures.Count + mechanical.ShellPointLoads.Count + mechanical.ShellEdgeLoads.Count > 0;
            var fixedEnd = hasSpanLoads
                ? LinearStaticAnalysis.RunOnce(
                    model, mechanical,
                    new LinearStaticAnalysis.SolveOptions { Inactive = active, Imposed = new double[snapshot.Independent.Length] }, out _)
                : null;
            parts.Add(increment);
            foreach (var m in model.Members.Where(m => !active.Contains(m.Id)))
            {
                totals[m.Id][increment] = totals[m.Id].GetValueOrDefault(increment) + 1;
                var terms = new Dictionary<AnalysisResult, double> { [increment] = 1 };
                var nodal = (double[])increment.NodeForces[m.Id].Clone();
                if (fixedEnd is not null)
                {
                    terms[fixedEnd] = -1;
                    var fixedNodal = fixedEnd.NodeForces[m.Id];
                    for (var i = 0; i < 12; i++)
                    {
                        nodal[i] -= fixedNodal[i];
                    }
                }

                history[m.Id].Add((stage.Time, terms, nodal));
                curvatures[m.Id][increment] = curvatures[m.Id].GetValueOrDefault(increment) + 1;
                curvatureHistory[m.Id].Add((stage.Time, new Dictionary<AnalysisResult, double> { [increment] = 1 }));
            }

            foreach (var id in shellTotals.Keys)
            {
                shellTotals[id][increment] = 1;
                if (shellHistory.TryGetValue(id, out var list))
                {
                    // K·u do elemento: as forças nos nós menos a parcela das cargas aplicadas nele.
                    var nodal = (double[])increment.ShellNodeForces[id].Clone();
                    if (fixedEnd is not null)
                    {
                        var fixedNodal = fixedEnd.ShellNodeForces[id];
                        for (var i = 0; i < nodal.Length; i++)
                        {
                            nodal[i] -= fixedNodal[i];
                        }
                    }

                    list.Add((stage.Time, new Dictionary<AnalysisResult, double> { [increment] = 1 }, nodal));
                }
            }

            foreach (var id in solidTotals.Keys)
            {
                solidTotals[id][increment] = 1;
                if (solidHistory.TryGetValue(id, out var list))
                {
                    list.Add((stage.Time, new Dictionary<AnalysisResult, double> { [increment] = 1 }, increment.SolidNodeForce!(id)));
                }
            }

            states.Add(new StagedCreepState(stage.Name, stage.Time, Snapshot()));

            // Tempo até a etapa seguinte (ou até o instante final).
            var end = index + 1 < stages.Count ? stages[index + 1].Time : finalTime;
            if (end <= stage.Time)
            {
                continue;
            }

            for (var part = 1; part <= intervals; part++)
            {
                double Instant(int k) => stage.Time + (end - stage.Time) * Math.Pow((double)k / intervals, 2);
                double ta = Instant(part - 1), tb = Instant(part);
                var reductions = new Dictionary<int, double>();
                foreach (var m in model.Members.Where(m => !active.Contains(m.Id) && props.ContainsKey(m.Id)))
                {
                    var phi = props[m.Id].Creep(tb, ta);
                    if (phi < 0)
                    {
                        throw new ArgumentException($"Barra {m.Id}: coeficiente de fluência negativo.");
                    }

                    reductions[m.Id] = 1 / (1 + (intervals > 1 ? 0.5 : aging) * phi);
                }

                var adjusted = CreepAnalysis.AdjustedModel(model, reductions);
                var load = new LoadCase($"{stage.Name}: fluência e retração até t = {tb:G6}");
                var nodalLoads = new Dictionary<int, double[]>();
                var imposed = new Dictionary<int, (Dictionary<AnalysisResult, double> Terms, double[] Nodal)>();
                foreach (var (id, reduction) in reductions)
                {
                    var member = model.GetMember(id);
                    var terms = new Dictionary<AnalysisResult, double>();
                    var nodal = new double[12];
                    foreach (var (time, stateTerms, stateNodal) in history[id])
                    {
                        var coefficient = reduction * (props[id].Creep(tb, time) - props[id].Creep(Math.Max(ta, time), time));
                        if (coefficient == 0)
                        {
                            continue;
                        }

                        Accumulate(terms, stateTerms, coefficient);
                        for (var i = 0; i < 12; i++)
                        {
                            nodal[i] += coefficient * stateNodal[i];
                        }
                    }

                    imposed[id] = (terms, nodal);
                    foreach (var (node, offset) in new[] { (member.Start, 0), (member.End, 6) })
                    {
                        if (!nodalLoads.TryGetValue(node.Id, out var sum))
                        {
                            nodalLoads[node.Id] = sum = new double[6];
                        }

                        for (var c = 0; c < 6; c++)
                        {
                            sum[c] += nodal[offset + c];
                        }
                    }

                    if (props[id].Shrinkage is { } shrinkage)
                    {
                        var strain = shrinkage(tb) - shrinkage(ta);
                        if (strain != 0)
                        {
                            load.Add(new MemberElongation(adjusted.GetMember(id), strain * member.Length));
                        }
                    }
                }

                // Cascas e sólidos: mesma conta, com a rigidez reduzida por fator na montagem.
                var chi = intervals > 1 ? 0.5 : aging;
                var shellScale = new Dictionary<int, double>();
                var solidScale = new Dictionary<int, double>();
                var areaImposed = new Dictionary<int, (Dictionary<AnalysisResult, double> Terms, double[] Nodal)>();
                var volumeImposed = new Dictionary<int, (Dictionary<AnalysisResult, double> Terms, double[] Nodal)>();
                void Impose(
                    int id, TimeProperties p, List<(double Time, Dictionary<AnalysisResult, double> Terms, double[] Nodal)> list,
                    IReadOnlyList<Node> nodes, int perNode, Dictionary<int, double> scales,
                    Dictionary<int, (Dictionary<AnalysisResult, double>, double[])> store)
                {
                    var reduction = 1 / (1 + chi * p.Creep(tb, ta));
                    scales[id] = reduction;
                    var terms = new Dictionary<AnalysisResult, double>();
                    var nodal = new double[perNode * nodes.Count];
                    foreach (var (time, stateTerms, stateNodal) in list)
                    {
                        var coefficient = reduction * (p.Creep(tb, time) - p.Creep(Math.Max(ta, time), time));
                        if (coefficient == 0)
                        {
                            continue;
                        }

                        Accumulate(terms, stateTerms, coefficient);
                        for (var i = 0; i < nodal.Length; i++)
                        {
                            nodal[i] += coefficient * stateNodal[i];
                        }
                    }

                    store[id] = (terms, nodal);
                    for (var n = 0; n < nodes.Count; n++)
                    {
                        if (!nodalLoads.TryGetValue(nodes[n].Id, out var sum))
                        {
                            nodalLoads[nodes[n].Id] = sum = new double[6];
                        }

                        for (var c = 0; c < perNode; c++)
                        {
                            sum[c] += nodal[perNode * n + c];
                        }
                    }
                }

                foreach (var (id, p) in areaProps)
                {
                    Impose(id, p, shellHistory[id], model.GetShell(id).Nodes, 6, shellScale, areaImposed);
                }

                foreach (var (id, p) in volumeProps)
                {
                    Impose(id, p, solidHistory[id], model.GetSolid(id).Nodes, 3, solidScale, volumeImposed);
                }

                foreach (var (id, f) in nodalLoads)
                {
                    load.Add(new NodalLoad(adjusted.GetNode(id), f[0], f[1], f[2], f[3], f[4], f[5]));
                }

                // Retração de cascas e sólidos no intervalo: deformação livre, com o módulo efetivo.
                double Shrink(TimeProperties p) => p.Shrinkage is { } shrinkage ? shrinkage(tb) - shrinkage(ta) : 0.0;
                var interval = LinearStaticAnalysis.RunOnce(
                    adjusted, load,
                    new LinearStaticAnalysis.SolveOptions
                    {
                        Inactive = active, ShellScale = shellScale, SolidScale = solidScale,
                        ShellFreeStrain = areaProps.ToDictionary(kv => kv.Key, kv => Shrink(kv.Value)),
                        SolidFreeStrain = volumeProps.ToDictionary(kv => kv.Key, kv => Shrink(kv.Value)),
                    },
                    out _);
                parts.Add(interval);
                foreach (var m in model.Members.Where(m => !active.Contains(m.Id)))
                {
                    // Variação de tensão do intervalo: K'·Δu menos a parcela da deformação de fluência imposta.
                    var terms = new Dictionary<AnalysisResult, double> { [interval] = 1 };
                    var nodal = (double[])interval.NodeForces[m.Id].Clone();
                    if (imposed.TryGetValue(m.Id, out var creep))
                    {
                        Accumulate(terms, creep.Terms, -1);
                        for (var i = 0; i < 12; i++)
                        {
                            nodal[i] -= creep.Nodal[i];
                        }
                    }

                    Accumulate(totals[m.Id], terms, 1);
                    history[m.Id].Add(((ta + tb) / 2, terms, nodal));

                    // Deformação do intervalo: variação de esforço com o módulo efetivo mais a fluência de toda a
                    // história (com a parcela de engastamento das cargas no vão).
                    var reduction = reductions.GetValueOrDefault(m.Id, 1.0);
                    Accumulate(curvatures[m.Id], terms, 1 / reduction);
                    if (props.TryGetValue(m.Id, out var p))
                    {
                        foreach (var (time, full) in curvatureHistory[m.Id])
                        {
                            Accumulate(curvatures[m.Id], full, p.Creep(tb, time) - p.Creep(Math.Max(ta, time), time));
                        }
                    }

                    curvatureHistory[m.Id].Add(((ta + tb) / 2, terms));
                }

                foreach (var id in shellTotals.Keys)
                {
                    var terms = new Dictionary<AnalysisResult, double> { [interval] = 1 };
                    if (areaImposed.TryGetValue(id, out var creep))
                    {
                        Accumulate(terms, creep.Terms, -1);
                        var nodal = (double[])interval.ShellNodeForces[id].Clone();
                        for (var i = 0; i < nodal.Length; i++)
                        {
                            nodal[i] -= creep.Nodal[i];
                        }

                        shellHistory[id].Add(((ta + tb) / 2, terms, nodal));
                    }

                    Accumulate(shellTotals[id], terms, 1);
                }

                foreach (var id in solidTotals.Keys)
                {
                    var terms = new Dictionary<AnalysisResult, double> { [interval] = 1 };
                    if (volumeImposed.TryGetValue(id, out var creep))
                    {
                        Accumulate(terms, creep.Terms, -1);
                        var nodal = interval.SolidNodeForce!(id);
                        for (var i = 0; i < nodal.Length; i++)
                        {
                            nodal[i] -= creep.Nodal[i];
                        }

                        solidHistory[id].Add(((ta + tb) / 2, terms, nodal));
                    }

                    Accumulate(solidTotals[id], terms, 1);
                }

                if (part == intervals)
                {
                    states.Add(new StagedCreepState($"{stage.Name}, até t = {tb:G6}", tb, Snapshot()));
                }
            }
        }

        return states;
    }

    private static void CopyLoads(LoadCase source, LoadCase target)
    {
        foreach (var l in source.NodalLoads) target.Add(l);
        foreach (var l in source.UniformLoads) target.Add(l);
        foreach (var l in source.DistributedLoads) target.Add(l);
        foreach (var l in source.PointLoads) target.Add(l);
        foreach (var l in source.PointMoments) target.Add(l);
        foreach (var l in source.DistributedMoments) target.Add(l);
        foreach (var l in source.TemperatureLoads) target.Add(l);
        foreach (var l in source.Elongations) target.Add(l);
        foreach (var l in source.SupportDisplacements) target.Add(l);
        foreach (var l in source.ShellPressures) target.Add(l);
        foreach (var l in source.ShellPointLoads) target.Add(l);
        foreach (var l in source.ShellEdgeLoads) target.Add(l);
        foreach (var l in source.ShellTemperatures) target.Add(l);
        foreach (var l in source.SolidFaceLoads) target.Add(l);
        foreach (var l in source.SolidPressures) target.Add(l);
        foreach (var l in source.SolidTemperatures) target.Add(l);
    }
}
