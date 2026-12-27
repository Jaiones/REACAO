using Reacao.Core.Model;

namespace Reacao.Solver;

/// <summary>Estado de resultados de um caso ou de uma combinação, com o que a envoltória precisa ler.</summary>
public interface IResultState
{
    NodeDisplacement Displacement(int nodeId);

    SupportReaction Reaction(int nodeId);

    InternalForces InternalForcesAt(int memberId, double x);

    ShellForces Shell(int shellId);

    /// <summary>Posições (m) da barra em que o carregamento muda: cargas concentradas e pontas de trecho carregado.</summary>
    IEnumerable<double> LoadBreakpoints(int memberId) => [];

    /// <summary>
    /// Comprimento deformável da barra no modelo calculado; nulo quando o estado não sabe. Pode diferir um pouco do
    /// comprimento no documento (imperfeição geométrica desloca os nós).
    /// </summary>
    double? MemberLength(int memberId) => null;
}

/// <summary>
/// Combinações de casos de carga por superposição: cada caso é resolvido uma vez (análise linear) e a combinação é a
/// soma dos resultados com os coeficientes. Os coeficientes são dados pelo usuário — por exemplo, γg, γq e ψ0 da
/// ABNT NBR 8681:2003, itens 5.1.3 e 5.1.4 —; o motor não fixa valores de norma. Um caso com comportamento não
/// linear (barra de um só sentido, base que descola) não pode ser superposto: a combinação avisa.
/// </summary>
public static class CombinationAnalysis
{
    public static CombinedResult Run(StructuralModel model, LoadCombination combination) =>
        Run(model, new[] { combination })[0];

    /// <summary>
    /// Combinação resolvida como um caso único, com as ações já majoradas, na análise linear com barras de um só
    /// sentido e base que descola. É a forma correta quando a estrutura tem esses comportamentos.
    /// </summary>
    public static AnalysisResult RunAsSingleCase(StructuralModel model, LoadCombination combination) =>
        LinearStaticAnalysis.Run(model, LoadCase.FromCombination(combination));

    /// <summary>
    /// Como o anterior, reaproveitando as fatorações de <paramref name="previous"/> (a combinação anterior do mesmo
    /// modelo, sem mudanças entre as duas): a resolução com um conjunto de barras desligadas já visto não fatora de novo.
    /// O resultado é o mesmo.
    /// </summary>
    public static AnalysisResult RunAsSingleCase(StructuralModel model, LoadCombination combination, AnalysisResult? previous) =>
        LinearStaticAnalysis.Run(model, LoadCase.FromCombination(combination), previous?.Active?.Factors);

    /// <summary>
    /// Como o anterior, com as fatorações guardadas em <paramref name="factors"/>, que pode ser o mesmo para todos os
    /// casos e combinações do modelo, também em paralelo.
    /// </summary>
    public static AnalysisResult RunAsSingleCase(StructuralModel model, LoadCombination combination, LinearStaticAnalysis.FactorCache factors) =>
        LinearStaticAnalysis.Run(model, LoadCase.FromCombination(combination), factors, out _, combination.Terms);

    /// <summary>
    /// Faz a combinação <paramref name="combination"/>, resolvida como caso único (tirantes, P-Delta), ler as cargas das
    /// barras de cada caso (montadas uma vez por modelo) em vez de guardar a sua cópia majorada: os esforços não mudam e a memória da
    /// combinação cai a ~1/10 (com muitas combinações, as cargas eram quase tudo o que ficava guardado). Não faz nada,
    /// e devolve falso, se houver barra em base elástica, cuja reação entra
    /// nas cargas guardadas.
    /// </summary>
    public static bool ShareCaseLoads(AnalysisResult combination, LoadCombination terms)
    {
        var model = combination.Model;
        combination.Pack();
        if (model.Members.Any(m => m.Foundation is not null))
            return false;
        var cases = CaseLoads.GetOrCreateValue(model);
        combination.ShareLoads(terms.Terms.Select(t =>
            ((IReadOnlyDictionary<int, LocalLoadSet>)cases.GetOrAdd(t.Case, c => LinearStaticAnalysis.BuildLocalLoads(model, c)), t.Factor)));
        return true;
    }

    // Cargas das barras de cada caso, montadas uma vez por modelo e lidas por todas as combinações dele.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<StructuralModel,
        System.Collections.Concurrent.ConcurrentDictionary<LoadCase, Dictionary<int, LocalLoadSet>>> CaseLoads = new();

    /// <summary>Combinação resolvida em 2ª ordem (P-Delta) como um caso único com as ações já majoradas.</summary>
    public static AnalysisResult RunSecondOrder(
        StructuralModel model, LoadCombination combination, double tolerance = 1e-9, int maxIterations = PDeltaAnalysis.DefaultMaxIterations) =>
        PDeltaAnalysis.Run(model, LoadCase.FromCombination(combination), tolerance, maxIterations);

