namespace Reacao.Solver;

/// <summary>
/// Andamento de uma análise longa, informado entre passos ou iterações: o nome da análise, o passo atual e o total
/// (0 quando o total não é conhecido de antemão, como nas iterações até a convergência) e, quando existe, o fator de
/// carga ou o instante de tempo alcançado.
/// </summary>
public readonly record struct AnalysisProgress(string Analysis, int Step, int TotalSteps, double? Level = null)
{
    /// <summary>Fração concluída (0 a 1), quando o total é conhecido.</summary>
    public double? Fraction => TotalSteps > 0 ? Math.Min(1.0, (double)Step / TotalSteps) : null;
}

/// <summary>
/// Contexto de cancelamento e progresso da análise em andamento. As sobrecargas com <see cref="CancellationToken"/>
/// e <see cref="IProgress{T}"/> abrem um contexto; as sobrecargas de sempre abrem um contexto sem os dois. Os laços
/// das análises chamam <see cref="Step"/> ou <see cref="Check"/> entre passos e iterações. Uma análise chamada dentro
/// de outra (a de 2ª ordem dentro das etapas, a modal dentro do histórico) herda o cancelamento de fora, mas só
/// informa progresso a quem a chamou com um <see cref="IProgress{T}"/> próprio.
/// </summary>
internal sealed class AnalysisScope : IDisposable
{
    private static readonly AsyncLocal<AnalysisScope?> Ambient = new();

    private readonly AnalysisScope? _parent;
    private readonly string _analysis;
    private readonly CancellationToken _token;
    private readonly IProgress<AnalysisProgress>? _progress;

    private AnalysisScope(AnalysisScope? parent, string analysis, CancellationToken token, IProgress<AnalysisProgress>? progress)
    {
        _parent = parent;
        _analysis = analysis;
        _token = token;
        _progress = progress;
    }

    /// <summary>Abre o contexto de uma análise; o cancelamento sem token próprio vem da análise de fora.</summary>
    public static AnalysisScope Enter(string analysis, CancellationToken token = default, IProgress<AnalysisProgress>? progress = null)
    {
        var parent = Ambient.Value;
        token.ThrowIfCancellationRequested();
        var scope = new AnalysisScope(parent, analysis, token.CanBeCanceled ? token : parent?._token ?? default, progress);
        Ambient.Value = scope;
        return scope;
    }

    /// <summary>Interrompe com <see cref="OperationCanceledException"/> se o cancelamento foi pedido.</summary>
    public static void Check() => Ambient.Value?._token.ThrowIfCancellationRequested();

    /// <summary>Confere o cancelamento e informa o passo concluído.</summary>
    public static void Step(int step, int totalSteps, double? level = null)
    {
        var scope = Ambient.Value;
        if (scope is null)
        {
            return;
        }

        scope._token.ThrowIfCancellationRequested();
        scope._progress?.Report(new AnalysisProgress(scope._analysis, step, totalSteps, level));
    }

    public void Dispose() => Ambient.Value = _parent;
}
