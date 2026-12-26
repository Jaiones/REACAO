using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Mcp.Tools;
using Xunit;

namespace Reacao.Mcp.Tests;

/// <summary>CSV pelo assistente: a ferramenta devolve o mesmo texto do <see cref="ModelCsv"/> e, se pedidos, os resultados.</summary>
[Collection(nameof(AnalysisCacheTests))] // troca o limite do CSV, que é um só para o processo
public sealed class CsvToolsTests
{
    [Fact]
    public void Ferramenta_devolve_o_csv_do_arquivo()
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 0, 0, 3);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), new Section("pilar", 0.16, 2e-3, 2e-3, 3e-3), new Material("C25", 2.5e7, 25, 1e7)));
        m.AddSupport(Support.Fixed(m.GetNode(1)));
        var q = m.AddLoadCase(new LoadCase("Q"));
        q.Add(new NodalLoad(m.GetNode(2), Fx: 5));
        var dir = Path.Combine(Path.GetTempPath(), "reacao-mcp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "pilar.reacao");
        ModelFile.Save(m, path);

        Assert.Null(CsvTools.Csv(path).Resultados);
        var report = CsvTools.Csv(path, resultados: true);

        Assert.Equal(ModelCsv.Write(ModelFile.Load(path)), report.Modelo);
        Assert.Contains("# Reações", report.Resultados);
        Assert.Null(report.Aviso);

        // Resultados maiores do que cabe na conversa: a ferramenta para de montar o texto e manda gravar com reacao_exportar,
        // que grava o arquivo inteiro sem passar por uma string (o galpão com ponte rolante passava de 1 GB e esgotava a memória).
        var limit = Reacao.Editor.Assistant.AssistantReports.ResultsLimit;
        Reacao.Editor.Assistant.AssistantReports.ResultsLimit = report.Resultados!.Length - 1;
        try
        {
            var big = CsvTools.Csv(path, resultados: true);
            Assert.Null(big.Resultados);
            Assert.Contains("reacao_exportar", big.Aviso);
        }
        finally
        {
            Reacao.Editor.Assistant.AssistantReports.ResultsLimit = limit;
        }

        var saved = ExportTools.Export("csv", dir, "pilar", resultados: true, path: path);
        Assert.Equal(report.Resultados, File.ReadAllText(saved.Gravados[1]));
        Directory.Delete(dir, true);
    }
}
