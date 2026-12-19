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
    [Description("Quantitativos das barras do modelo, calculados pelo catálogo do Reação: por seção e material, número de barras, comprimento (m), volume (m³), volume de concreto (m³), peso (kN), massa (kg) e área de pintura (m², nula no concreto e em seção sem contorno no catálogo), mais os totais. Repita os números como vierem; não some nem estime.")]
    public static QuantityReport Quantities([Description(ReadTools.PathHelp)] string? path = null)
    {
        var (document, source) = ReadTools.Open(path);
        var lines = Catalogs.Quantities.Quantities.Of(ModelBridge.ToModel(document).Members);
        var rows = lines.Select(l => new QuantityInfo(l.Section, l.Material, l.Count, l.Length, l.Volume, l.ConcreteVolume, l.Weight, l.Mass,
            l.PaintArea)).ToList();
        var total = new QuantityTotal(rows.Sum(r => r.Barras), rows.Sum(r => r.Comprimento), rows.Sum(r => r.VolumeConcreto),
            rows.Sum(r => r.Peso), rows.Sum(r => r.Massa), rows.Sum(r => r.Pintura ?? 0), rows.Count(r => r.Pintura is null));
        return new QuantityReport(source, rows, total);
    }
}

/// <summary>Quantitativos: de que arquivo vieram, uma linha por seção e material e os totais.</summary>
public sealed record QuantityReport(string Arquivo, IReadOnlyList<QuantityInfo> Linhas, QuantityTotal Total);

/// <summary>Uma seção num material: barras, comprimento (m), volume e volume de concreto (m³), peso (kN), massa (kg), pintura (m²).</summary>
public sealed record QuantityInfo(string Secao, string Material, int Barras, double Comprimento, double Volume, double VolumeConcreto,
    double Peso, double Massa, double? Pintura);

/// <summary>Totais; a pintura soma só as linhas que a têm, e <c>LinhasSemPintura</c> diz quantas ficaram de fora.</summary>
public sealed record QuantityTotal(int Barras, double Comprimento, double VolumeConcreto, double Peso, double Massa, double Pintura,
    int LinhasSemPintura);
