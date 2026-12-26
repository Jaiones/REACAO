using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Reacao.Core.IO;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;
using Reacao.Interop.Dxf;
using Reacao.Interop.Ifc;

namespace Reacao.Mcp.Tools;

/// <summary>O que a exportação gravou: os arquivos escritos e o que ficou de fora.</summary>
public sealed record ExportReport(string Arquivo, string Formato, IReadOnlyList<string> Gravados, IReadOnlyList<string> Avisos);

/// <summary>
/// Exporta o modelo em IFC (ADR 0150), DXF (ADR 0152) ou CSV (ADR 0151) pelo assistente. Só grava dentro da pasta que o
/// usuário indicou, com um nome simples, e não substitui arquivo existente sem pedido. O modelo não muda.
/// </summary>
[McpServerToolType]
public sealed class ExportTools
{
    [McpServerTool(Name = "reacao_exportar", Idempotent = true, Destructive = false)]
    [Description("Grava o memorial de cálculo em HTML (memorial) ou em PDF (pdf, o mesmo texto do HTML, como o botão da tela), no nível resumo, tecnico ou didatico, as planilhas de quantitativo (quantitativo: barras, peças e ligações como a tela de quantitativos e, com concreto, volume, fôrma e aço por elemento como a janela do Concreto), ou o modelo em IFC4 (modelo analítico), DXF (barras como linhas 3D, seção na camada) ou CSV (o mesmo de reacao_csv; com resultados = true, também um segundo arquivo com os resultados do solver). Só grava na pasta que o usuário indicou nesta conversa: nunca escolha a pasta por conta própria. Não substitui arquivo existente, a não ser com substituir = true a pedido do usuário. Devolva ao usuário os caminhos gravados e os avisos.")]
    public static ExportReport Export(
        [Description("memorial, pdf, quantitativo, ifc, dxf ou csv")] string formato,
        [Description("Pasta absoluta, já existente, que o usuário indicou para gravar")] string pasta,
        [Description("Nome do arquivo sem extensão; vazio para o nome do modelo")] string? nome = null,
        [Description("true só se o usuário pediu para substituir um arquivo existente")] bool substituir = false,
        [Description("CSV: true para gravar também os resultados calculados pelo solver")] bool resultados = false,
        [Description(ReadTools.PathHelp)] string? path = null,
        [Description("Memorial: resumo (cliente e prefeitura), tecnico (revisor) ou didatico (estudo)")] string nivel = "tecnico")
    {
        var format = (formato ?? "").Trim().ToLowerInvariant();
        if (format is not ("memorial" or "pdf" or "quantitativo" or "ifc" or "dxf" or "csv"))
            throw new McpException($"Formato \"{formato}\" desconhecido: use memorial, pdf, quantitativo, ifc, dxf ou csv.");
        if (string.IsNullOrWhiteSpace(pasta) || !Path.IsPathFullyQualified(pasta))
            throw new McpException("A pasta precisa ser um caminho absoluto indicado pelo usuário.");
        if (!Directory.Exists(pasta))
            throw new McpException($"Pasta não encontrada: {pasta}");

        var (document, source, file) = ReadTools.OpenWithFile(path);
        var name = string.IsNullOrWhiteSpace(nome) ? (file is null ? "modelo" : Path.GetFileNameWithoutExtension(file)) : nome.Trim();
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name is "." or ".." || name.Contains('/') || name.Contains('\\'))
            throw new McpException($"Nome \"{nome}\" inválido: use só o nome do arquivo, sem pasta.");

