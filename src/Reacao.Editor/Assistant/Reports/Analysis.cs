using Reacao.Editor.Document;
using Reacao.Editor.Results;

namespace Reacao.Editor.Assistant;

public static partial class AssistantReports
{
    private static readonly object AnalysisLock = new();
    private static (ModelDocument Document, ResultSet Result)? lastAnalysis;

    /// <summary>
    /// O cálculo do <see cref="AnalysisRunner.Run"/> para as leituras do assistente, guardando o último: numa conversa a IA
    /// lê resultados, verificações, revisão e ligações do mesmo arquivo em seguida, e cada leitura refazia a análise
    /// inteira (110 s cada no galpão com ponte rolante de 1.296 combinações). O documento é imutável, então o mesmo
    /// objeto dá o mesmo resultado.
    /// </summary>
    /// <summary>
    /// Cancelamento do pedido em curso (o cliente de IA desistiu): o servidor põe aqui o token da chamada, e os cálculos
    /// dos relatórios param com <see cref="OperationCanceledException"/> sem guardar resultado pela metade.
    /// </summary>
    public static readonly AsyncLocal<CancellationToken> Cancel = new();

    /// <summary>Quantas análises o <see cref="Analyze"/> rodou de fato (sem as que vieram do cálculo guardado).</summary>
    public static int AnalysisRuns { get; private set; }

    public static ResultSet Analyze(ModelDocument document)
    {
        lock (AnalysisLock)
        {
            if (lastAnalysis is { } last && ReferenceEquals(last.Document, document))
                return last.Result;
            var result = AnalysisRunner.Run(document, version: 0, Cancel.Value);
            AnalysisRuns++;
            lastAnalysis = (document, result);
            return result;
        }
    }
}
