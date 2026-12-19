using System.ComponentModel;
using Reacao.Editor.Assistant;
using ModelContextProtocol.Server;

namespace Reacao.Mcp.Tools;

/// <summary>
/// CSV do modelo e dos resultados para o assistente (roteiro 6.3, ADR 0151). Só leitura: para trazer um CSV para o
/// modelo, o assistente propõe <c>importar_csv</c> pelo <c>reacao_propor</c>, e o usuário aprova na tela.
/// </summary>
[McpServerToolType]
public sealed class CsvTools
{
    [McpServerTool(Name = "reacao_csv", ReadOnly = true, Idempotent = true)]
    [Description("O modelo em CSV para planilha (ponto e vírgula, decimal com vírgula): materiais, seções pelas propriedades, nós, barras, apoios e cargas, cada tabela depois de uma linha '# título'. Com resultados = true, também os deslocamentos, reações e esforços dos casos e combinações calculados pelo solver. Entregue o texto como veio, sem refazer contas; para trazer um CSV para o modelo, proponha importar_csv.")]
    public static CsvReport Csv(
        [Description(ReadTools.PathHelp)] string? path = null,
        [Description("true para incluir os resultados calculados pelo solver")] bool resultados = false)
    {
        var (document, source) = ReadTools.Open(path);
        return ReadTools.Report(() => AssistantReports.Csv(document, source, resultados));
    }
}