        var model = ModelBridge.ToModel(document);
        var files = new List<(string Path, Action<TextWriter> Write)>();
        var warnings = new List<string>();
        string Target(string suffix) => Path.Combine(Path.GetFullPath(pasta), name + suffix);
        switch (format)
        {
            case "ifc":
                var ifc = IfcExporter.Export(model, name);
                files.Add((Target(".ifc"), w => w.Write(ifc.Text)));
                warnings.AddRange(ifc.Warnings);
                break;
            case "memorial" or "pdf":
                var level = (nivel ?? "").Trim().ToLowerInvariant().Replace("é", "e", StringComparison.Ordinal).Replace("á", "a", StringComparison.Ordinal) switch
                {
                    "resumo" => Reacao.Codes.Memorial.ApostilaLevel.Summary,
                    "tecnico" => Reacao.Codes.Memorial.ApostilaLevel.Technical,
                    "didatico" => Reacao.Codes.Memorial.ApostilaLevel.Tutorial,
                    _ => throw new McpException($"Nível \"{nivel}\" desconhecido: use resumo, tecnico ou didatico."),
                };
                var html = AssistantReports.Memorial(document, level)
                    ?? throw new McpException("O modelo não calcula: veja reacao_mensagens_verificacao antes do memorial.");
                files.Add(format == "pdf"
                    ? (Target(".pdf"), w => Reacao.App.Services.MemorialPdf.Write(html, ((StreamWriter)w).BaseStream))
                    : (Target(".html"), w => w.Write(html)));
                break;
            case "quantitativo":
                // As mesmas planilhas da tela: barras, peças e ligações; e, com concreto no modelo, o da janela do Concreto.
                var steel = Reacao.Editor.Reports.QuantitiesCsv.Write(Reacao.Catalogs.Quantities.Quantities.Of(model.Members),
                    Reacao.Connections.Model.ConnectionQuantities.Of(model), Reacao.Catalogs.Quantities.Quantities.Pieces(model.Members, model.Pieces.Select(p => p.Members)),
                    Reacao.Catalogs.Quantities.Quantities.SteelMass(model.Members), Reacao.Catalogs.Quantities.Quantities.PlanArea(model.Members));
                files.Add((Target("-quantitativo.csv"), w => w.Write(steel)));
                if (model.Members.Any(m => Reacao.Codes.Concrete.ConcreteMemberDesigner.IsConcrete(m.Material)) || model.Plates.Count > 0 || model.Foundations.Count > 0)
                {
                    if (AssistantReports.ConcreteQuantities(document) is { } concrete)
                        files.Add((Target("-quantitativo-concreto.csv"), w => w.Write(Reacao.Editor.Reports.ConcreteQuantitiesCsv.Write(concrete))));
                    else
                        warnings.Add("O cálculo não rodou: a planilha do concreto (armadura) não foi gravada; veja as mensagens da verificação.");
                }

                break;
            case "dxf":
                var dxf = DxfModel.Export(model);
                files.Add((Target(".dxf"), w => w.Write(dxf)));
                break;
            default:
                var csv = AssistantReports.Csv(document, source);
                files.Add((Target(".csv"), w => w.Write(csv.Modelo)));
                if (resultados)
                {
                    var set = AssistantReports.Analyze(document);
                    if (!set.HasResults)
                        warnings.Add("O cálculo não rodou: os resultados não foram gravados (veja as mensagens da verificação).");
                    else // direto no arquivo: num modelo grande o texto não cabe numa string
                        files.Add((Target("-resultados.csv"), w => ResultsCsv.Write(w, SceneModel.Build(document), set)));
                }

                break;
        }

        if (!substituir && files.Select(f => f.Path).FirstOrDefault(File.Exists) is { } existing)
            throw new McpException($"Já existe {existing}: peça ao usuário outro nome ou a confirmação para substituir.");
        foreach (var (target, write) in files)
        {
            try
            {
                // CSV com BOM, como a exportação da tela, para o Excel ler os acentos.
                using var writer = new StreamWriter(target, false, format is "csv" or "memorial" or "quantitativo" ? new System.Text.UTF8Encoding(true) : new System.Text.UTF8Encoding(false));
                write(writer);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new McpException($"Não foi possível gravar {target}: {e.Message}");
            }
        }

        return new ExportReport(source, format, [.. files.Select(f => f.Path)], warnings);
    }
}