    /// <summary>
    /// Efeito construtivo numa combinação resolvida em 2ª ordem: soma ao P-Delta do prédio pronto, em cada caso montado em
    /// etapas, a diferença de 1ª ordem entre a carga por pavimento e a carga de uma vez. A diferença não tem carga externa
    /// (as duas parcelas têm a mesma), só o encurtamento dos pilares que a obra já compensou.
    /// shortcut: a diferença não leva 2ª ordem; levá-la pede a rigidez geométrica de cada etapa.
    /// </summary>
    public static CombinedResult AddConstructionSequence(AnalysisResult secondOrder, LoadCombination combination,
        IReadOnlyDictionary<LoadCase, AnalysisResult> atOnce, IReadOnlyDictionary<LoadCase, CombinedResult> staged)
    {
        var none = new HashSet<int>();
        var parts = new List<(AnalysisResult, double, IReadOnlySet<int>)> { (secondOrder, 1, none) };
        var groups = new List<int> { 0 };
        foreach (var (loadCase, factor) in combination.Terms.Where(t => staged.ContainsKey(t.Case)))
        {
            var group = groups[^1] + 1;
            foreach (var (r, f, off, _) in staged[loadCase].Parts)
            {
                parts.Add((r, factor * f, off));
                groups.Add(group);
            }

            parts.Add((atOnce[loadCase], -factor, none));
            groups.Add(group + 1);
        }

        return new CombinedResult(combination.Name, parts, none, secondOrder.Diagnostics, groups);
    }

    /// <summary>
    /// Várias combinações, resolvendo cada caso de carga uma só vez. Os casos já calculados neste mesmo modelo podem vir
    /// em <paramref name="cases"/>; só os que faltam são resolvidos. Os casos montados em etapas (efeito construtivo,
    /// <see cref="ConstructionSequence"/>) vêm em <paramref name="staged"/> e entram com os seus incrementos.
    /// </summary>
    public static IReadOnlyList<CombinedResult> Run(StructuralModel model, IReadOnlyList<LoadCombination> combinations,
        IReadOnlyDictionary<LoadCase, AnalysisResult>? cases = null, IReadOnlyDictionary<LoadCase, CombinedResult>? staged = null)
    {
        var solved = new Dictionary<LoadCase, AnalysisResult>(cases ?? new Dictionary<LoadCase, AnalysisResult>(), ReferenceEqualityComparer.Instance);
        var none = new HashSet<int>();
        var results = new List<CombinedResult>();
        foreach (var combination in combinations)
        {
            if (combination.Terms.Count == 0)
            {
                throw new ArgumentException($"A combinação \"{combination.Name}\" não tem casos de carga.");
            }

            var parts = new List<(AnalysisResult, double, IReadOnlySet<int>)>();
            var groups = new List<int>();
            var term = 0;
            var notes = new List<Diagnostic>();
            foreach (var (loadCase, factor) in combination.Terms)
            {
                // Caso montado em etapas (efeito construtivo): entram os incrementos dele, como sequência própria.
                if (staged is not null && staged.TryGetValue(loadCase, out var sequence))
                {
                    foreach (var (r, f, off, _) in sequence.Parts)
                    {
                        parts.Add((r, factor * f, off));
                        groups.Add(term);
                    }

                    term++;
                    continue;
                }

                if (!solved.TryGetValue(loadCase, out var result))
                {
                    solved[loadCase] = result = LinearStaticAnalysis.Run(model, loadCase);
                }

                if (result.Diagnostics.Any(n => n.Code is "ANALISE_NAO_LINEAR" or "PDELTA_NAO_SOMAVEL"))
                {
                    notes.Add(Diagnostic.Create(
                        "COMBINACAO_APROXIMADA",
                        $"O caso \"{loadCase.Name}\" teve comportamento não linear: a superposição na combinação \"{combination.Name}\" é só aproximada. Monte um caso de carga único com as ações já majoradas.",
                        ("caso", loadCase.Name),
                        ("combinacao", combination.Name)));
                }

                parts.Add((result, factor, none));
                groups.Add(term++);
            }

            results.Add(new CombinedResult(combination.Name, parts, none, notes, groups));
        }

        return results;
    }
}

/// <summary>
/// Envoltória de vários estados (casos ou combinações): maior e menor valor de cada grandeza, com o nome do estado
/// que os produz. Os extremos são tomados componente a componente e não são simultâneos entre si.
/// </summary>
public sealed class ResultEnvelope
{
    private readonly IReadOnlyList<(string Name, IResultState State)> _states;

    public ResultEnvelope(IEnumerable<(string Name, IResultState State)> states)
    {
        _states = states.ToList();
        if (_states.Count == 0)
        {
            throw new ArgumentException("A envoltória precisa de pelo menos um estado.", nameof(states));
        }
    }

    public ResultEnvelope(IEnumerable<CombinedResult> combinations)
        : this(combinations.Select(c => (c.Name, (IResultState)c)))
    {
    }

