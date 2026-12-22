using Reacao.Codes.Memorial;
using Reacao.Editor.Document;
using Reacao.Editor.Results;

namespace Reacao.Editor.Assistant;

public static partial class AssistantReports
{
    /// <summary>
    /// Memorial em HTML, o mesmo documento do botão da tela (10.2b): dados, critérios, combinações e as verificações de
    /// cada barra pela norma do material. Nulo quando o modelo não calcula; sem combinação última, sai sem verificações.
    /// </summary>
    public static string? Memorial(ModelDocument document, ApostilaLevel level)
    {
        var result = AnalysisRunner.Run(document, version: 0);
        if (result.Model is null)
            return null;
        var model = ModelBridge.ToModel(document);
        var forces = new ResultDesignForces(result);
        var results = forces.Combinations.Any(c => c.Ultimate) ? Design(model, forces, null).Results : [];
        return ApostilaDocument.Build(model, results.OrderBy(r => r.MemberId), level).ToHtml();
    }
}
