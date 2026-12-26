using Reacao.Editor.Assistant;
using System.ComponentModel;
using Reacao.Codes.Stability;
using Reacao.Codes.Trail;
using Reacao.Editor.Results;
using ModelContextProtocol.Server;

namespace Reacao.Mcp.Tools;

/// <summary>
/// Estabilidade global para o assistente: o mesmo cálculo da aba Estabilidade global (roteiro 4.4d). O solver calcula o
/// modelo, o <see cref="StoreyBuilder"/> monta pavimentos e andares de cada combinação última e o
/// <see cref="GlobalStability"/> dá o γz e o α (NBR 6118, 15.5) e o B2 com a classificação da NBR 8800 (4.10.4). Só
/// leitura: a IA repete os números, nunca os produz.
/// </summary>
[McpServerToolType]
public sealed class StabilityTools
{
    [McpServerTool(Name = "reacao_estabilidade", ReadOnly = true, Idempotent = true)]
    [Description("Estabilidade global calculada pelo Reação sobre as combinações últimas do solver, em cada direção (X, Y) com força horizontal: γz e sua classificação (NBR 6118, 15.5), parâmetro α e o limite, B2 máximo dos andares e a classificação de deslocabilidade da NBR 8800 (4.10.4), com a trilha de cálculo nas que governam. Lista as combinações mais críticas primeiro, até o limite; Total diz quantas foram calculadas. Usa a imperfeição geométrica gravada no modelo, se houver. Repita os números como vierem; não calcule nem estime γz, α ou B2.")]
    public static StabilityReport Stability([Description(ReadTools.PathHelp)] string? path = null,
        [Description("Quantas linhas listar, das mais críticas para as menos (padrão 40)")] int limite = 40)
    {
        var (document, source) = ReadTools.Open(path);
        return ReadTools.Report(() => AssistantReports.Stability(document, source, limite));
    }

    [McpServerTool(Name = "reacao_reducao_sobrecarga", ReadOnly = true, Idempotent = true)]
    [Description("Redução da sobrecarga nos pilares pela NBR 6120:2019 (6.12), a mesma consulta da tela Análise > Redução de sobrecarga: pisos com o uso e se é redutível (Gravado = false quando são os de partida: o mais alto como cobertura e os demais redutíveis) e, em cada trecho de pilar, a força normal do caso pelo solver, o multiplicador e a força reduzida, com a maior redução primeiro até o limite. É consulta: o cálculo e as verificações seguem com a carga cheia; diga isso ao usuário. Para mudar o uso de um piso, proponha pisos_reducao. Repita os números como vierem.")]
    public static LoadReductionReport LoadReduction(
        [Description("Caso de carga (o variável primeiro, se faltar)")] string? caso = null,
        [Description(ReadTools.PathHelp)] string? path = null,
        [Description("Quantos trechos listar (padrão 40)")] int limite = 40)
    {
        var (document, source) = ReadTools.Open(path);
        return ReadTools.Report(() => AssistantReports.LoadReduction(document, source, caso, limite));
    }
}
