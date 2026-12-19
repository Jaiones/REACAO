using System.Globalization;
using Reacao.Core.Diagnostics;
using Reacao.Core.Model;
using Reacao.Solver;

namespace Reacao.OpenSees;

/// <summary>Grandeza comparada. Cada grandeza de cada análise tem a sua escala e a sua tolerância.</summary>
public enum ComparedQuantity
{
    /// <summary>Deslocamentos dos nós (Ux, Uy, Uz).</summary>
    Translation,

    /// <summary>Rotações dos nós (Rx, Ry, Rz).</summary>
    Rotation,

    /// <summary>Forças de reação (Fx, Fy, Fz).</summary>
    ReactionForce,

    /// <summary>Momentos de reação (Mx, My, Mz).</summary>
    ReactionMoment,

    /// <summary>Forças nas pontas das barras, eixos locais (Fx, Fy, Fz no início e no fim).</summary>
    EndForce,

    /// <summary>Momentos nas pontas das barras, eixos locais (Mx, My, Mz no início e no fim).</summary>
    EndMoment,

    /// <summary>Períodos dos modos de vibração.</summary>
    Period,

    /// <summary>Formas dos modos, pelo critério MAC (o valor comparado é 1 − MAC, que é zero em formas iguais).</summary>
    ModeShape,

    /// <summary>Fatores de flambagem.</summary>
    BucklingFactor,

    /// <summary>Forças ao longo das barras (N, Vy, Vz), nos pontos do diagrama.</summary>
    DiagramForce,

    /// <summary>Momentos ao longo das barras (T, My, Mz), nos pontos do diagrama.</summary>
    DiagramMoment,
}

/// <summary>Opções da comparação.</summary>
public sealed record ComparisonOptions
{
    /// <summary>
    /// Tolerância relativa padrão: a diferença é aceita quando não passa de tolerância × escala, sendo a escala o maior
    /// valor absoluto da grandeza na análise, nos dois motores. Padrão 10⁻⁶.
    /// </summary>
    public double RelativeTolerance { get; init; } = 1e-6;

    /// <summary>Tolerância própria de uma grandeza, no lugar da padrão.</summary>
    public IReadOnlyDictionary<ComparedQuantity, double> Tolerances { get; init; } = new Dictionary<ComparedQuantity, double>();

    /// <summary>Quantos dos maiores desvios destacar.</summary>
    public int LargestCount { get; init; } = 10;

    /// <summary>
    /// Diferença relativa entre períodos vizinhos abaixo da qual os modos são tratados como repetidos: qualquer
    /// combinação das formas é modo, e elas não são comparadas uma a uma.
    /// </summary>
    public double RepeatedPeriodTolerance { get; init; } = 1e-6;

    /// <summary>
    /// Divisões de cada barra nos diagramas comparados (pontos = divisões + 1). Só vale quando o modelo e as análises
    /// são passados ao comparador; zero desliga. Padrão 10.
    /// </summary>
    public int DiagramDivisions { get; init; } = 10;

    public double ToleranceFor(ComparedQuantity quantity) => Tolerances.TryGetValue(quantity, out var t) ? t : RelativeTolerance;
}

/// <summary>Um valor comparado nos dois motores.</summary>
/// <param name="Entity">Nó, apoio ou barra; nulo nos períodos, modos e fatores.</param>
/// <param name="Component">Componente: "Ux", "Fz", "MyJ", "modo 3"…</param>
/// <param name="Reference">Valor do motor de referência (o Reação).</param>
/// <param name="Other">Valor do outro motor (o OpenSees).</param>
/// <param name="Scale">Maior valor absoluto da grandeza nesta análise, nos dois motores.</param>
/// <param name="Tolerance">Tolerância relativa aplicada.</param>
public sealed record ComparisonItem(
    ComparedQuantity Quantity,
    string Analysis,
    EntityRef? Entity,
    string Component,
    double Reference,
    double Other,
    double Scale,
    double Tolerance)
{
    /// <summary>Diferença absoluta, na unidade da grandeza.</summary>
    public double AbsoluteDifference => Math.Abs(Other - Reference);

    /// <summary>Diferença relativa à escala da grandeza na análise (é a que a tolerância julga).</summary>
    public double RelativeDifference => Scale > 0 ? AbsoluteDifference / Scale : 0;

    /// <summary>Diferença relativa ao próprio valor (ao maior dos dois em módulo); zero quando os dois são nulos.</summary>
    public double OwnRelativeDifference
    {
        get
        {
            var own = Math.Max(Math.Abs(Reference), Math.Abs(Other));
            return own > 0 ? AbsoluteDifference / own : 0;
        }
    }

    public bool WithinTolerance => AbsoluteDifference <= Tolerance * Scale;

    /// <summary>Onde está o valor: "nó 4, Ux", "barra 12, MyJ", "modo 3".</summary>
    public string Location => Entity is { } e
        ? $"{e.Kind switch { EntityKind.Node => "nó", EntityKind.Support => "apoio", EntityKind.Member => "barra", _ => e.Kind.ToString() }} {e.Number}, {Component}"
        : Component;
}

