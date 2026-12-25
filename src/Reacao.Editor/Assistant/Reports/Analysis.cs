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
    public static ResultSet Analyze(ModelDocument document)
    {
        lock (AnalysisLock)
        {
            if (lastAnalysis is { } last && ReferenceEquals(last.Document, document))
                return last.Result;
            var result = AnalysisRunner.Run(document, version: 0);
            lastAnalysis = (document, result);
            return result;
        }
    }
}
