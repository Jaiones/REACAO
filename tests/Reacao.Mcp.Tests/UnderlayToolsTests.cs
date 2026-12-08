using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Tables;
using CSMath;
using ModelContextProtocol;
using Reacao.Core.IO;
using ModelUnderlay = Reacao.Core.Model.ModelUnderlay;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Mcp.Tools;
using Xunit;

namespace Reacao.Mcp.Tests;

/// <summary>
/// Leitura da máscara pelo assistente (ADR 0095). Desenho em cm (escala 0,01 m por unidade), base (0, 0) e origem
/// (5, 10, 3) m: um ponto (x, y) do desenho vai para (5 + 0,01·x, 10 + 0,01·y), cota 3. Conta fechada.
/// </summary>
public sealed class UnderlayToolsTests
{
    private static (string Model, string Drawing) Fixture(bool hideFurniture = true)
    {
        var dir = Path.Combine(Path.GetTempPath(), "reacao-mascara-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var dxf = Path.Combine(dir, "planta.dxf");

        var doc = new CadDocument();
        var eixos = new Layer("EIXOS");
        var pilares = new Layer("PILARES");
        var textos = new Layer("TEXTOS");
        var mobilia = new Layer("MOBILIA");
        doc.Entities.Add(new Line(new XYZ(0, 0, 0), new XYZ(1000, 0, 0)) { Layer = eixos });
        doc.Entities.Add(new Line(new XYZ(0, 0, 0), new XYZ(0, 600, 0)) { Layer = eixos });
        var pilar = new LwPolyline { IsClosed = true, Layer = pilares };
        foreach (var (x, y) in new[] { (990.0, 590.0), (1010.0, 590.0), (1010.0, 610.0), (990.0, 610.0) })
            pilar.Vertices.Add(new LwPolyline.Vertex(new XY(x, y)));
        doc.Entities.Add(pilar);
        doc.Entities.Add(new TextEntity { Value = "P1", InsertPoint = new XYZ(1000, 620, 0), Height = 15, Layer = textos });
        doc.Entities.Add(new Line(new XYZ(200, 200, 0), new XYZ(300, 200, 0)) { Layer = mobilia });
        DxfWriter.Write(dxf, doc);

        var underlay = new ModelUnderlay(dxf, 0.01, [0, 0], [5, 10, 3], true, hideFurniture ? ["MOBILIA"] : null);
        var model = UnderlayEdits.Add(underlay).Apply(ModelDocument.Empty());
        var reacao = Path.Combine(dir, "modelo.reacao");
        ModelFile.Save(ModelBridge.ToModel(model), reacao);
        return (reacao, dxf);
    }

    [Fact]
    public void Sem_camadas_devolve_so_o_resumo()
    {
        var (model, _) = Fixture();

        var info = Assert.Single(UnderlayTools.ReadUnderlay(model));

        Assert.Null(info.Linhas);
        Assert.Equal([5.0, 10.0, 3.0], info.Origem);
        Assert.Equal(2, info.Camadas.Single(c => c.Nome == "EIXOS").Linhas);
        Assert.Equal(4, info.Camadas.Single(c => c.Nome == "PILARES").Linhas);
        Assert.Equal(1, info.Camadas.Single(c => c.Nome == "TEXTOS").Textos);
        Assert.True(info.Camadas.Single(c => c.Nome == "MOBILIA").Oculta);
    }

    [Fact]
    public void Coordenadas_em_metros_do_modelo_pela_escala_base_e_origem()
    {
        var (model, _) = Fixture();

        var info = Assert.Single(UnderlayTools.ReadUnderlay(model, ["EIXOS", "TEXTOS"]));

        Assert.Contains(new SegmentInfo("EIXOS", 5, 10, 15, 10), info.Linhas!);
        Assert.Contains(new SegmentInfo("EIXOS", 5, 10, 5, 16), info.Linhas!);
        Assert.Equal(new TextInfo("TEXTOS", 15, 16.2, "P1"), Assert.Single(info.Textos!));
    }

    [Fact]
    public void Asterisco_traz_as_visiveis_e_a_oculta_so_pelo_nome()
    {
        var (model, _) = Fixture();

        var all = Assert.Single(UnderlayTools.ReadUnderlay(model, ["*"]));
        var hidden = Assert.Single(UnderlayTools.ReadUnderlay(model, ["MOBILIA"]));

        Assert.DoesNotContain(all.Linhas!, l => l.Camada == "MOBILIA");
        Assert.Equal(2 + 4, all.Linhas!.Count);
        Assert.Equal(new SegmentInfo("MOBILIA", 7, 12, 8, 12), Assert.Single(hidden.Linhas!));
    }

    [Fact]
    public void Regiao_recorta_o_pilar_e_o_rotulo()
    {
        var (model, _) = Fixture();

        var info = Assert.Single(UnderlayTools.ReadUnderlay(model, ["*"], [14.5, 15.5, 15.5, 16.5]));

        Assert.Equal(4, info.Linhas!.Count);
        Assert.All(info.Linhas!, l => Assert.Equal("PILARES", l.Camada));
        Assert.Equal("P1", Assert.Single(info.Textos!).Texto);
    }

    [Fact]
    public void Limite_corta_e_avisa()
    {
        var (model, _) = Fixture();

        var info = Assert.Single(UnderlayTools.ReadUnderlay(model, ["*"], limite: 3));

        Assert.Equal(3, info.Linhas!.Count);
        Assert.Contains("3 de 6 linhas", info.Aviso);
    }

    [Fact]
    public void Desenho_movido_e_achado_na_pasta_do_projeto_e_ausente_e_explicado()
    {
        var (model, dxf) = Fixture();
        var moved = Path.Combine(Path.GetTempPath(), "reacao-outro-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(moved);
        var other = Path.Combine(moved, "modelo.reacao");
        File.Copy(model, other); // o projeto foi para outra pasta (outro computador)
        var bytes = File.ReadAllBytes(dxf);
        File.Delete(dxf); // o caminho gravado não existe mais

        var e = Assert.Throws<McpException>(() => UnderlayTools.ReadUnderlay(other));
        Assert.Contains("não foi encontrado", e.Message);

        File.WriteAllBytes(Path.Combine(moved, "planta.dxf"), bytes); // o desenho posto ao lado do .reacao
        Assert.Equal(2, UnderlayTools.ReadUnderlay(other, ["EIXOS"]).Single().Linhas!.Count);
    }

    [Fact]
    public void Modelo_sem_mascara_e_entradas_invalidas_sao_explicados()
    {
        var dir = Path.Combine(Path.GetTempPath(), "reacao-sem-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var empty = Path.Combine(dir, "vazio.reacao");
        ModelFile.Save(ModelBridge.ToModel(ModelDocument.Empty()), empty);
        Assert.Contains("não tem máscara", Assert.Throws<McpException>(() => UnderlayTools.ReadUnderlay(empty)).Message);

        var (model, _) = Fixture();
        Assert.Throws<McpException>(() => UnderlayTools.ReadUnderlay(model, mascara: 2));
        Assert.Throws<McpException>(() => UnderlayTools.ReadUnderlay(model, ["*"], [10, 0, 0, 10]));
    }

    [Fact]
    public void Pontos_lidos_viram_proposta_que_fica_sobre_a_planta()
    {
        // O caminho do assistente: lê o eixo da planta e propõe a barra por coordenadas; nada entra sem aprovação.
        var (model, _) = Fixture();
        var eixo = UnderlayTools.ReadUnderlay(model, ["EIXOS"]).Single().Linhas!.First(l => l.Y1 == l.Y2);
        var session = new Editor.Session.DocumentSession();
        session.Open(model);

        var p = Proposal.Create(session.Document, "teste", "viga sobre o eixo da camada EIXOS",
            [new AddMemberOp(eixo.X1, eixo.Y1, 3, eixo.X2, eixo.Y2, 3, "W 150 x 13,0", "MR250")]);

        Assert.Empty(session.Document.Members);
        var member = Assert.Single(p.Preview.Members.Values);
        Assert.Equal((5.0, 10.0, 15.0), (member.Start.X, member.Start.Y, member.End.X));
    }

    [Fact]
    public void Mascara_em_pdf_vetorial_sai_em_metros_pela_escala_da_planta()
    {
        // Linha de 720 pt no papel (10 pol = 0,254 m) numa planta 1:100 = 25,4 m; origem (5, 10, 3) m.
        var builder = new UglyToad.PdfPig.Writer.PdfDocumentBuilder();
        builder.AddPage(UglyToad.PdfPig.Content.PageSize.A3).DrawLine(new UglyToad.PdfPig.Core.PdfPoint(0, 0), new UglyToad.PdfPig.Core.PdfPoint(720, 0));
        var dir = Path.Combine(Path.GetTempPath(), "reacao-pdf-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var pdf = Path.Combine(dir, "planta.pdf");
        File.WriteAllBytes(pdf, builder.Build());
        var underlay = new ModelUnderlay(pdf, 100 * Editor.Underlays.PdfDrawing.MetersPerPoint, [0, 0], [5, 10, 3], true, null);
        var reacao = Path.Combine(dir, "modelo.reacao");
        ModelFile.Save(ModelBridge.ToModel(UnderlayEdits.Add(underlay).Apply(ModelDocument.Empty())), reacao);

        var info = Assert.Single(UnderlayTools.ReadUnderlay(reacao, ["*"]));

        Assert.Equal("Página 1", Assert.Single(info.Camadas).Nome);
        Assert.Equal(new SegmentInfo("Página 1", 5, 10, 30.4, 10), Assert.Single(info.Linhas!));
    }
}
