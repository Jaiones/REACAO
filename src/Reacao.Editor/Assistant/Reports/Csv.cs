using Reacao.Core.IO;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Assistant;

public static partial class AssistantReports
{
    /// <summary>
    /// O modelo em CSV (<see cref="ModelCsv"/>, roteiro 6.3) e, se pedido, os resultados dos casos e combinações calculados
    /// pelo solver (<see cref="ResultsCsv"/>). Só leitura.
    /// </summary>
    public static CsvReport Csv(ModelDocument document, string source, bool results = false)
    {
        var model = ModelCsv.Write(ModelBridge.ToModel(document));
        if (!results)
            return new CsvReport(source, model, null, []);
        var set = AnalysisRunner.Run(document, version: 0);
        return new CsvReport(source, model, set.HasResults ? ResultsCsv.Write(SceneModel.Build(document), set) : null, Messages(set));
    }
}

/// <summary>CSV do modelo e, quando pedidos, dos resultados (nulo se o cálculo não rodou: veja as mensagens).</summary>
public sealed record CsvReport(string Arquivo, string Modelo, string? Resultados, IReadOnlyList<MessageInfo> Mensagens);