    /// <summary>Maior e menor valor de uma grandeza qualquer, com o estado em que acontecem.</summary>
    public (double Max, string MaxState, double Min, string MinState) Extremes(Func<IResultState, double> quantity)
    {
        double max = double.NegativeInfinity, min = double.PositiveInfinity;
        string maxState = string.Empty, minState = string.Empty;
        foreach (var (name, state) in _states)
        {
            var value = quantity(state);
            if (value > max)
            {
                (max, maxState) = (value, name);
            }

            if (value < min)
            {
                (min, minState) = (value, name);
            }
        }

        return (max, maxState, min, minState);
    }

    private (double[] Max, double[] Min) Componentwise(Func<IResultState, double[]> values)
    {
        double[]? max = null, min = null;
        foreach (var (_, state) in _states)
        {
            var v = values(state);
            max ??= (double[])v.Clone();
            min ??= (double[])v.Clone();
            for (var i = 0; i < v.Length; i++)
            {
                max[i] = Math.Max(max[i], v[i]);
                min[i] = Math.Min(min[i], v[i]);
            }
        }

        return (max!, min!);
    }

    public (NodeDisplacement Max, NodeDisplacement Min) Displacement(int nodeId)
    {
        var (a, b) = Componentwise(s =>
        {
            var d = s.Displacement(nodeId);
            return new[] { d.Ux, d.Uy, d.Uz, d.Rx, d.Ry, d.Rz };
        });
        return (new(nodeId, a[0], a[1], a[2], a[3], a[4], a[5]), new(nodeId, b[0], b[1], b[2], b[3], b[4], b[5]));
    }

    public (SupportReaction Max, SupportReaction Min) Reaction(int nodeId)
    {
        var (a, b) = Componentwise(s =>
        {
            var d = s.Reaction(nodeId);
            return new[] { d.Fx, d.Fy, d.Fz, d.Mx, d.My, d.Mz };
        });
        return (new(nodeId, a[0], a[1], a[2], a[3], a[4], a[5]), new(nodeId, b[0], b[1], b[2], b[3], b[4], b[5]));
    }

    /// <summary>Posições em que o carregamento da barra muda em algum dos estados.</summary>
    public IEnumerable<double> LoadBreakpoints(int memberId) => _states.SelectMany(s => s.State.LoadBreakpoints(memberId));

    public (InternalForces Max, InternalForces Min) InternalForcesAt(int memberId, double x)
    {
        var (a, b) = Componentwise(s =>
        {
            var d = s.InternalForcesAt(memberId, x);
            return new[] { d.N, d.Vy, d.Vz, d.T, d.My, d.Mz };
        });
        return (new(x, a[0], a[1], a[2], a[3], a[4], a[5]), new(x, b[0], b[1], b[2], b[3], b[4], b[5]));
    }

    public (ShellForces Max, ShellForces Min) Shell(int shellId)
    {
        var (a, b) = Componentwise(s =>
        {
            var d = s.Shell(shellId);
            return new[] { d.Nx, d.Ny, d.Nxy, d.Mx, d.My, d.Mxy, d.Qx, d.Qy };
        });
        return (
            new(shellId, a[0], a[1], a[2], a[3], a[4], a[5], a[6], a[7]),
            new(shellId, b[0], b[1], b[2], b[3], b[4], b[5], b[6], b[7]));
    }
}

/// <summary>
/// Massa a partir das cargas: as cargas verticais para baixo dos casos dados (com os seus coeficientes, por exemplo
/// g + ψ2·q) viram massas nos nós, m = F/g. Usa as cargas nodais equivalentes de cada caso (cargas em barras e em
/// cascas já levadas aos nós). Cargas para cima e momentos são ignorados.
/// </summary>
public static class MassSource
{
    /// <param name="gravity">Aceleração da gravidade na unidade do modelo (9,80665 em m/s²).</param>
    public static IReadOnlyList<NodalMass> FromLoads(
        StructuralModel model, IEnumerable<(LoadCase Case, double Factor)> loads, double gravity)
    {
        if (gravity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(gravity));
        }

        var weight = new Dictionary<int, double>();
        foreach (var (loadCase, factor) in loads)
        {
            LinearStaticAnalysis.RunOnce(model, loadCase, new LinearStaticAnalysis.SolveOptions(), out var snapshot);
            for (var i = 0; i < snapshot.Nodes.Count; i++)
            {
                var fz = snapshot.NodalLoad[6 * i + 2];
                if (fz != 0)
                {
                    var id = snapshot.Nodes[i].Id;
                    weight[id] = weight.GetValueOrDefault(id) - factor * fz;
                }
            }
        }

        return weight.Where(kv => kv.Value > 0)
            .OrderBy(kv => kv.Key)
            .Select(kv => new NodalMass(model.GetNode(kv.Key), kv.Value / gravity))
            .ToList();
    }
}
