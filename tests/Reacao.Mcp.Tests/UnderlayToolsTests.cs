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
    private static (string Model, string Drawing) Fixture(bool hideFurniture = true, params Entity[] extra)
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
        foreach (var e in extra)
            doc.Entities.Add(e);
        DxfWriter.Write(dxf, doc);

        var underlay = new ModelUnderlay(dxf, 0.01, [0, 0], [5, 10, 3], true, hideFurniture ? ["MOBILIA"] : null);
        var model = UnderlayEdits.Add(underlay).Apply(ModelDocument.Empty());
        var reacao = Path.Combine(dir, "modelo.reacao");
        ModelFile.Save(ModelBridge.ToModel(model), reacao);
        return (reacao, dxf);
    }

    /// <summary>IFC de arquitetura como máscara (PR #1160): a leitura pelo assistente tentava abrir o .ifc como DWG e falhava.</summary>
    [Fact]
    public void IFC_de_arquitetura_le_a_planta_cortada_de_cada_pavimento()
    {
        var dir = Directory.CreateTempSubdirectory("mascara-ifc-").FullName;
        var ifc = Path.Combine(dir, "arquitetura.ifc");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Amostras", "arquitetura-2-pavimentos.ifc"), ifc);
        var reacao = Path.Combine(dir, "modelo.reacao");
        ModelFile.Save(ModelBridge.ToModel(UnderlayEdits.Add(new ModelUnderlay(ifc, 1, [0, 0], [0, 0, 0])).Apply(ModelDocument.Empty())), reacao);

        var info = Assert.Single(UnderlayTools.ReadUnderlay(reacao, ["Térreo · IfcWall"]));

        Assert.Contains(info.Camadas, c => c.Nome == "Pavimento 1 · IfcWall");
        // Mesmo comprimento de parede que a leitura do IFC dá (IfcPlanCutTests): 8,4 m no térreo, menos o vão de 0,9 m da
        // porta nas duas faces e mais os dois batentes de 0,2 m.
        Assert.Equal(8.4 - 2 * 0.9 + 2 * 0.2, info.Linhas!.Sum(l => double.Hypot(l.X2 - l.X1, l.Y2 - l.Y1)), 6);
    }

    /// <summary>
    /// Peso das paredes do IFC pelo assistente, como o botão da tela. Térreo: parede de 4 m, 20 cm e 3 m de altura sobre uma
    /// viga na cota 0; drywall da NBR 6120, Tabela 3, 0,5 kN/m² × 3 m = 1,5 kN/m.
    /// </summary>
    [Fact]
    public void IFC_de_arquitetura_da_o_peso_das_paredes_nas_vigas()
    {
        var dir = Directory.CreateTempSubdirectory("paredes-ifc-").FullName;
        var ifc = Path.Combine(dir, "arquitetura.ifc");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Amostras", "arquitetura-2-pavimentos.ifc"), ifc);
        var wall = Reacao.Interop.Ifc.IfcPlanCut.Read(File.ReadAllText(ifc)).Walls.Single(w => w.Storey == "Térreo");
        var beam = new AddMemberOp(wall.X1, wall.Y1, 0, wall.X2, wall.Y2, 0, "Ret 20x40", "C25", Funcao: "viga");
        var d = beam.ToEdit(ModelDocument.Empty()).Apply(ModelDocument.Empty());
        d = UnderlayEdits.Add(new ModelUnderlay(ifc, 1, [0, 0], [0, 0, 0])).Apply(d);

        var type = Assert.Single(UnderlayTools.WallLoads(d, null, ["Térreo"]).Types);
        Assert.Equal("Bloco cerâmico vazado (furo horizontal)", type.Material);
        var (ops, _, types, _) = UnderlayTools.WallLoads(d, null, ["Térreo"], new Dictionary<string, string> { [type.Tipo] = "drywall" });
        Assert.Equal(0.5, Assert.Single(types).Peso);
        var load = Assert.Single(Assert.Single(ops).Vigas);
        Assert.Equal(1.5, load.Peso, 6);
        Assert.Empty(ops[0].Lajes);

        Assert.Contains("desconhecido", Assert.Throws<McpException>(() => UnderlayTools.WallLoads(d, null, ["Térreo"], new Dictionary<string, string> { [type.Tipo] = "palha" })).Message);
        Assert.Contains("não está no IFC", Assert.Throws<McpException>(() => UnderlayTools.WallLoads(d, null, ["Térreo"], new Dictionary<string, string> { ["x"] = "drywall" })).Message);
        Assert.Contains("Nada a propor", Assert.Throws<McpException>(() => UnderlayTools.WallLoads(d, null, ["Térreo"], new Dictionary<string, string> { [type.Tipo] = "nenhum" })).Message);
    }

    /// <summary>Pilar de 20 cm a 1,4 m da parede do térreo (20 cm, eixo em y = 0,1): fora das paredes. O do eixo dela em x = 1 pega 10 cm da porta (x = 1 a 1,9).</summary>
    [Fact]
    public void IFC_de_arquitetura_confere_pilares_e_vigas()
    {
        var dir = Directory.CreateTempSubdirectory("interferencia-ifc-").FullName;
        var ifc = Path.Combine(dir, "arquitetura.ifc");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Amostras", "arquitetura-2-pavimentos.ifc"), ifc);
        var d = new AddMemberOp(2, 1.5, 0, 2, 1.5, 2.8, "Ret 20x20", "C25", Funcao: "pilar").ToEdit(ModelDocument.Empty()).Apply(ModelDocument.Empty());
        d = new AddMemberOp(1, 0.1, 0, 1, 0.1, 2.8, "Ret 20x20", "C25", Funcao: "pilar").ToEdit(d).Apply(d);
        d = UnderlayEdits.Add(new ModelUnderlay(ifc, 1, [0, 0], [0, 0, 0])).Apply(d);
        var path = Path.Combine(dir, "modelo.reacao");
        Reacao.Core.IO.ModelFile.Save(ModelBridge.ToModel(d), path);

        var reply = UnderlayTools.CheckArchitecture(path, ["Térreo"]);
        Assert.Equal(["Térreo"], reply.Pavimentos);
        Assert.Equal([("pilar_no_vao", 0.1), ("pilar_fora_das_paredes", 0)], reply.Interferencias.Select(i => (i.Tipo, i.Medida)));
        Assert.Equal([2, 1.5], reply.Interferencias[1].Ponto[..2]);
        Assert.Contains("0 a 0,5 m", Assert.Throws<McpException>(() => UnderlayTools.CheckArchitecture(path, folga: 2)).Message);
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

    private static LwPolyline Closed(string layer, params (double X, double Y)[] points)
    {
        var p = new LwPolyline { IsClosed = true, Layer = new Layer(layer) };
        foreach (var (x, y) in points)
            p.Vertices.Add(new LwPolyline.Vertex(new XY(x, y)));
        return p;
    }

    [Fact]
    public void Contornos_fechados_com_centro_e_medidas_pela_conta_fechada()
    {
        // Desenho em cm, escala 0,01, origem (5, 10). Pilar 20 × 20 centrado em (1000, 600) → (15, 16) m.
        // Círculo Ø 30 centrado em (0, 600) → (5, 16) m. L com vértices (0,0) (300,0) (300,100) (100,100) (100,300) (0,300):
        // retângulos 300 × 100 (centroide 150; 50) e 100 × 200 (centroide 50; 200) dão centroide (110; 110) → (6,1; 11,1) m.
        var (model, _) = Fixture(true,
            new Circle { Center = new XYZ(0, 600, 0), Radius = 15, Layer = new Layer("PILARES") },
            Closed("FUROS", (0, 0), (300, 0), (300, 100), (100, 100), (100, 300), (0, 300)),
            Closed("PAREDE", (2000, 0), (2020, 0), (2020, 20), (2000, 20)),
            new Line(new XYZ(2020, 20, 0), new XYZ(2100, 100, 0)) { Layer = new Layer("PAREDE") });

        var info = Assert.Single(UnderlayTools.ReadUnderlay(model, ["PILARES", "FUROS", "PAREDE", "EIXOS"]));

        var c = info.Contornos!;
        Assert.Equal(4, c.Count); // os eixos não fecham; o retângulo da PAREDE encosta numa linha e sai mesmo assim
        Assert.Equal(new ContourInfo("PILARES", "retangulo", 15, 16, 0.2, 0.2, null), c.Single(x => x.Camada == "PILARES" && x.Forma == "retangulo"));
        Assert.Equal(new ContourInfo("PAREDE", "retangulo", 25.1, 10.1, 0.2, 0.2, null), c.Single(x => x.Camada == "PAREDE"));
        var circle = c.Single(x => x.Forma == "circulo");
        Assert.Equal((5.0, 16.0, 0.3), (circle.X, circle.Y, circle.Diametro!.Value));
        var l = c.Single(x => x.Camada == "FUROS");
        Assert.Equal(("poligono", 6.1, 11.1, 3.0, 3.0), (l.Forma, l.X, l.Y, l.Largura, l.Altura));
    }

    [Fact]
    public void Contornos_que_dividem_um_lado_saem_os_dois()
    {
        // Dois pilares 20 × 20 lado a lado com o lado comum (pilar parede desenhado em dois trechos) e um eixo que
        // termina num canto: saem os dois quadrados, nem o retângulo de fora nem a linha solta. Escala 0,01, origem (5, 10).
        var (model, _) = Fixture(true,
            Closed("PP", (0, 0), (20, 0), (20, 20), (0, 20)),
            Closed("PP", (20, 0), (40, 0), (40, 20), (20, 20)),
            new Line(new XYZ(40, 20, 0), new XYZ(100, 20, 0)) { Layer = new Layer("PP") });

        var c = Assert.Single(UnderlayTools.ReadUnderlay(model, ["PP"])).Contornos!;

        Assert.Equal([(5.1, 10.1), (5.3, 10.1)], c.Select(x => (x.X, x.Y)).OrderBy(x => x.X));
        Assert.All(c, x => Assert.Equal("retangulo", x.Forma));
    }

    [Fact]
    public void Paredes_que_se_cruzam_fecham_a_sala_e_a_linha_sobre_o_pilar_nao_o_parte()
    {
        // Sala 300 × 100 desenhada com quatro linhas soltas que passam dos cantos (sem ponta comum): fecha pelo cruzamento,
        // centro (150, 50) → (6,5; 10,5) m. Pilar 20 × 20 em (500, 0)–(520, 20) com o eixo da parede passando no meio:
        // sai inteiro, centro (510, 10) → (10,1; 10,1) m, e não as duas metades. Escala 0,01, origem (5, 10).
        Line L(double x1, double y1, double x2, double y2) => new(new XYZ(x1, y1, 0), new XYZ(x2, y2, 0)) { Layer = new Layer("PAR") };
        var (model, _) = Fixture(true,
            L(-20, 0, 320, 0), L(-20, 100, 320, 100), L(0, -20, 0, 120), L(300, -20, 300, 120),
            Closed("PAR", (500, 0), (520, 0), (520, 20), (500, 20)),
            L(480, 10, 540, 10));

        var c = Assert.Single(UnderlayTools.ReadUnderlay(model, ["PAR"])).Contornos!;

        Assert.Equal(2, c.Count);
        Assert.Contains(new ContourInfo("PAR", "retangulo", 6.5, 10.5, 3, 1, null), c);
        Assert.Contains(new ContourInfo("PAR", "retangulo", 10.1, 10.1, 0.2, 0.2, null), c);
    }

    [Fact]
    public void Contorno_vira_pilar_no_centro_sem_a_ia_calcular()
    {
        // O caminho do assistente: pega o centro do contorno e propõe o pilar ali; a cota vem da máscara.
        var (model, _) = Fixture();
        var pilar = UnderlayTools.ReadUnderlay(model, ["PILARES"]).Single().Contornos!.Single();
        var session = new Editor.Session.DocumentSession();
        session.Open(model);

        var p = Proposal.Create(session.Document, "teste", "pilar no centro do contorno da camada PILARES",
            [new AddMemberOp(pilar.X, pilar.Y, 3, pilar.X, pilar.Y, 6, "W 150 x 13,0", "MR250", Funcao: "pilar")]);

        var m = Assert.Single(p.Preview.Members.Values);
        Assert.Equal((15.0, 16.0), (m.Start.X, m.Start.Y));
    }
}
