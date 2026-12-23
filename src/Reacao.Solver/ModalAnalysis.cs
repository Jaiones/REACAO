using Reacao.Core.Model;
using Reacao.Solver.Linear;

namespace Reacao.Solver;

/// <summary>Opções da análise modal.</summary>
public sealed record ModalOptions
{
    /// <summary>Formulação da massa das barras (massa específica do material × área).</summary>
    public MassFormulation Mass { get; init; } = MassFormulation.Consistent;

    /// <summary>
    /// Falso = a massa específica dos materiais não entra: a massa vem só de <see cref="NodalMasses"/> (por exemplo,
    /// de <see cref="MassSource.FromLoads"/> com o peso próprio já incluído no caso de carga).
    /// </summary>
    public bool MaterialMass { get; init; } = true;

    /// <summary>Massas concentradas nos nós, além da massa das barras.</summary>
    public IReadOnlyList<NodalMass> NodalMasses { get; init; } = Array.Empty<NodalMass>();

    /// <summary>
    /// Soma à massa consistente das barras a inércia de rotação da seção, ρ·I/(30L)·[[36, 3L, −36, 3L], …] em cada
    /// plano de flexão (viga de Rayleigh; Przemieniecki, Theory of Matrix Structural Analysis, 1968, seção 11.6, citado
    /// de memória). Pesa nas vigas curtas e altas, com a deformação por cortante da área de cisalhamento da seção
    /// (viga de Timoshenko). Desligada por padrão; não vale para a massa concentrada.
    /// </summary>
    public bool RotaryInertia { get; init; }

    /// <summary>
    /// Caso de carga cujo esforço normal (análise P-Delta) entra na rigidez: tração aumenta as frequências e
    /// compressão as reduz. Nulo = rigidez da estrutura descarregada.
    /// </summary>
    public LoadCase? StiffnessCase { get; init; }
}

/// <summary>
/// Modo de vibração. A forma é normalizada pela massa (φᵀ·M·φ = 1).
/// </summary>
public sealed record VibrationMode(
    int Number,
    double Eigenvalue,
    double AngularFrequency,
    double Frequency,
    double Period,
    IReadOnlyDictionary<int, NodeDisplacement> Shape)
{
    /// <summary>Fatores de participação Γ = φᵀ·M·r nas direções X, Y e Z (forma normalizada pela massa).</summary>
    public IReadOnlyList<double> Participation { get; init; } = new double[3];

    /// <summary>Fração da massa de cada direção (X, Y, Z) mobilizada pelo modo: Γ²/(rᵀ·M·r).</summary>
    public IReadOnlyList<double> MassRatio { get; init; } = new double[3];

    /// <summary>Forma do modo nas incógnitas independentes (normalizada pela massa).</summary>
    internal double[] Vector { get; init; } = Array.Empty<double>();
}

/// <summary>Resultado da análise modal.</summary>
public sealed record ModalResult(IReadOnlyList<VibrationMode> Modes, double TotalMass, IReadOnlyList<string> Notes)
{
    private readonly IReadOnlyList<Diagnostic>? _diagnostics;

    /// <summary>
    /// Observações com código, argumentos e elementos; sem lista própria, cada texto de <see cref="Notes"/> vira um
    /// diagnóstico de código <c>NOTA</c>.
    /// </summary>
    public IReadOnlyList<Diagnostic> Diagnostics
    {
        get => _diagnostics ?? Notes.Select(n => new Diagnostic("NOTA", n)).ToArray();
        init => _diagnostics = value;
    }

    /// <summary>Massa de translação em cada direção global (X, Y, Z) nos graus de liberdade livres.</summary>
    public IReadOnlyList<double> DirectionalMass { get; init; } = new double[3];

    internal StructuralModel? Model { get; init; }
    internal ModalOptions Options { get; init; } = new();
    internal StiffnessState? Stiffness { get; init; }
    internal LinearStaticAnalysis.Snapshot? Snapshot { get; init; }
}

