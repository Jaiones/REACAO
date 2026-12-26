using System.Runtime.CompilerServices;
using Reacao.Editor.Document;
using Reacao.Editor.Results;

namespace Reacao.Editor.Assistant;

public static partial class AssistantReports
{
    private static readonly object AnalysisLock = new();

    // Presa ao documento: em outro projeto o cálculo anterior (centenas de megabytes) sai da memória com ele.
    private static readonly ConditionalWeakTable<ModelDocument, ResultSet> LastAnalysis = [];

    /// <summary>
    /// Cancelamento do pedido em curso (o cliente de IA desistiu): o servidor põe aqui o token da chamada, e os cálculos
    /// dos relatórios param com <see cref="OperationCanceledException"/> sem guardar resultado pela metade.
    /// </summary>
    public static readonly AsyncLocal<CancellationToken> Cancel = new();

    /// <summary>
    /// O cálculo do <see cref="AnalysisRunner.Run"/> para as leituras do assistente, guardando o último: numa conversa a IA
    /// lê resultados, verificações, revisão e ligações do mesmo arquivo em seguida, e cada leitura refazia a análise
    /// inteira (110 s cada no galpão com ponte rolante de 1.296 combinações). O documento é imutável, então o mesmo
    /// objeto dá o mesmo resultado.
    /// </summary>
    public static ResultSet Analyze(ModelDocument document)
    {
        lock (AnalysisLock)
        {
            if (LastAnalysis.TryGetValue(document, out var last))
                return last;
            var result = AnalysisRunner.Run(document, version: 0, Cancel.Value);
            LastAnalysis.Clear();
            LastAnalysis.Add(document, result);
            return result;
        }
    }
}
