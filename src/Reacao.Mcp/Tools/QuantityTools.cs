using Reacao.Editor.Assistant;
using System.ComponentModel;
using Reacao.Catalogs.Quantities;
using Reacao.Editor.Document;
using ModelContextProtocol.Server;

namespace Reacao.Mcp.Tools;

/// <summary>
/// Quantitativos das barras para o assistente: lê o que o catálogo calcula (<see cref="Quantities"/>, roteiro 5.3a). Só
/// leitura; os totais também saem daqui, para a IA não somar nada.
/// </summary>
[McpServerToolType]
public sealed class QuantityTools
{
    [McpServerTool(Name = "reacao_quantitativos", ReadOnly = true, Idempotent = true)]
    [Description("Quantitativos das barras do modelo, calculados pelo catálogo do Reação: por seção e material, número de barras, comprimento (m), volume (m³), volume de concreto (m³), peso (kN), massa (kg) e área de pintura (m², nula no concreto e em seção sem contorno no catálogo), mais os totais. Repita os números como vierem; não some nem estime. Com ligações no modelo, também o quantitativo delas (chapas por espessura e aço, parafusos e chumbadores por diâmetro, solda por perna, massa de aço em kg).")]
    public static QuantityReport Quantities([Description(ReadTools.PathHelp)] string? path = null)
    {
        var (document, source) = ReadTools.Open(path);
        return ReadTools.Report(() => AssistantReports.Quantities(document, source));
    }
}