/// <summary>Resumo de uma grandeza numa análise.</summary>
public sealed record QuantitySummary(
    ComparedQuantity Quantity,
    string Analysis,
    int Count,
    double Scale,
    double Tolerance,
    double MaxAbsoluteDifference,
    double MaxRelativeDifference,
    int OutOfTolerance,
    ComparisonItem? Worst)
{
    public bool Agrees => OutOfTolerance == 0;
}

/// <summary>
/// Comparação dos dois motores: todos os valores comparados, o resumo por grandeza, os maiores desvios, as diferenças
/// de formulação que podem explicá-los e a versão de cada motor (ADR 0017, itens 3 a 5).
/// </summary>
public sealed record ComparisonReport(
    EngineInfo Reference,
    EngineInfo Other,
    ComparisonOptions Options,
    IReadOnlyList<ComparisonItem> Items,
    IReadOnlyList<QuantitySummary> Summaries,
    IReadOnlyList<ComparisonItem> LargestDeviations,
    IReadOnlyList<FormulationDifference> Explanations,
    IReadOnlyList<Diagnostic> Diagnostics)
{
    /// <summary>Verdadeiro quando nada foi comparado (o outro motor não rodou ou foi bloqueado).</summary>
    public bool IsEmpty => Items.Count == 0;

    /// <summary>Verdadeiro quando houve comparação e tudo ficou dentro da tolerância.</summary>
    public bool Agrees => !IsEmpty && Summaries.All(s => s.Agrees);
}

