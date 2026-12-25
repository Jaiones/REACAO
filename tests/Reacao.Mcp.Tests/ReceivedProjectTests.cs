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
}
