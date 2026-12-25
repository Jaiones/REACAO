using Reacao.Codes.Memorial;
using Reacao.Editor.Document;
using Reacao.Editor.Reports;
using Reacao.Editor.Results;

namespace Reacao.Editor.Assistant;

public static partial class AssistantReports
{
    /// <summary>
    /// Memorial em HTML, o mesmo documento do botão da tela (<see cref="ProjectMemorial"/>, 10.2b): dados, critérios,
    /// combinações e as verificações de barras, ligações, fundações, lajes, vento e sismo. Nulo quando o modelo não
    /// calcula; sem combinação última, sai sem verificações.
    /// </summary>
    public static string? Memorial(ModelDocument document, ApostilaLevel level)
    {
        var result = AnalysisRunner.Run(document, version: 0);
        if (result.Model is null)
            return null;
        return ProjectMemorial.Build(ModelBridge.ToModel(document), result, level).ToHtml();
    }
}
