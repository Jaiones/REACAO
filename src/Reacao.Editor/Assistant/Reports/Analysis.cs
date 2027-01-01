using System.Runtime.CompilerServices;
using Reacao.Editor.Document;
using Reacao.Editor.Results;

namespace Reacao.Editor.Assistant;

public static partial class AssistantReports
{
    private static readonly object AnalysisLock = new();

    // Presa ao documento: em outro projeto o cálculo anterior (centenas de megabytes) sai da memória com ele.
    private static readonly ConditionalWeakTable<ModelDocument, Kept> LastAnalysis = [];

    private sealed record Kept(ResultSet Result, bool ConnectionStiffness);

    /// <summary>
    /// Cancelamento do pedido em curso (o cliente de IA desistiu): o servidor põe aqui o token da chamada, e os cálculos
    /// dos relatórios param com <see cref="OperationCanceledException"/> sem guardar resultado pela metade.
    /// </summary>
    public static readonly AsyncLocal<CancellationToken> Cancel = new();

    /// <summary>
    /// O cálculo do <see cref="AnalysisRunner.Run"/> para as leituras do assistente, guardando o último: numa conversa a IA
    /// lê resultados, verificações, revisão e ligações do mesmo arquivo em seguida, e cada leitura refazia a análise
    /// inteira (110 s cada no galpão com ponte rolante de 1.296 combinações). O documento é imutável, então o mesmo
    /// objeto dá o mesmo resultado, enquanto a opção da rigidez das ligações, que fica fora dele, for a mesma.
    /// </summary>
    public static ResultSet Analyze(ModelDocument document)
    {
        lock (AnalysisLock)
        {
            if (LastAnalysis.TryGetValue(document, out var last) && last.ConnectionStiffness == AnalysisRunner.UseConnectionStiffness)
                return last.Result;
            var result = AnalysisRunner.Run(document, version: 0, Cancel.Value);
            Reuse(document, result);
            return result;
        }
    }

    private static readonly ConditionalWeakTable<ModelDocument, Core.Model.StructuralModel> LastModel = [];

    /// <summary>
    /// O modelo do documento para os relatórios, o mesmo objeto enquanto o documento for o mesmo: o detalhamento das vigas e pilares
    /// fica guardado por cálculo e por modelo, e com um modelo novo a cada relatório era refeito (mais de um minuto cada).
    /// </summary>
    internal static Core.Model.StructuralModel ModelOf(ModelDocument document)
    {
        lock (LastModel)
        {
            if (LastModel.TryGetValue(document, out var last))
                return last;
            var model = ModelBridge.ToModel(document);
            LastModel.Clear();
            LastModel.Add(document, model);
            return model;
        }
    }

    /// <summary>Guarda um cálculo já feito (o do Reação para este documento, com as opções de agora) para as leituras seguintes.</summary>
    public static void Reuse(ModelDocument document, ResultSet result)
    {
        lock (AnalysisLock)
        {
            LastAnalysis.Clear();
            LastAnalysis.Add(document, new Kept(result, AnalysisRunner.UseConnectionStiffness));
        }
    }
}
