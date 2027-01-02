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
        var result = Analyze(document);
        if (result.Model is null || !result.HasResults)
            return null;
        // O Cancelar do cliente de IA para também a verificação refeita pelo memorial (minutos num galpão com ponte).
        return ProjectMemorial.BuildWithProgress(ModelOf(document), result, level, null, null, Cancel.Value).ToHtml();
    }
}
