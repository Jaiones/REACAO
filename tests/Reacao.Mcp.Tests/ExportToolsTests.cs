using ModelContextProtocol;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Interop.Dxf;
using Reacao.Mcp.Tools;
using Xunit;

namespace Reacao.Mcp.Tests;

/// <summary>
/// Exportação pelo assistente: grava IFC, DXF e CSV só na pasta indicada, com o mesmo texto dos exportadores, e recusa
/// caminho relativo, nome com pasta e arquivo existente sem pedido de substituir.
/// </summary>
public sealed class ExportToolsTests
{
    private static (string Dir, string Path) Saved()
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 0, 0, 3);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), new Section("pilar", 0.16, 2e-3, 2e-3, 3e-3), new Material("C25", 2.5e7, 25, 1e7)));
        m.AddSupport(Support.Fixed(m.GetNode(1)));
        m.AddLoadCase(new LoadCase("Q")).Add(new NodalLoad(m.GetNode(2), Fx: 5));
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "reacao-exp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = System.IO.Path.Combine(dir, "pilar.reacao");
        ModelFile.Save(m, path);
        return (dir, path);
    }

    [Fact]
    public void Grava_os_tres_formatos_na_pasta_indicada()
    {
        var (dir, path) = Saved();

        var dxf = ExportTools.Export("DXF", dir, path: path);
        Assert.Equal([System.IO.Path.Combine(dir, "pilar.dxf")], dxf.Gravados);
        // O DXF leva a data de criação: confere pela volta (uma barra na camada da seção).
        var back = DxfModel.Import(File.ReadAllText(dxf.Gravados[0]), s => s == "pilar" ? new Section("pilar", 0.16, 2e-3, 2e-3, 3e-3) : null,
            new Material("C25", 2.5e7, 25, 1e7));
        Assert.Single(back.Model.Members);

        var ifc = ExportTools.Export("ifc", dir, "estrutura", path: path);
        Assert.Contains("IFCSTRUCTURALCURVEMEMBER", File.ReadAllText(ifc.Gravados.Single()));

        var csv = ExportTools.Export("csv", dir, resultados: true, path: path);
        Assert.Equal(2, csv.Gravados.Count);
        Assert.Equal(ModelCsv.Write(ModelFile.Load(path)), File.ReadAllText(csv.Gravados[0]));
        Assert.Contains("# Reações", File.ReadAllText(csv.Gravados[1]));
    }

    [Fact]
    public void Recusa_pasta_relativa_nome_com_pasta_e_arquivo_existente()
    {
        var (dir, path) = Saved();
        Assert.Throws<McpException>(() => ExportTools.Export("dxf", "saida", path: path));
        Assert.Throws<McpException>(() => ExportTools.Export("dxf", dir, "../fora", path: path));
        Assert.Throws<McpException>(() => ExportTools.Export("docx", dir, path: path));

        ExportTools.Export("dxf", dir, path: path);
        Assert.Throws<McpException>(() => ExportTools.Export("dxf", dir, path: path));
        Assert.Single(ExportTools.Export("dxf", dir, substituir: true, path: path).Gravados);
    }
}