/// <summary>
/// Análise modal (vibração livre sem amortecimento): K·φ = ω²·M·φ. Devolve os modos em ordem crescente de frequência.
/// A unidade de massa é a consistente com o modelo (força·tempo²/comprimento): em kN e m, tonelada.
/// Referências: Logan, A First Course in the Finite Element Method, 4ª ed., seções 16.2, 16.4 e 16.6; Cook, Malkus
/// e Plesha, Concepts and Applications of Finite Element Analysis, 3ª ed., seções 13.3 (massa), 13.5 (frequências e
/// modos) e 13.7 (condensação de Guyan, usada nas barras com liberações).
/// </summary>
public static class ModalAnalysis
{
    /// <summary>Calcula os primeiros modos de vibração.</summary>
    public static ModalResult Run(
        StructuralModel model,
        int modes,
        ModalOptions? options = null)
    {
        using var scope = AnalysisScope.Enter("modal");
        return RunCore(model, modes, options);
    }

    /// <summary>
    /// A mesma análise, com cancelamento e progresso: <paramref name="cancellationToken"/> é conferido entre passos e
    /// iterações (interrompe com <see cref="OperationCanceledException"/>) e <paramref name="progress"/> recebe o
    /// andamento (<see cref="AnalysisProgress"/>). O resultado é o mesmo da outra sobrecarga.
    /// </summary>
    public static ModalResult Run(
        StructuralModel model,
        int modes,
        CancellationToken cancellationToken,
        IProgress<AnalysisProgress>? progress = null,
        ModalOptions? options = null)
    {
        using var scope = AnalysisScope.Enter("modal", cancellationToken, progress);
        return RunCore(model, modes, options);
    }

    /// <summary>Corpo da análise (o contexto de cancelamento e progresso já está aberto).</summary>
    private static ModalResult RunCore(StructuralModel model, int modes, ModalOptions? options = null)
    {
        if (modes < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(modes));
        }

        options ??= new ModalOptions();
        var notes = new List<Diagnostic>();
        StiffnessState? state = null;
        if (options.StiffnessCase is not null)
        {
            state = StiffnessState.From(model, options.StiffnessCase);
            notes.Add(Diagnostic.Create(
                "MODAL_RIGIDEZ_DO_CASO",
                $"Rigidez com o esforço normal do caso \"{options.StiffnessCase.Name}\", os esforços de membrana das cascas e as tensões dos sólidos (P-Delta); barras frouxas e trechos descolados da base ficam como nesse caso.",
                ("caso", options.StiffnessCase.Name)));
        }

        var factors = new LinearStaticAnalysis.FactorCache();
        LinearStaticAnalysis.RunOnce(model, new LoadCase("modal"), StiffnessState.Options(state, options, factors: factors), out var snapshot);
        if (snapshot.LockedExtra)
        {
            notes.Add(new Diagnostic(
                "MASSA_ROTACAO_TRAVADA",
                "A inércia de rotação em nós cujas rotações foram travadas (nós só com barras rotuladas ou de treliça) foi desprezada: nenhuma barra dá rigidez a essa rotação."));
        }

        if (snapshot.TotalMass <= 0)
        {
            throw new InvalidOperationException(
                "O modelo não tem massa: informe a massa específica dos materiais ou massas nos nós.").With("MODAL_SEM_MASSA");
        }