/// <summary>
/// Comparador: põe lado a lado os resultados de dois motores para o mesmo pedido. Só compara o que os dois
/// resolveram; o que ficou de fora sai em <c>COMPARACAO_NAO_COMPARADO</c>.
/// </summary>
public static class EngineComparer
{
    private static readonly string[] Dofs = { "Ux", "Uy", "Uz", "Rx", "Ry", "Rz" };
    private static readonly string[] Forces = { "Fx", "Fy", "Fz", "Mx", "My", "Mz" };
    private static readonly string[] Sections = { "N", "Vy", "Vz", "T", "My", "Mz" };
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public static ComparisonReport Compare(
        EngineResults reference,
        EngineResults other,
        ComparisonOptions? options = null,
        IReadOnlyList<FormulationDifference>? explanations = null,
        StructuralModel? model = null,
        IReadOnlyList<EngineAnalysis>? analyses = null)
    {
        ArgumentNullException.ThrowIfNull(reference);
        ArgumentNullException.ThrowIfNull(other);
        options ??= new ComparisonOptions();
        var raw = new List<(ComparedQuantity Quantity, string Analysis, EntityRef? Entity, string Component, double A, double B)>();
        var diagnostics = new List<Diagnostic>();
        diagnostics.AddRange(reference.Diagnostics);
        diagnostics.AddRange(other.Diagnostics);

        void Missing(string analysis, string reason) =>
            diagnostics.Add(BridgeDiagnostics.Create(BridgeDiagnostics.NotCompared, ("analise", analysis), ("motivo", reason)));

        void Entities<T>(string analysis, string what, IReadOnlyDictionary<int, T> a, IReadOnlyDictionary<int, T> b, Action<int, T, T> both)
        {
            foreach (var id in a.Keys.OrderBy(k => k))
            {
                if (b.TryGetValue(id, out var match))
                {
                    both(id, a[id], match);
                }
            }

            var only = a.Keys.Except(b.Keys).Concat(b.Keys.Except(a.Keys)).OrderBy(k => k).ToArray();
            if (only.Length > 0)
            {
                Missing(analysis, $"{what} só num dos motores: {string.Join(", ", only)}");
            }
        }

        // Os dois diagramas saem da mesma rotina do motor (AnalysisResult.FromEngine), com os esforços nas pontas de cada
        // motor e as cargas da barra do caso: num caso de 2ª ordem nenhum dos dois tem o P-δ dentro do vão.
        var loads = (analyses ?? Array.Empty<EngineAnalysis>()).OfType<StaticAnalysis>()
            .GroupBy(s => s.Name).ToDictionary(g => g.Key, g => g.First().LoadCase);

        void Diagrams(EngineStaticResult a, EngineStaticResult b, LoadCase load)
        {
            AnalysisResult ra, rb;
            try
            {
                ra = AnalysisResult.FromEngine(model!, load, a.Displacements, a.Reactions, a.EndForces);
                rb = AnalysisResult.FromEngine(model!, load, b.Displacements, b.Reactions, b.EndForces);
            }
            catch (NotSupportedException)
            {
                // Cascas, sólidos ou base elástica: o motor não monta o diagrama de outro motor; ficam só as pontas.
                return;
            }
            catch (ArgumentException ex)
            {
                Missing(a.Analysis, "diagramas ao longo das barras: " + ex.Message);
                return;
            }

            foreach (var m in model!.Members.OrderBy(m => m.Id))
            {
                var (p, q) = (ra.Diagram(m.Id, options.DiagramDivisions), rb.Diagram(m.Id, options.DiagramDivisions));
                for (var i = 0; i < p.Count; i++)
                {
                    var (u, v) = (Values(p[i]), Values(q[i]));
                    var x = p[i].X.ToString("0.###", PtBr);
                    for (var d = 0; d < 6; d++)
                    {
                        raw.Add((d < 3 ? ComparedQuantity.DiagramForce : ComparedQuantity.DiagramMoment, a.Analysis, EntityRef.Member(m.Id), $"{Sections[d]} em x = {x} m", u[d], v[d]));
                    }
                }
            }
        }

        foreach (var (a, b) in Pair(reference.Statics, other.Statics, r => r.Analysis, reference.Engine, other.Engine, Missing))
        {
            Entities(a.Analysis, "nós", a.Displacements, b.Displacements, (id, x, y) =>
            {
                var (u, v) = (Values(x), Values(y));
                for (var d = 0; d < 6; d++)
                {
                    raw.Add((d < 3 ? ComparedQuantity.Translation : ComparedQuantity.Rotation, a.Analysis, EntityRef.Node(id), Dofs[d], u[d], v[d]));
                }
            });
            Entities(a.Analysis, "apoios", a.Reactions, b.Reactions, (id, x, y) =>
            {
                var (u, v) = (new[] { x.Fx, x.Fy, x.Fz, x.Mx, x.My, x.Mz }, new[] { y.Fx, y.Fy, y.Fz, y.Mx, y.My, y.Mz });
                for (var d = 0; d < 6; d++)
                {
                    raw.Add((d < 3 ? ComparedQuantity.ReactionForce : ComparedQuantity.ReactionMoment, a.Analysis, EntityRef.Support(id), Forces[d], u[d], v[d]));
                }
            });
            Entities(a.Analysis, "barras", a.EndForces, b.EndForces, (id, x, y) =>
            {
                var (u, v) = (Values(x), Values(y));
                for (var d = 0; d < 12; d++)
                {
                    raw.Add((d % 6 < 3 ? ComparedQuantity.EndForce : ComparedQuantity.EndMoment, a.Analysis, EntityRef.Member(id), Forces[d % 6] + (d < 6 ? "I" : "J"), u[d], v[d]));
                }
            });

            if (model is not null && options.DiagramDivisions > 0 && loads.TryGetValue(a.Analysis, out var load))
            {
                Diagrams(a, b, load);
            }
        }

        foreach (var (a, b) in Pair(reference.Modals, other.Modals, r => r.Analysis, reference.Engine, other.Engine, Missing))
        {
            var count = Math.Min(a.Modes.Count, b.Modes.Count);
            if (a.Modes.Count != b.Modes.Count)
            {
                Missing(a.Analysis, $"número de modos diferente ({a.Modes.Count} e {b.Modes.Count}); comparados os {count} primeiros");
            }

            for (var k = 0; k < count; k++)
            {
                raw.Add((ComparedQuantity.Period, a.Analysis, null, $"modo {k + 1}", a.Modes[k].Period, b.Modes[k].Period));
            }

            bool Repeated(int k) =>
                (k > 0 && Close(a.Modes[k].Period, a.Modes[k - 1].Period)) || (k + 1 < a.Modes.Count && Close(a.Modes[k].Period, a.Modes[k + 1].Period));
            bool Close(double p, double q) => Math.Abs(p - q) <= options.RepeatedPeriodTolerance * Math.Max(Math.Abs(p), Math.Abs(q));
            var repeated = Enumerable.Range(0, count).Where(Repeated).Select(k => k + 1).ToArray();
            if (repeated.Length > 0)
            {
                diagnostics.Add(BridgeDiagnostics.Create(BridgeDiagnostics.RepeatedModes, ("modos", repeated), ("analise", a.Analysis)));
            }

            for (var k = 0; k < count; k++)
            {
                if (!repeated.Contains(k + 1) && Mac(a.Modes[k].Shape, b.Modes[k].Shape) is { } mac)
                {
                    raw.Add((ComparedQuantity.ModeShape, a.Analysis, null, $"modo {k + 1} (1 − MAC)", 0.0, 1 - mac));
                }
            }
        }

        foreach (var (a, b) in Pair(reference.Bucklings, other.Bucklings, r => r.Analysis, reference.Engine, other.Engine, Missing))
        {
            for (var k = 0; k < Math.Min(a.Factors.Count, b.Factors.Count); k++)
            {
                raw.Add((ComparedQuantity.BucklingFactor, a.Analysis, null, $"modo {k + 1}", a.Factors[k], b.Factors[k]));
            }
        }

        var diagramPeak = raw.Where(r => r.Quantity is ComparedQuantity.DiagramForce or ComparedQuantity.DiagramMoment)
            .GroupBy(r => r.Analysis).ToDictionary(g => g.Key, g => g.Max(r => Math.Max(Math.Abs(r.A), Math.Abs(r.B))));
        var items = new List<ComparisonItem>();
        var summaries = new List<QuantitySummary>();
        foreach (var group in raw.GroupBy(r => (r.Analysis, r.Quantity)))
        {
            // A forma do modo compara 1 − MAC, que já é adimensional: escala 1.
            var scale = group.Key.Quantity == ComparedQuantity.ModeShape ? 1.0 : group.Max(r => Math.Max(Math.Abs(r.A), Math.Abs(r.B)));
            if (group.Key.Quantity is ComparedQuantity.DiagramForce or ComparedQuantity.DiagramMoment)
            {
                // Momentos nulos (treliça com cargas nodais) saem como ruído de 10⁻¹⁷ diferente em cada motor: grandeza
                // abaixo de 10⁻⁹ do maior esforço dos diagramas da análise é nula, e a escala passa a ser esse esforço.
                var peak = diagramPeak.GetValueOrDefault(group.Key.Analysis);
                if (scale < 1e-9 * peak)
                {
                    scale = peak;
                }
            }

            var tolerance = options.ToleranceFor(group.Key.Quantity);
            var groupItems = group.Select(r => new ComparisonItem(r.Quantity, r.Analysis, r.Entity, r.Component, r.A, r.B, scale, tolerance)).ToArray();
            items.AddRange(groupItems);
            var worst = groupItems.MaxBy(i => i.AbsoluteDifference);
            var summary = new QuantitySummary(
                group.Key.Quantity,
                group.Key.Analysis,
                groupItems.Length,
                scale,
                tolerance,
                worst?.AbsoluteDifference ?? 0,
                worst?.RelativeDifference ?? 0,
                groupItems.Count(i => !i.WithinTolerance),
                worst);
            summaries.Add(summary);
            if (!summary.Agrees)
            {
                diagnostics.Add(BridgeDiagnostics.Create(
                    BridgeDiagnostics.OutOfTolerance,
                    ("grandeza", QuantityName(summary.Quantity)),
                    ("analise", summary.Analysis),
                    ("quantidade", summary.OutOfTolerance),
                    ("maior", summary.MaxRelativeDifference)));
            }
        }

        var largest = items
            .Where(i => i.AbsoluteDifference > 0)
            .OrderByDescending(i => i.RelativeDifference)
            .ThenBy(i => i.Analysis, StringComparer.Ordinal)
            .ThenBy(i => i.Location, StringComparer.Ordinal)
            .Take(Math.Max(0, options.LargestCount))
            .ToArray();
        return new ComparisonReport(reference.Engine, other.Engine, options, items, summaries, largest, explanations ?? Array.Empty<FormulationDifference>(), diagnostics);
    }

