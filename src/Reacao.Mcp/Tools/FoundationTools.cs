using System.ComponentModel;
using ModelContextProtocol.Server;
using Reacao.Editor.Assistant;

namespace Reacao.Mcp.Tools;

/// <summary>Fundações (formato 24) e armaduras editadas (formato 26) do modelo para o assistente. Só leitura.</summary>
[McpServerToolType]
public sealed class FoundationTools
{
    [McpServerTool(Name = "reacao_fundacoes", ReadOnly = true, Idempotent = true)]
    [Description("Fundações gravadas no modelo (sapata isolada, de divisa, associada, bloco sobre estacas; as sapatas corridas sob parede saem em sapatasCorridas): pilares, A, B e altura em mm, fck em MPa, solo admissível em kPa, estacas, armadura adotada, e a verificação pela NBR 6118 calculada pelo Reação com as reações de cada combinação (título, combinação, aproveitamento, se atende, notas) e a Situacao: não verificada quando não há verificação ou uma nota de erro a impediu; nunca diga que uma fundação não verificada atende. Também as armaduras editadas das vigas e pilares de concreto. Repita os números como vierem; não refaça contas. Fundações se criam na janela de Fundações.")]
    public static FoundationReport Foundations(
        [Description(ReadTools.PathHelp)] string? path = null,
        [Description("Número de uma fundação para ver só ela, com as trilhas das verificações; vazio para todas")] int? fundacao = null)
    {
        var (document, source) = ReadTools.Open(path);
        return ReadTools.Report(() => AssistantReports.Foundations(document, source, fundacao));
    }
}