        var chol = factors.Find(snapshot.Stiffness) ?? Cholesky.TryFactor(snapshot.Stiffness, out _)
            ?? throw new InvalidOperationException("A matriz de rigidez não é positiva definida.").With("RIGIDEZ_NAO_POSITIVA");
        var sparseMass = snapshot.Extra!;
        (double[] Values, double[][] Vectors)? subspace = snapshot.Independent.Length >= GeneralizedEigen.SubspaceFrom
            // Peças repetidas têm frequências quase iguais, que travam o subespaço pequeno: um mais largo converge em
            // segundos, contra minutos da solução completa (como na flambagem).
            ? GeneralizedEigen.SolveLargest(chol, sparseMass, 1.0, modes)
                ?? GeneralizedEigen.SolveLargest(chol, sparseMass, 1.0, modes, width: Math.Min(snapshot.Independent.Length, 8 * (modes + 8)))
            : null;
        if (subspace is null && snapshot.Independent.Length >= GeneralizedEigen.SubspaceFrom)
        {
            GeneralizedEigen.EnsureDenseFallback(snapshot.Independent.Length, "análise modal");
        }

        var (values, vectors) = subspace ?? GeneralizedEigen.Solve(chol, snapshot.ReducedExtra!);
        double[] MassTimes(double[] v)
        {
            var product = new double[v.Length];
            for (var i = 0; i < v.Length; i++)
            {
                foreach (var (column, value) in sparseMass.Row(i))
                {
                    product[i] += value * v[column];
                }
            }

            return product;
        }

        var threshold = 1e-13 * values[0];
        var result = new List<VibrationMode>();
        var nq = values.Length;
        var influence = Enumerable.Range(0, 3).Select(snapshot.Influence).ToArray();
        var massInfluence = influence.Select(MassTimes).ToArray();
        var directional = Enumerable.Range(0, 3).Select(d => Dot(influence[d], massInfluence[d])).ToArray();
        for (var e = 0; e < values.Length && result.Count < modes; e++)
        {
            if (values[e] <= threshold)
            {
                break;
            }

            // φᵀ·K·φ = 1 e φᵀ·M·φ = μ: divide por √μ para normalizar pela massa.
            var eigenvalue = 1.0 / values[e];
            var omega = Math.Sqrt(eigenvalue);
            var normalized = vectors[e].Select(v => v / Math.Sqrt(values[e])).ToArray();
            var shape = snapshot.Expand(normalized);
            var participation = massInfluence.Select(mr => Dot(normalized, mr)).ToArray();
            result.Add(new VibrationMode(
                result.Count + 1, eigenvalue, omega, omega / (2 * Math.PI), 2 * Math.PI / omega, shape)
            {
                Participation = participation,
                MassRatio = participation.Select((g, d) => directional[d] > 0 ? g * g / directional[d] : 0.0).ToArray(),
                Vector = normalized,
            });
        }

        if (result.Count < modes)
        {
            notes.Add(Diagnostic.Create("MODAL_POUCOS_MODOS", $"O modelo só tem {result.Count} modo(s) com massa.", ("modos", result.Count)));
        }

        return new ModalResult(result, snapshot.TotalMass, notes.Select(d => d.Message).ToArray())
        {
            Diagnostics = notes,
            DirectionalMass = directional,
            Model = model,
            Options = options,
            Stiffness = state,
            Snapshot = snapshot,
        };
    }

    internal static double[] Product(double[,] a, double[] x)
    {
        var n = x.Length;
        var y = new double[n];
        for (var i = 0; i < n; i++)
        {
            var s = 0.0;
            for (var j = 0; j < n; j++)
            {
                s += a[i, j] * x[j];
            }

            y[i] = s;
        }

        return y;
    }

    internal static double Dot(double[] a, double[] b)
    {
        var s = 0.0;
        for (var i = 0; i < a.Length; i++)
        {
            s += a[i] * b[i];
        }

        return s;
    }

    /// <summary>Resultados (deslocamentos, reações, esforços) de uma deformada dada nas incógnitas independentes.</summary>
    internal static AnalysisResult Recover(
        StructuralModel model, StiffnessState? state, double[] q, LoadCase? loadCase = null) =>
        LinearStaticAnalysis.RunOnce(model, loadCase ?? new LoadCase("modal"), StiffnessState.Options(state, imposed: q), out _);
}