    /// <summary>Nome da grandeza em português, para mensagens e para o memorial.</summary>
    public static string QuantityName(ComparedQuantity quantity) => quantity switch
    {
        ComparedQuantity.Translation => "Deslocamentos",
        ComparedQuantity.Rotation => "Rotações",
        ComparedQuantity.ReactionForce => "Forças de reação",
        ComparedQuantity.ReactionMoment => "Momentos de reação",
        ComparedQuantity.EndForce => "Forças nas pontas das barras",
        ComparedQuantity.EndMoment => "Momentos nas pontas das barras",
        ComparedQuantity.Period => "Períodos",
        ComparedQuantity.ModeShape => "Formas dos modos",
        ComparedQuantity.BucklingFactor => "Fatores de flambagem",
        ComparedQuantity.DiagramForce => "Forças ao longo das barras",
        ComparedQuantity.DiagramMoment => "Momentos ao longo das barras",
        _ => quantity.ToString(),
    };

    /// <summary>
    /// Critério de correlação modal (MAC) entre duas formas, com as translações dos nós comuns (as rotações, se não
    /// houver translação ou se ela for só ruído de arredondamento, como num modo de torção pura): (φa·φb)² / ((φa·φa)·(φb·φb)). Vale 1 em formas iguais, qualquer que seja a normalização e o
    /// sinal. Nulo quando uma das formas é nula.
    /// </summary>
    public static double? Mac(IReadOnlyDictionary<int, NodeDisplacement> a, IReadOnlyDictionary<int, NodeDisplacement> b)
    {
        double? Compute(int first)
        {
            double ab = 0, aa = 0, bb = 0;
            foreach (var (id, x) in a)
            {
                if (!b.TryGetValue(id, out var y))
                {
                    continue;
                }

                var (u, v) = (Values(x), Values(y));
                for (var d = first; d < first + 3; d++)
                {
                    ab += u[d] * v[d];
                    aa += u[d] * u[d];
                    bb += v[d] * v[d];
                }
            }

            return aa > 0 && bb > 0 ? ab * ab / (aa * bb) : null;
        }

        // Modo de rotação pura (torção de barra): as translações são só ruído de arredondamento e dariam um MAC sem
        // sentido; usa as rotações. Desprezível: menos de 10⁻²⁰ da soma dos quadrados das rotações, nas duas formas.
        bool OnlyNoise(IReadOnlyDictionary<int, NodeDisplacement> shape)
        {
            var t = shape.Values.Sum(d => d.Ux * d.Ux + d.Uy * d.Uy + d.Uz * d.Uz);
            var r = shape.Values.Sum(d => d.Rx * d.Rx + d.Ry * d.Ry + d.Rz * d.Rz);
            return t <= 1e-20 * r;
        }

        return OnlyNoise(a) && OnlyNoise(b) ? Compute(3) : Compute(0) ?? Compute(3);
    }

    private static double[] Values(NodeDisplacement d) => new[] { d.Ux, d.Uy, d.Uz, d.Rx, d.Ry, d.Rz };

    private static double[] Values(InternalForces f) => new[] { f.N, f.Vy, f.Vz, f.T, f.My, f.Mz };

    private static double[] Values(MemberEndForces f) => new[] { f.FxI, f.FyI, f.FzI, f.MxI, f.MyI, f.MzI, f.FxJ, f.FyJ, f.FzJ, f.MxJ, f.MyJ, f.MzJ };

    private static IEnumerable<(T A, T B)> Pair<T>(
        IReadOnlyList<T> a,
        IReadOnlyList<T> b,
        Func<T, string> name,
        EngineInfo engineA,
        EngineInfo engineB,
        Action<string, string> missing)
    {
        var free = b.ToList();
        foreach (var x in a)
        {
            var index = free.FindIndex(y => name(y) == name(x));
            if (index < 0)
            {
                missing(name(x), $"só o motor {engineA.Name} resolveu esta análise");
                continue;
            }

            yield return (x, free[index]);
            free.RemoveAt(index);
        }

        foreach (var y in free)
        {
            missing(name(y), $"só o motor {engineB.Name} resolveu esta análise");
        }
    }
}
