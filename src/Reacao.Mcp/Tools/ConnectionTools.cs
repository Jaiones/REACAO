using System.ComponentModel;
using ModelContextProtocol.Server;
using Reacao.Editor.Assistant;

namespace Reacao.Mcp.Tools;

/// <summary>Ligações de aço do modelo para o assistente (formato 18, ADR 0242). Só leitura; para criar, acrescentar_ligacao.</summary>
[McpServerToolType]
public sealed class ConnectionTools
{
    [McpServerTool(Name = "reacao_ligacoes", ReadOnly = true, Idempotent = true)]
    [Description("Ligações de aço do modelo: tipo (chapa de cisalhamento, cantoneiras duplas, chapa de extremidade), nó, barra que apoia, barra apoiada, face do apoio, chapa ou cantoneiras, parafusos e soldas, em mm, e a verificação pela NBR 8800 calculada pelo Reação: combinação última que governa, V_Sd (kN), aproveitamento e se atende, ou o motivo de não verificar; Situacao é atende, não atende ou não verificada (nunca diga que uma ligação não verificada atende). Repita os números como vierem; não refaça contas. Para criar uma ligação, proponha acrescentar_ligacao com as medidas que o usuário der.")]
    public static ConnectionReport Connections(
        [Description(ReadTools.PathHelp)] string? path = null,
        [Description("Número de uma ligação para ver só ela, com a trilha da verificação; vazio para todas")] int? ligacao = null)
    {
        var (document, source) = ReadTools.Open(path);
        return ReadTools.Report(() => AssistantReports.Connections(document, source, ligacao));
    }
}
