using Reacao.Editor.Assistant;
using System.ComponentModel;
using Reacao.Editor.Results;
using Reacao.Solver;
using ModelContextProtocol.Server;

namespace Reacao.Mcp.Tools;

/// <summary>
/// Análise modal e casos sísmicos para o assistente: o mesmo cálculo do botão Modal (<see cref="AnalysisRunner.RunModal"/>).
/// Só leitura: a IA repete períodos, massas participantes e cortantes, nunca os produz.
/// </summary>
[McpServerToolType]
public sealed class ModalTools
{
    [McpServerTool(Name = "reacao_modal", ReadOnly = true, Idempotent = true)]
    [Description("Análise modal calculada pelo solver do Reação, com as opções do modelo (número de modos, massas): período, frequência e fração da massa mobilizada em X, Y e Z de cada modo, e as somas acumuladas. Para cada caso sísmico gravado (espectro de resposta, combinação CQC dos modos e regra das direções do caso): o cortante na base em X e Y e a reação vertical, máximos prováveis, sempre positivos. Repita os números como vierem; não calcule nem estime.")]
    public static ModalReport Modal([Description(ReadTools.PathHelp)] string? path = null)
    {
        var (document, source) = ReadTools.Open(path);
        return ReadTools.Report(() => AssistantReports.Modal(document, source));
    }
}
