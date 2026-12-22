using System.ComponentModel;
using ModelContextProtocol.Server;
using Reacao.Editor.Assistant;

namespace Reacao.Mcp.Tools;

/// <summary>Concreto do modelo (quantitativo, lajes e punção) para o assistente. Só leitura.</summary>
[McpServerToolType]
public sealed class ConcreteTools
{
    [McpServerTool(Name = "reacao_concreto", ReadOnly = true, Idempotent = true)]
    [Description("Concreto do modelo calculado pelo Reação na NBR 6118:2023: quantitativo das vigas e pilares (volume em m³, fôrma em m², aço em kg pela lista de ferros, taxa em kg/m³ e aço por bitola), flexão das lajes maciças (momentos de Wood e Armer em kN·m/m e armaduras em cm²/m) e punção nos pilares que apoiam laje sem viga (F_Sd em kN, aproveitamento, se atende e armadura por contorno em cm²). Repita os números como vierem; não refaça contas.")]
    public static ConcreteReport Concrete([Description(ReadTools.PathHelp)] string? path = null)
    {
        var (document, source) = ReadTools.Open(path);
        return ReadTools.Report(() => AssistantReports.Concrete(document, source));
    }
}
