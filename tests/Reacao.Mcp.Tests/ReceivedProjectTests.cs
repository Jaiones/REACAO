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
// Fora do paralelo: outra sessão aberta ao mesmo tempo troca os perfis do arquivo no cadastro único do programa.
[Collection(nameof(AnalysisCacheTests))]
public sealed class ReceivedProjectTests
{
    private static Proposal Propose(DocumentSession s, string json) =>
        Proposal.Create(s.Document, "teste", "", JsonSerializer.Deserialize<ProposalOperation[]>(json, ProposalTools.JsonOptions)!);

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
}
