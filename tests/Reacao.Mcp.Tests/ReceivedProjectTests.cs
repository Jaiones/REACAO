using System.Text.Json;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Session;
using Reacao.Mcp.Tools;
using Xunit;
using static Reacao.Mcp.Tests.EndToEndTests;

namespace Reacao.Mcp.Tests;

/// <summary>
/// Obra pronta lançada só pelo assistente (refeitura do galpão 10 × 20 e da árvore de Natal da comparação de
/// memoriais): perfil fora do catálogo, tesoura sobre pilares, critérios de aço, combinações do memorial, números das
/// barras pela leitura e vento só nas barras. Os números de engenharia vêm do solver; os testes conferem que a
/// montagem pelo assistente chega ao mesmo modelo que a tela.
/// </summary>
public sealed class ReceivedProjectTests
{
    private static Proposal Propose(DocumentSession s, string json) =>
        Proposal.Create(s.Document, "teste", "", ProposalTools.Read(json));

    [Fact]
    public void Barra_nova_se_liga_ao_pilar_que_toca_e_ao_no_que_ja_esta_sobre_ela()
    {
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":0,"xf":0,"yf":0,"zf":6,"secao":"W 200 x 26,6","material":"ASTM A572 Grau 50","funcao":"pilar"},
             {"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":4,"xf":5,"yf":0,"zf":4,"secao":"W 200 x 26,6","material":"ASTM A572 Grau 50"},
             {"tipo":"acrescentar_barra","xi":2,"yi":-1,"zi":4,"xf":2,"yf":1,"zf":4,"secao":"W 200 x 26,6","material":"ASTM A572 Grau 50"}]
            """);
        var d = s.Document;
        // pilar dividido em z = 4 e viga dividida em x = 2 (cruzamento): nenhum nó solto sobre barra
        Assert.Equal(6, d.Members.Count);
        Assert.DoesNotContain(ReadTools.VerificationMessages(Save(s)), m => m.Codigo == "NO_SOBRE_BARRA");
    }

    [Fact]
    public void Tesoura_de_banzo_reto_sobre_pilares_sem_apoio_proprio_e_rigida()
    {
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":0,"xf":0,"yf":0,"zf":5.5,"secao":"W 200 x 26,6","material":"ASTM A572 Grau 50","funcao":"pilar"},
             {"tipo":"acrescentar_barra","xi":10,"yi":0,"zi":0,"xf":10,"yf":0,"zf":5.5,"secao":"W 200 x 26,6","material":"ASTM A572 Grau 50","funcao":"pilar"},
             {"tipo":"gerar_trelica","modelo":"pratt","vao":10,"paineis":20,"alturaApoio":0.5,"alturaMeio":1,"secaoBanzo":"U 150 x 50 x 4,75",
              "secaoDiagonal":"U 150 x 50 x 2,25","material":"ASTM A572 Grau 50","z":5,"banzo":"reto","apoios":false,"rigida":true},
             {"tipo":"definir_apoio","pontos":[[0,0,0],[10,0,0]],"apoio":"engaste"}]
            """);
        var d = s.Document;
        Assert.Equal(2, d.Supports.Count);
        // banzo superior em duas águas retas: z = 5,5 + 0,1·x até a cumeeira
        Assert.Contains(d.Nodes.Values, n => Math.Abs(n.X - 2.5) < 1e-9 && Math.Abs(n.Z - 5.75) < 1e-9);
        Assert.All(d.Members.Values, m => Assert.Equal(MemberBehavior.Frame, m.Behavior));
        // o trecho do pilar entre os banzos faz o montante: nenhuma barra repetida
        Assert.DoesNotContain(ReadTools.VerificationMessages(Save(s)), m => m.Codigo is "BARRAS_SOBREPOSTAS" or "NO_SOBRE_BARRA");
        var path = Save(s);
        Approve(s, """[{"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true},{"tipo":"gerar_combinacoes"}]""");
        path = Save(s);
        Assert.NotEmpty(ReadTools.Results(path).Estados);
    }

    [Fact]
    public void Perfil_fora_do_catalogo_entra_no_arquivo_e_e_verificado()
    {
        var s = new DocumentSession();
        var p = Propose(s, """[{"tipo":"perfil","designacao":"U 140 x 50 x 2,25","forma":"U-dobrado","cotas":{"bw":140,"bf":50,"t":2.25,"ri":2.25}}]""");
        Assert.Contains("cm²", p.Changes[0][0].Depois);
        Assert.True(p.Apply(s.History, [0]));
        Approve(s, """
            [{"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":0,"xf":3,"yf":0,"zf":0,"secao":"U 140 x 50 x 2,25","material":"ASTM A36","funcao":"viga"},
             {"tipo":"definir_apoio","pontos":[[0,0,0]],"apoio":"engaste"},
             {"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true},{"tipo":"gerar_combinacoes"}]
            """);
        var path = Save(s);
        Assert.Contains(ModelFile.Load(path).ProfileDefinitions, d => d.Designation == "U 140 x 50 x 2,25" && d.Shape == "U-dobrado");
        Assert.Equal("NBR 14762", DesignTools.Checks(path).Barras.Single().Norma);
        // forma ou cota errada e nome do catálogo recusam com a lista do que vale
        Assert.Contains("U-dobrado", Assert.Throws<ProposalException>(() => Propose(s, """[{"tipo":"perfil","designacao":"X","forma":"U torto","cotas":{"bw":1}}]""")).Message);
        Assert.Contains("bw, bf, t, ri", Assert.Throws<ProposalException>(() => Propose(s, """[{"tipo":"perfil","designacao":"X","forma":"U-dobrado","cotas":{"h":140}}]""")).Message);
        Assert.Throws<ProposalException>(() => Propose(s, """[{"tipo":"perfil","designacao":"W 200 x 26,6","forma":"I","cotas":{"d":200,"bf":100,"tw":5,"tf":8}}]"""));
    }

    [Fact]
    public void Composta_pela_proposta_guarda_a_disposicao_e_e_verificada()
    {
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":0,"xf":5,"yf":0,"zf":0,"material":"ASTM A36","funcao":"terca",
              "composta":{"perfil":"Ue 150 x 60 x 20 x 2,00","disposicao":"Duplo em I","ligacao":"soldada contínua"}},
             {"tipo":"definir_apoio","pontos":[[0,0,0]],"apoio":"engaste"},{"tipo":"definir_apoio","pontos":[[5,0,0]],"apoio":"rotula"},
             {"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true},{"tipo":"gerar_combinacoes"}]
            """);
        Assert.Equal("DoubleI", s.Document.Members.Values.Single().Section.Profile?.Arrangement);
        var r = DesignTools.Checks(Save(s));
        Assert.True(r.Barras.Count == 1, System.Text.Json.JsonSerializer.Serialize(r));
        Assert.NotEqual("não verificada", r.Barras[0].Situacao);
    }

    [Fact]
    public void Criterio_de_aco_e_combinacao_do_memorial_pelo_assistente()
    {
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":0,"xf":0,"yf":0,"zf":5,"secao":"W 200 x 26,6","material":"ASTM A572 Grau 50","funcao":"pilar"},
             {"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":5,"xf":4,"yf":0,"zf":5,"secao":"Redondo 12,70","material":"ASTM A572 Grau 50","tipoBarra":"contraventamento","funcao":"tirante"},
             {"tipo":"acrescentar_caso","nome":"PP","natureza":"permanente","pesoProprio":true},
             {"tipo":"acrescentar_caso","nome":"SC","natureza":"variavel"},
             {"tipo":"acrescentar_combinacao","nome":"ELU 1","fatores":{"PP":1.25,"SC":1.5}},
             {"tipo":"acrescentar_combinacao","nome":"ELS 1","fatores":{"PP":1,"SC":1}},
             {"tipo":"criterio_aco","barras":[1],"flambagemY":5,"ky":null,"kz":0.7,"lb":2.5,"flecha":300},
             {"tipo":"criterio_aco","barras":[2],"preTensionado":true}]
            """);
        var d = s.Document;
        var col = d.Members[1].Design!;
        Assert.Equal(5, col.BucklingY!.Length);
        Assert.Equal(0.7, col.BucklingZ!.Factor);
        Assert.Equal(2.5, col.LateralBuckling!.Top!.UnbracedLength);
        Assert.Equal(300, col.Deflection!.Total!.Ratio);
        Assert.True(d.Members[2].Design!.Pretensioned);
        Assert.Equal(["ELU 1", "ELS 1"], d.Combinations.Select(c => c.Name));
        // a do usuário fica quando as da norma são geradas
        Approve(s, """[{"tipo":"gerar_combinacoes"}]""");
        Assert.Contains(s.Document.Combinations, c => c.Name == "ELU 1" && c.Terms.Length == 2);

        Assert.Contains("não existe", Assert.Throws<ProposalException>(() => Propose(s, """[{"tipo":"acrescentar_combinacao","nome":"X","fatores":{"Q":1.4}}]""")).Message);
        Assert.Contains("Já existe", Assert.Throws<ProposalException>(() => Propose(s, """[{"tipo":"acrescentar_combinacao","nome":"elu 1","fatores":{"PP":1}}]""")).Message);
        Assert.Contains("não os dois", Assert.Throws<ProposalException>(() => Propose(s, """[{"tipo":"criterio_aco","barras":[1],"flambagemY":5,"ky":1}]""")).Message);
        Assert.Contains("dentro da barra", Assert.Throws<ProposalException>(() => Propose(s, """[{"tipo":"criterio_aco","barras":[1],"travamentos":[6]}]""")).Message);
    }

    [Fact]
    public void Numeros_das_barras_pela_secao_funcao_ou_caixa()
    {
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"gerar_portico","vaos":[5,5],"alturas":[3],"secaoPilar":"W 200 x 26,6","secaoViga":"W 310 x 32,7","material":"ASTM A572 Grau 50","apoio":"engaste"}]
            """);
        var path = Save(s);
        Assert.Equal(3, ReadTools.ListMembers(path, funcao: "pilar").Total);
        Assert.Equal(2, ReadTools.ListMembers(path, secao: "W 310 x 32,7").Numeros.Count);
        var left = ReadTools.ListMembers(path, caixa: [[-1, -1, -1], [5.1, 1, 4]]);
        Assert.Equal(3, left.Total); // dois pilares e a viga do primeiro vão
        Assert.Single(ReadTools.ListMembers(path, limite: 1).Barras);
        Assert.Throws<ModelContextProtocol.McpException>(() => ReadTools.ListMembers(path, secao: "W 999"));
        Assert.Throws<ModelContextProtocol.McpException>(() => ReadTools.ListMembers(path, funcao: "laje"));
    }

    [Fact]
    public void Vento_sem_panos_grava_so_os_dados_e_o_cordao_aumenta_a_forca_nas_barras()
    {
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":0,"xf":0,"yf":0,"zf":10,"secao":"Tubo Ø 114,30 x 4,75","material":"ASTM A572 Grau 50","funcao":"poste"},
             {"tipo":"definir_apoio","pontos":[[0,0,0]],"apoio":"engaste"},
             {"tipo":"gerar_vento","v0":35,"cpi":[],"categoria":"III","direcoes":[0]}]
            """);
        Assert.Equal(35, s.Document.Wind!.V0);
        Assert.DoesNotContain(s.Document.LoadCases, c => c.WindOrigin is not null);
        double Force(double extra)
        {
            var p = Propose(s, """[{"tipo":"vento_barras","barras":[1],"arranjo":"isoladas","direcoes":[0],"acrescimo":""" + extra.ToString(System.Globalization.CultureInfo.InvariantCulture) + "}]");
            var copy = new DocumentSession();
            copy.History.Reset(s.Document);
            Assert.True(p.Apply(copy.History, [0]));
            var r = ReadTools.Results(Save(copy), "Vento nas barras 0°", limite: 0);
            return Math.Abs(r.SomaReacoes![0]);
        }

        // largura 114,3 mm + 15 mm de cordão: força proporcional à largura exposta
        Assert.Equal((114.3 + 15) / 114.3, Force(0.015) / Force(0), 3);
        Assert.Contains("isoladas", Assert.Throws<ProposalException>(() => Propose(s, """[{"tipo":"vento_barras","barras":[1],"acrescimo":0.015}]""")).Message);
    }

    [Fact]
    public void Csv_de_ida_e_volta_guarda_o_tipo_e_a_resistencia_do_aco()
    {
        var steel = new Material("ASTM A500 Gr. B", 2e8, 77) { Kind = MaterialKind.Steel, Fy = 290_000, Fu = 400_000 };
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 3, 0, 0);
        model.AddMember(new Member(1, a, b, new Section("S", 0.001, 1e-6, 1e-6, 1e-6), steel));
        var back = ModelCsv.Read(ModelCsv.Write(model)).Model!.Members.First().Material;
        Assert.Equal((MaterialKind.Steel, 290_000.0, 400_000.0), (back.Kind, back.Fy!.Value, back.Fu!.Value));
        // CSV antigo, sem as colunas novas, continua lendo
        var old = ModelCsv.Write(model).Replace(";tipo;fy;fu", "").Replace(";Steel;290000;400000", "");
        Assert.Equal(MaterialKind.Unspecified, ModelCsv.Read(old).Model!.Members.First().Material.Kind);
    }

    [Fact]
    public void Pano_com_canto_fora_da_altura_das_tercas_avisa()
    {
        // Achado ao refazer o galpão: o canto do beiral digitado na altura do pilar (5,50 e não 5,525) deixou as terças
        // 24 mm fora do plano do pano, e o vento do telhado inteiro foi para a terça da cumeeira (flecha 3 vezes maior).
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":3,"xf":0,"yf":5,"zf":3,"secao":"W 200 x 26,6","material":"ASTM A572 Grau 50","funcao":"viga"},
             {"tipo":"acrescentar_barra","xi":1,"yi":0,"zi":3,"xf":1,"yf":5,"zf":3,"secao":"W 200 x 26,6","material":"ASTM A572 Grau 50","funcao":"terca"},
             {"tipo":"acrescentar_barra","xi":2,"yi":0,"zi":3,"xf":2,"yf":5,"zf":3,"secao":"W 200 x 26,6","material":"ASTM A572 Grau 50","funcao":"viga"},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"}]
            """);
        var wrong = """[{"tipo":"acrescentar_pano","contorno":[[0,0,3],[2,0,3.04],[2,5,3.04],[0,5,3]],"vao":[1,0,0],"caso":"Q","valor":1}]""";
        Assert.Contains(Propose(s, wrong).Changes[0], c => c.Alvo == "aviso" && c.Depois.Contains("fora do plano"));
        Assert.DoesNotContain(Propose(s, """[{"tipo":"acrescentar_pano","contorno":[[0,0,3],[2,0,3],[2,5,3],[0,5,3]],"vao":[1,0,0],"caso":"Q","valor":1}]""").Changes[0],
            c => c.Alvo == "aviso");
        // o pano errado aprovado aparece nas mensagens do modelo (e na revisão), apontando a terça
        Approve(s, wrong);
        var m = Assert.Single(ReadTools.VerificationMessages(Save(s)), m => m.Codigo == "PANO_FORA_DO_PLANO");
        Assert.StartsWith("Pano 1: 2 barra(s)", m.Texto); // a terça (20 mm) e a viga de x = 2 (40 mm)
        Assert.Contains("40 mm", m.Texto);
    }

    [Theory]
    [InlineData(4, "x")]
    [InlineData(4, "simples")]
    [InlineData(4, "k")]
    [InlineData(3, "x")]
    public void Torre_trelicada_gerada_equilibra_o_momento_do_vento_nas_montantes(int sides, string bracing)
    {
        // Torre reta, face b = 2 m, h = 10 m, 5 painéis, pés rotulados; 5 kN em X em cada nó do topo. Pelo método das
        // seções (Hibbeler, Estática, 12ª ed., cap. 6.4), o momento na base H·h sai em binário nas montantes: na torre
        // quadrada, as duas de barlavento e as duas de sotavento a ±b/2 dão Fz = ±H·h/(2·b) em cada pé.
        var s = new DocumentSession();
        Approve(s, $$"""
            [{"tipo":"gerar_torre","lados":{{sides}},"larguraBase":2,"larguraTopo":2,"altura":10,"paineis":5,"diagonal":"{{bracing}}",
              "secaoMontante":"Tubo Ø 88,90 x 3,00","secaoDiagonal":"Tubo Ø 42,20 x 2,65","material":"ASTM A572 Grau 50"},
             {"tipo":"acrescentar_caso","nome":"V","natureza":"vento"}]
            """);
        var d = s.Document;
        Assert.Equal(sides, d.Supports.Count);
        var top = d.Nodes.Values.Where(n => Math.Abs(n.Z - 10) < 1e-6).Select(n => n.Id).ToList();
        Assert.Equal(bracing == "k" ? 2 * sides : sides, top.Count); // no K, o meio de cada horizontal também
        top = [.. top.Where(id => d.Members.Values.Any(m => m.Design?.Role == MemberRole.Column && (m.Start.Id == id || m.End.Id == id)))];
        Approve(s, $$"""[{"tipo":"acrescentar_carga_nodal","caso":"V","nos":[{{string.Join(",", top)}}],"fx":5,"fy":0,"fz":0}]""");
        var r = ReadTools.Results(Save(s), "V", limite: 0);
        var total = 5.0 * sides;
        Assert.Equal(-total, r.SomaReacoes![0], 6);
        Assert.Equal(0, r.SomaReacoes[2], 6);
        if (sides == 4)
            Assert.All(r.Nos!.Where(n => n.Fz is not null), n => Assert.Equal(total * 10 / (2 * 2), Math.Abs(n.Fz!.Value), 3));
    }

    [Fact]
    public void Torre_afunilada_tem_a_face_do_topo_com_a_largura_pedida()
    {
        var s = new DocumentSession();
        var p = Propose(s, """
            [{"tipo":"gerar_torre","lados":4,"larguraBase":3,"larguraTopo":1,"altura":12,"paineis":6,"diagonal":"x",
              "secaoMontante":"Tubo Ø 88,90 x 3,00","secaoDiagonal":"Tubo Ø 42,20 x 2,65","material":"ASTM A572 Grau 50","apoio":"engaste"}]
            """);
        Assert.Contains(p.Changes[0], c => c.Alvo == "montantes" && c.Depois.StartsWith("24 barras"));
        Assert.True(p.Apply(s.History, [0]));
        var top = s.Document.Nodes.Values.Where(n => Math.Abs(n.Z - 12) < 1e-6).ToList();
        Assert.All(top, n => Assert.Equal(0.5, Math.Max(Math.Abs(n.X), Math.Abs(n.Y)), 9));
        var bottom = s.Document.Nodes.Values.Where(n => Math.Abs(n.Z) < 1e-6).ToList();
        Assert.All(bottom, n => Assert.Equal(1.5, Math.Max(Math.Abs(n.X), Math.Abs(n.Y)), 9));
        Assert.Contains("lados", Assert.Throws<ProposalException>(() => Propose(s, """[{"tipo":"gerar_torre","lados":2,"larguraBase":1,"larguraTopo":1,"altura":5,"paineis":2,"diagonal":"x","secaoMontante":"Tubo Ø 88,90 x 3,00","secaoDiagonal":"Tubo Ø 42,20 x 2,65","material":"ASTM A572 Grau 50"}]""")).Message);
        Assert.Contains("x, simples ou k", Assert.Throws<ProposalException>(() => Propose(s, """[{"tipo":"gerar_torre","lados":4,"larguraBase":1,"larguraTopo":1,"altura":5,"paineis":2,"diagonal":"w","secaoMontante":"Tubo Ø 88,90 x 3,00","secaoDiagonal":"Tubo Ø 42,20 x 2,65","material":"ASTM A572 Grau 50"}]""")).Message);
    }

    [Fact]
    public void Copia_polar_de_um_galho_funde_o_no_do_eixo()
    {
        // Galho = barra radial do eixo (0,0,3) até (1,0,2) e uma vertical sob a ponta; 3 cópias de 90°: 4 galhos que
        // dividem o nó do eixo (8 barras, 1 + 4·2 nós) e os 4 apoios da vertical.
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":3,"xf":1,"yf":0,"zf":2,"secao":"Tubo Ø 42,20 x 2,65","material":"ASTM A572 Grau 50"},
             {"tipo":"acrescentar_barra","xi":1,"yi":0,"zi":2,"xf":1,"yf":0,"zf":0,"secao":"Tubo Ø 42,20 x 2,65","material":"ASTM A572 Grau 50"},
             {"tipo":"definir_apoio","pontos":[[1,0,0]],"apoio":"rotula"}]
            """);
        Approve(s, """[{"tipo":"copia_polar","barras":[1,2],"copias":3,"angulo":90}]""");
        var d = s.Document;
        Assert.Equal(8, d.Members.Count);
        Assert.Equal(9, d.Nodes.Count);
        Assert.Equal(4, d.Supports.Count);
        Assert.Contains(d.Nodes.Values, n => Math.Abs(n.X) < 1e-9 && Math.Abs(n.Y - 1) < 1e-9 && Math.Abs(n.Z - 2) < 1e-9);
        Assert.Contains("mais de uma volta", Assert.Throws<ProposalException>(() => Propose(s, """[{"tipo":"copia_polar","barras":[1],"copias":5,"angulo":90}]""")).Message);
        Assert.Contains("Não existe a barra", Assert.Throws<ProposalException>(() => Propose(s, """[{"tipo":"copia_polar","barras":[99],"copias":1,"angulo":90}]""")).Message);
    }

    public static TheoryData<string, string> Generators() => new()
    {
        { """{"tipo":"gerar_galpao","vao":20,"modulos":[5,5,5,5],"alturaPilar":6,"alturaCumeeira":8,"tercas":3,"secaoPilar":"W 360 x 32,9","secaoViga":"W 360 x 32,9","secaoTerca":"W 150 x 13,0","secaoContraventamento":"L 50,80 x 4,76","material":"MR250","apoio":"rotula"}""",
          """{"tipo":"acrescentar_pano","contorno":[[0,0,6],[0,20,6],[10,20,8],[10,0,8]],"vao":[1,0,0.2]},{"tipo":"acrescentar_pano","contorno":[[10,0,8],[10,20,8],[20,20,6],[20,0,6]],"vao":[1,0,-0.2]}""" },
        { """{"tipo":"gerar_galpao","vao":15,"modulos":[6,6,6,6],"alturaPilar":7,"alturaCumeeira":8.5,"tercas":3,"secaoPilar":"W 360 x 44,6","secaoViga":"W 310 x 32,7","secaoTerca":"W 150 x 13,0","secaoContraventamento":"Redondo 15,88","material":"MR250","apoio":"engaste","mezanino":{"largura":5,"altura":3.5,"secaoViga":"W 310 x 32,7","secaoPilar":"W 200 x 26,6"}}""",
          """{"tipo":"acrescentar_pano","contorno":[[0,0,7],[0,24,7],[7.5,24,8.5],[7.5,0,8.5]],"vao":[1,0,0.2]},{"tipo":"acrescentar_pano","contorno":[[7.5,0,8.5],[7.5,24,8.5],[15,24,7],[15,0,7]],"vao":[1,0,-0.2]}""" },
        { """{"tipo":"gerar_galpao","vao":15,"modulos":[6,6,6],"alturaPilar":7,"alturaCumeeira":8.5,"tercas":3,"secaoPilar":"W 360 x 44,6","secaoViga":"W 310 x 32,7","secaoTerca":"W 150 x 13,0","secaoContraventamento":"Redondo 15,88","material":"MR250","apoio":"engaste","ponte":{"altura":5,"secaoViga":"W 410 x 46,1","distanciaRodas":2.5,"cargaMaxRoda":60,"cargaMinRoda":20,"cargaIcada":100,"pesoTrole":15,"passo":3}}""",
          """{"tipo":"acrescentar_pano","contorno":[[0,0,7],[0,18,7],[7.5,18,8.5],[7.5,0,8.5]],"vao":[1,0,0.2]},{"tipo":"acrescentar_pano","contorno":[[7.5,0,8.5],[7.5,18,8.5],[15,18,7],[15,0,7]],"vao":[1,0,-0.2]}""" },
        { """{"tipo":"gerar_predio_aco","vaosX":[8,8],"vaosY":[9],"alturas":[3.5,3.5],"secaoPilar":"HP 310 x 110,0","secaoViga":"W 460 x 60,0","secaoSecundaria":"W 360 x 51,0","secaoContraventamento":"W 200 x 26,6","material":"A572-50","laje":{"alturaForma":0.075,"espessuraCapa":0.075,"fck":25}}""",
          "" },
    };

    [Theory]
    [MemberData(nameof(Generators))]
    public void Panos_dos_geradores_carregam_todas_as_barras_do_plano(string generator, string panels)
    {
        // Galpão gerado com os panos do telhado pela linha do topo dos pilares e da cumeeira, como o roteiro do assistente
        // faz, e o prédio de aço com os panos que o gerador cria: nenhuma barra fora do plano nem carga concentrada numa
        // só (o erro do galpão refeito pelo assistente).
        var s = new DocumentSession();
        Approve(s, "[" + generator + (panels.Length > 0 ? "," + panels : "") + "]");
        Assert.NotEmpty(s.Document.LoadPanels);
        Approve(s, """[{"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"},{"tipo":"carga_pano","caso":"Q","valor":-1,"panos":[""" +
            string.Join(",", s.Document.LoadPanels.Keys) + "]}]");
        Assert.DoesNotContain(ReadTools.VerificationMessages(Save(s)), m => m.Codigo is "PANO_FORA_DO_PLANO" or "PANO_CARGA_CONCENTRADA");
    }

    [Fact]
    public void Pano_numa_direcao_com_tercas_fora_do_plano_acusa_a_carga_concentrada_na_que_ficou()
    {
        // Três terças a 1 m (x = 0, 1, 2) e o pano inclinado só passando pela de x = 0 e pela de x = 2: a do meio fica fora
        // e as de borda recebem 1 m cada, o dobro da faixa de 0,5 m.
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":3,"xf":0,"yf":5,"zf":3,"secao":"W 200 x 26,6","material":"ASTM A572 Grau 50","funcao":"terca"},
             {"tipo":"acrescentar_barra","xi":1,"yi":0,"zi":3.05,"xf":1,"yf":5,"zf":3.05,"secao":"W 200 x 26,6","material":"ASTM A572 Grau 50","funcao":"terca"},
             {"tipo":"acrescentar_barra","xi":2,"yi":0,"zi":3,"xf":2,"yf":5,"zf":3,"secao":"W 200 x 26,6","material":"ASTM A572 Grau 50","funcao":"terca"},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"},
             {"tipo":"acrescentar_pano","contorno":[[0,0,3],[2,0,3],[2,5,3],[0,5,3]],"vao":[1,0,0],"caso":"Q","valor":1}]
            """);
        var m = Assert.Single(ReadTools.VerificationMessages(Save(s)), m => m.Codigo == "PANO_CARGA_CONCENTRADA");
        Assert.Contains("1 m de largura de carga para 0,5 m de faixa", m.Texto); // texto em português, com vírgula em qualquer máquina
    }

    /// <summary>
    /// Prédio de concreto pequeno (18 × 10 m, 3 × 2 vãos, 5 pisos de 3 m, o predio-concreto-blocos-estacas dos testes de
    /// desempenho) lançado do zero pelo assistente, barra por barra como um projeto recebido: pilares 25×50, vigas 20×50,
    /// lajes de 12 cm, revestimento 1,5 e sobrecarga 2 kN/m², vento V0 35 nas fachadas, combinações, verificações, blocos
    /// de 3 estacas e memorial. Conferido à mão: as reações de G e Q fecham com o peso das barras e lajes mais as cargas de
    /// área (equilíbrio global; Martha, Análise de Estruturas, 2. ed., 2017, cap. 2).
    /// </summary>
    [Fact]
    public void Predio_de_concreto_lancado_barra_por_barra_ate_o_memorial()
    {
        double[] xs = [0, 6, 12, 18], ys = [0, 5, 10];
        var ops = new List<string>();
        string Bar(double xi, double yi, double zi, double xf, double yf, double zf, string sec, string role) =>
            FormattableString.Invariant($$"""{"tipo":"acrescentar_barra","xi":{{xi}},"yi":{{yi}},"zi":{{zi}},"xf":{{xf}},"yf":{{yf}},"zf":{{zf}},"secao":"{{sec}}","material":"C30","funcao":"{{role}}"}""");
        for (var k = 0; k < 5; k++)
            foreach (var x in xs)
                foreach (var y in ys)
                    ops.Add(Bar(x, y, 3 * k, x, y, 3 * k + 3, "Ret 25x50", "pilar"));
        for (var k = 1; k <= 5; k++)
        {
            foreach (var y in ys)
                for (var i = 0; i < 3; i++) ops.Add(Bar(xs[i], y, 3 * k, xs[i + 1], y, 3 * k, "Ret 20x50", "viga"));
            foreach (var x in xs)
                for (var j = 0; j < 2; j++) ops.Add(Bar(x, ys[j], 3 * k, x, ys[j + 1], 3 * k, "Ret 20x50", "viga"));
            for (var i = 0; i < 3; i++)
                for (var j = 0; j < 2; j++)
                    ops.Add(FormattableString.Invariant($$"""{"tipo":"acrescentar_placa","contorno":[[{{xs[i]}},{{ys[j]}},{{3 * k}}],[{{xs[i + 1]}},{{ys[j]}},{{3 * k}}],[{{xs[i + 1]}},{{ys[j + 1]}},{{3 * k}}],[{{xs[i]}},{{ys[j + 1]}},{{3 * k}}]],"espessura":0.12,"material":"C30","malha":1}"""));
        }
        var feet = string.Join(",", xs.SelectMany(x => ys.Select(y => FormattableString.Invariant($"[{x},{y},0]"))));
        ops.Add($$"""{"tipo":"definir_apoio","pontos":[{{feet}}],"apoio":"engaste"}""");
        var s = new DocumentSession();
        Approve(s, "[" + string.Join(",", ops) + "]");
        Assert.Equal((60, 85, 30, 12), (s.Document.Members.Values.Count(m => m.Start.Z != m.End.Z), s.Document.Members.Values.Count(m => m.Start.Z == m.End.Z), s.Document.Plates.Count, s.Document.Supports.Count));

        var plates = string.Join(",", s.Document.Plates.Keys);
        Approve(s, $$"""
            [{"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"},
             {"tipo":"carga_laje","caso":"G","lajes":[{{plates}}],"valor":-1.5},
             {"tipo":"carga_laje","caso":"Q","lajes":[{{plates}}],"valor":-2},
             {"tipo":"acrescentar_pano","contorno":[[0,0,0],[18,0,0],[18,0,15],[0,0,15]]},
             {"tipo":"acrescentar_pano","contorno":[[0,10,0],[18,10,0],[18,10,15],[0,10,15]]},
             {"tipo":"acrescentar_pano","contorno":[[0,0,0],[0,10,0],[0,10,15],[0,0,15]]},
             {"tipo":"acrescentar_pano","contorno":[[18,0,0],[18,10,0],[18,10,15],[18,0,15]]},
             {"tipo":"gerar_vento","v0":35,"cpi":[0.2,-0.3],"categoria":"II","grupoS3":3,"direcoes":[0,90]},
             {"tipo":"gerar_combinacoes"}]
            """);
        var bases = s.Document.Supports.Keys.Order().ToList();
        Approve(s, "[" + string.Join(",", bases.Select(n => $$"""
            {"tipo":"fundacao","elemento":"bloco","pilares":[{"no":{{n}},"ap":0.25,"bp":0.5}],"a":2.2,"b":2.2,"altura":0.8,"fck":30,
             "estacas":[[0.6928,0],[-0.3464,0.6],[-0.3464,-0.6]],"diametroEstaca":0.4,"cargaEstaca":500}
            """)) + "]");

        var d = s.Document;
        var path = Save(s);
        var folder = Directory.CreateTempSubdirectory("e2e-").FullName;
        try
        {
            var bars = d.Members.Values.Sum(m => m.Material.UnitWeight * m.Section.Area * m.Length);
            // A laje dentro das vigas conta uma vez só: 56 m de borda em meia largura e 38 m por dentro na largura toda.
            var slabs = 0.12 * 25 * (18 * 10 - 56 * 0.10 - 38 * 0.20) * 5;
            Assert.Equal(bars + slabs + 1.5 * 18 * 10 * 5, ReadTools.Results(path, "G").SomaReacoes![2], 1e-4 * (bars + slabs));
            Assert.Equal(2 * 18 * 10 * 5, ReadTools.Results(path, "Q").SomaReacoes![2], 1e-3);

            var checks = DesignTools.Checks(path, limite: 1000);
            Assert.Null(checks.Aviso);
            Assert.All(checks.Barras, b => Assert.Equal("NBR 6118", b.Norma));
            TestContext.Current.TestOutputHelper?.WriteLine($"resumo: {JsonSerializer.Serialize(checks.Resumo)}");
            var review = DesignTools.Review(path);
            Assert.Empty(review.CargasSemDestino);
            Assert.Empty(review.PanosSemVento);
            var foundations = FoundationTools.Foundations(path);
            Assert.Equal(12, foundations.Fundacoes.Count);
            Assert.All(foundations.Fundacoes, f => Assert.NotEmpty(f.Verificacoes!));
            foreach (var f in foundations.Fundacoes.Take(3))
                TestContext.Current.TestOutputHelper?.WriteLine($"bloco {f.Fundacao}: " + string.Join("; ", f.Verificacoes!.Select(v => $"{v.Verificacao} {v.Aproveitamento:0.00} {(v.Atende ? "ok" : "NÃO")}")));
            Assert.DoesNotContain(ReadTools.VerificationMessages(path), m => m.Codigo.StartsWith("PANO_", StringComparison.Ordinal));
            var memorial = ExportTools.Export("memorial", folder, "predio-concreto", path: path, nivel: "resumo");
            var text = File.ReadAllText(memorial.Gravados.Single());
            Assert.Contains("NBR 6118", text, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
            Directory.Delete(folder, true);
        }
    }

    /// <summary>
    /// Prédio de aço de 2 pisos com laje mista (16 × 9 m, vãos de 8 m, secundárias a cada 8/3 m) lançado do zero pelo
    /// assistente, sem o gerador: pilares engastados, principais em X contínuas e rígidas nos pilares (pórtico), vigas em Y
    /// e secundárias rotuladas e mistas (steel deck de 75 mm com capa de 75 mm), X nas fachadas de x = 0 e 16, panos
    /// numa direção, vento, combinações, verificações e memorial. Conferido à mão: as reações de G fecham com o piso mais o
    /// peso das barras e a secundária biapoiada leva M = w·L²/8 (Martha, Análise de Estruturas, 2. ed., 2017, cap. 3).
    /// </summary>
    [Fact]
    public void Predio_de_aco_com_laje_mista_lancado_sem_o_gerador_ate_o_memorial()
    {
        var ops = new List<string>();
        string Bar(double xi, double yi, double zi, double xf, double yf, double zf, string sec, string role, string? kind = null) =>
            FormattableString.Invariant($$"""{"tipo":"acrescentar_barra","xi":{{xi}},"yi":{{yi}},"zi":{{zi}},"xf":{{xf}},"yf":{{yf}},"zf":{{zf}},"secao":"{{sec}}","material":"A572-50","funcao":"{{role}}"{{(kind is null ? "" : $",\"tipoBarra\":\"{kind}\"")}}}""");
        double[] xs = [0, 8, 16], ys = [0, 9];
        foreach (var z in new[] { 0.0, 3.5 })
            foreach (var x in xs)
                foreach (var y in ys)
                    ops.Add(Bar(x, y, z, x, y, z + 3.5, "HP 250 x 62,0", "pilar"));
        foreach (var z in new[] { 3.5, 7.0 })
        {
            foreach (var y in ys)
                ops.Add(Bar(0, y, z, 16, y, z, "W 410 x 46,1", "viga"));
            foreach (var x in xs)
                ops.Add(Bar(x, 0, z, x, 9, z, "W 410 x 46,1", "viga"));
            foreach (var x in new[] { 8.0 / 3, 16.0 / 3, 8 + 8.0 / 3, 8 + 16.0 / 3 })
                ops.Add(Bar(x, 0, z, x, 9, z, "W 360 x 32,9", "viga"));
            foreach (var x in new[] { 0.0, 16 })
            {
                ops.Add(Bar(x, 0, z - 3.5, x, 9, z, "Redondo 25,40", "diagonal", "contraventamento"));
                ops.Add(Bar(x, 9, z - 3.5, x, 0, z, "Redondo 25,40", "diagonal", "contraventamento"));
            }
        }

        var feet = string.Join(",", xs.SelectMany(x => ys.Select(y => FormattableString.Invariant($"[{x},{y},0]"))));
        ops.Add($$"""{"tipo":"definir_apoio","pontos":[{{feet}}],"apoio":"engaste"}""");
        var s = new DocumentSession();
        Approve(s, "[" + string.Join(",", ops) + "]");
        var d = s.Document;
        // As diagonais se cruzam sem nó (cada X é um par de barras); as principais foram divididas pelas vigas que chegam nelas.
        var floorY = d.Members.Values.Where(m => m.Start.Z == m.End.Z && m.Start.X == m.End.X).Select(m => m.Id).ToList();
        var secondaries = floorY.Where(id => d.Members[id].Start.X % 8 != 0).ToList();
        Assert.Equal((12, 8, 14), (d.Members.Values.Count(m => m.Start.X == m.End.X && m.Start.Y == m.End.Y), secondaries.Count, floorY.Count));
        Assert.Equal(2 * 2 * 6, d.Members.Values.Count(m => m.Start.Z == m.End.Z && m.Start.Y == m.End.Y));

        string Ids(IEnumerable<int> ids) => string.Join(",", ids);
        var rods = d.Members.Values.Where(m => m.Section.Name.StartsWith("Redondo", StringComparison.Ordinal)).Select(m => m.Id).ToList();
        Approve(s, $$"""
            [{"tipo":"alterar_barras","barras":[{{Ids(floorY)}}],"rotulas":"ambas"},
             {"tipo":"viga_mista","barras":[{{Ids(floorY)}}],"criterio":"Vigas de piso mistas","espessura":0.075,"fck":25,"laje":"perpendicular",
              "alturaForma":0.075,"distancia":2.6667,"conectores":12},
             {"tipo":"diafragma","cotas":[3.5,7]},
             {"tipo":"criterio_aco","barras":[{{Ids(rods)}}],"preTensionado":true}]
            """);
        d = s.Document;
        Assert.All(floorY, id => Assert.Equal(EndConnection.Pinned, d.Members[id].ConnectionAtStart));

        var panels = new List<string>();
        foreach (var z in new[] { 3.5, 7.0 })
            for (var a = 0; a < 2; a++)
                panels.Add(FormattableString.Invariant($$"""{"tipo":"acrescentar_pano","contorno":[[{{8 * a}},0,{{z}}],[{{8 * a + 8}},0,{{z}}],[{{8 * a + 8}},9,{{z}}],[{{8 * a}},9,{{z}}]],"vao":[1,0,0]}"""));
        Approve(s, "[" + string.Join(",", panels) + """
            ,{"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"},
             {"tipo":"carga_pano","caso":"G","valor":-3.5},
             {"tipo":"carga_pano","caso":"Q","valor":-3},
             {"tipo":"acrescentar_pano","contorno":[[0,0,0],[16,0,0],[16,0,7],[0,0,7]]},
             {"tipo":"acrescentar_pano","contorno":[[0,9,0],[16,9,0],[16,9,7],[0,9,7]]},
             {"tipo":"acrescentar_pano","contorno":[[0,0,0],[0,9,0],[0,9,7],[0,0,7]]},
             {"tipo":"acrescentar_pano","contorno":[[16,0,0],[16,9,0],[16,9,7],[16,0,7]]},
             {"tipo":"gerar_vento","v0":30,"cpi":[0],"categoria":"IV","grupoS3":2,"direcoes":[0,90]},
             {"tipo":"gerar_combinacoes"}]
            """);

        d = s.Document;
        var path = Save(s);
        var folder = Directory.CreateTempSubdirectory("e2e-").FullName;
        try
        {
            var selfWeight = d.Members.Values.Sum(m => m.Material.UnitWeight * m.Section.Area * m.Length);
            Assert.Equal(3.5 * 16 * 9 * 2 + selfWeight, ReadTools.Results(path, "G").SomaReacoes![2], 1e-6 * 3.5 * 16 * 9 * 2);

            // Secundária do 1º piso em x = 8/3, na combinação última de G e Q de maior carga: w = γg·(3,5·8/3 + peso) + γq·3·8/3.
            var set = Reacao.Editor.Results.AnalysisRunner.Run(d, 0, TestContext.Current.CancellationToken);
            var forces = new Reacao.Editor.Results.ResultDesignForces(set);
            var (kg, kq) = (d.LoadCases.Single(c => c.Name == "G").Key, d.LoadCases.Single(c => c.Name == "Q").Key);
            var sec = d.Members.Values.Single(m => secondaries.Contains(m.Id) && Math.Abs(m.Start.X - 8.0 / 3) < 1e-3 && m.Start.Z == 3.5);
            double W(CombinationEntry c) => c.Terms.Sum(t => t.CaseKey == kg ? t.Factor * (3.5 * 8 / 3 + sec.Material.UnitWeight * sec.Section.Area)
                : t.CaseKey == kq ? t.Factor * 3 * 8 / 3 : 0);
            var combo = d.Combinations.Where(c => c.Kind == CombinationKind.UltimateNormal && c.Terms.All(t => t.CaseKey == kg || t.CaseKey == kq)).MaxBy(W)!;
            var hand = W(combo) * 81 / 8;
            var solver = forces.Stations(sec.Id, combo.Name).Max(f => Math.Max(Math.Abs(f.My), Math.Abs(f.Mz)));
            Assert.Equal(hand, solver, 0.03 * hand);

            var checks = DesignTools.Checks(path, limite: 1000);
            Assert.Null(checks.Aviso);
            TestContext.Current.TestOutputHelper?.WriteLine($"resumo: {JsonSerializer.Serialize(checks.Resumo)}");
            foreach (var b in checks.Barras.Where(b => b.Aproveitamento is not <= 1).Take(10))
                TestContext.Current.TestOutputHelper?.WriteLine(JsonSerializer.Serialize(b));
            // Vento só a 0° e 90°: as 4 diagonais do outro sentido de cada X nunca tracionam e ficam sem verificação.
            Assert.Equal((0, 4), (checks.Resumo!.NaoAtendem, checks.Resumo.NaoVerificadas));
            Assert.All(checks.Barras.Where(b => secondaries.Contains(b.No)), b => Assert.Contains(b.Notas, n => n.Contains("mista", StringComparison.OrdinalIgnoreCase)));
            var review = DesignTools.Review(path);
            Assert.Empty(review.CargasSemDestino);
            Assert.Empty(review.PanosSemVento);
            Assert.DoesNotContain(ReadTools.VerificationMessages(path), m => m.Codigo.StartsWith("PANO_", StringComparison.Ordinal));
            var memorial = ExportTools.Export("memorial", folder, "predio-aco", path: path, nivel: "resumo");
            Assert.Contains("NBR 8800", File.ReadAllText(memorial.Gravados.Single()), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
            Directory.Delete(folder, true);
        }
    }

    [Theory]
    [InlineData("""[{"tipo":"alterar_barras","barras":[1],"rotulas":"meio"}]""", "ambas, inicio, fim ou nenhuma")]
    [InlineData("""[{"tipo":"viga_mista","barras":[1],"criterio":"M","espessura":75,"fck":25,"distancia":3,"conectores":10,"alturaForma":0.075}]""", "em metros")]
    [InlineData("""[{"tipo":"viga_mista","barras":[1],"criterio":"M","espessura":0.075,"fck":25,"distancia":3,"conectores":10}]""", "alturaForma")]
    [InlineData("""[{"tipo":"viga_mista","barras":[2],"criterio":"M","espessura":0.1,"fck":25,"distancia":3,"conectores":10,"laje":"macica"}]""", "não são de aço")]
    [InlineData("""[{"tipo":"diafragma","cotas":[9]}]""", "pelo menos dois")]
    public void Rotula_viga_mista_e_diafragma_recusam_pedido_errado(string json, string reason)
    {
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":3,"xf":6,"yf":0,"zf":3,"secao":"W 310 x 32,7","material":"A572-50"},
             {"tipo":"acrescentar_barra","xi":0,"yi":2,"zi":3,"xf":6,"yf":2,"zf":3,"secao":"Ret 20x50","material":"C30"}]
            """);
        var e = Assert.Throws<ProposalException>(() => Propose(s, json));
        Assert.Contains(reason, e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Pano_pela_lista_de_barras_carrega_so_as_escolhidas()
    {
        // Oitão: a carga da parede (pano vertical em y = 0) vai só para a viga de cima, como no modelo da tela, e não para a
        // de baixo, que também está no plano. Soma: 2 kN/m² × 6 × 3 m = 36 kN na viga de cima.
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":3,"xf":6,"yf":0,"zf":3,"secao":"W 200 x 26,6","material":"A572-50","funcao":"viga"},
             {"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":0,"xf":6,"yf":0,"zf":0,"secao":"W 200 x 26,6","material":"A572-50","funcao":"viga"},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"}]
            """);
        var top = s.Document.Members.Values.Single(m => m.Start.Z == 3).Id;
        var p = Propose(s, $$"""[{"tipo":"acrescentar_pano","contorno":[[0,0,0],[6,0,0],[6,0,3],[0,0,3]],"caso":"Q","valor":-2,"barras":[{{top}}]}]""");
        Assert.Contains($"carga só nas barras {top}", p.Changes[0][0].Depois);
        Assert.True(p.Apply(s.History, [0]));
        var panel = Assert.Single(s.Document.LoadPanels.Values);
        Assert.Equal([top], panel.Members);
        var model = Reacao.Editor.Document.ModelBridge.ToModel(s.Document);
        var r = Reacao.Core.Preprocessing.PanelLoadDistribution.Distribute(model, model.LoadPanels.Single(), new PanelLoad(panel.Id, -2, LoadDirection.GlobalZ));
        Assert.All(r.Loads, l => Assert.Equal(top, l.Member.Id));
        Assert.Equal(-36, r.Loads.Sum(l => l.StartValue * ((l.EndPosition ?? l.Member.Length) - l.StartPosition)), 1e-6);
        Assert.Contains("inexistentes", Assert.Throws<ProposalException>(() => Propose(s, """[{"tipo":"acrescentar_pano","contorno":[[0,0,0],[6,0,0],[6,0,3],[0,0,3]],"barras":[99]}]""")).Message);
    }
}
