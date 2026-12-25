using System.Text.Json;
using Reacao.Editor.Assistant;
using Reacao.Editor.Session;
using Reacao.Mcp.Tools;
using ModelContextProtocol;
using Xunit;
using static Reacao.Mcp.Tests.EndToEndTests;

namespace Reacao.Mcp.Tests;

/// <summary>
/// Pedidos errados pelo assistente: objeto que não existe, valor fora do domínio, nome desconhecido, unidade trocada e
/// modelo sem apoio. Cada um é recusado com uma mensagem (ou, se o valor pode ser real, aceito com o aviso da unidade na
/// diferença), nunca com uma falha do programa, e o modelo fica como estava.
/// </summary>
public sealed class InvalidInputTests
{
    private static readonly string[] Invalid =
    [
        """{"tipo":"acrescentar_no","x":"abc","y":0,"z":0}""",
        """{"tipo":"acrescentar_no","x":0,"y":0,"z":0}""",
        """{"tipo":"mover_no","no":999,"x":0,"y":0,"z":0}""",
        """{"tipo":"trocar_secao","barras":[999],"secao":"W 310 x 32,7"}""",
        """{"tipo":"trocar_secao","barras":[1],"secao":"W 999 x 1"}""",
        """{"tipo":"trocar_secao","barras":[],"secao":"W 310 x 32,7"}""",
        """{"tipo":"acrescentar_carga_nodal","caso":"Nao existe","nos":[1],"fx":1}""",
        """{"tipo":"acrescentar_carga_nodal","caso":"Q","nos":[999],"fx":1}""",
        """{"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":0,"xf":0,"yf":0,"zf":0,"secao":"W 310 x 32,7","material":"MR250"}""",
        """{"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":0,"xf":3,"yf":0,"zf":0,"secao":"W 310 x 32,7","material":"Inexistente"}""",
        """{"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":0,"xf":3,"yf":0,"zf":0,"secao":"XYZ","material":"MR250"}""",
        """{"tipo":"definir_apoio","pontos":[[50,50,50]],"apoio":"engaste"}""",
        """{"tipo":"definir_apoio","pontos":[[0,0,0]],"apoio":"voador"}""",
        """{"tipo":"gerar_portico","vaos":[-5],"alturas":[3],"secaoPilar":"W 310 x 32,7","secaoViga":"W 310 x 32,7","material":"MR250","apoio":"engaste"}""",
        """{"tipo":"gerar_portico","vaos":[5],"alturas":[0],"secaoPilar":"W 310 x 32,7","secaoViga":"W 310 x 32,7","material":"MR250","apoio":"engaste"}""",
        """{"tipo":"gerar_galpao","vao":-15,"modulos":[6],"alturaPilar":7,"alturaCumeeira":8,"tercas":3,"secaoPilar":"W 360 x 44,6","secaoViga":"W 310 x 32,7","secaoTerca":"W 150 x 13,0","secaoContraventamento":"Redondo 15,88","material":"MR250","apoio":"engaste"}""",
        """{"tipo":"gerar_galpao","vao":15,"modulos":[6],"alturaPilar":7,"alturaCumeeira":5,"tercas":3,"secaoPilar":"W 360 x 44,6","secaoViga":"W 310 x 32,7","secaoTerca":"W 150 x 13,0","secaoContraventamento":"Redondo 15,88","material":"MR250","apoio":"engaste"}""",
        """{"tipo":"gerar_galpao","vao":15,"naves":0,"modulos":[6],"alturaPilar":7,"alturaCumeeira":8,"tercas":3,"secaoPilar":"W 360 x 44,6","secaoViga":"W 310 x 32,7","secaoTerca":"W 150 x 13,0","secaoContraventamento":"Redondo 15,88","material":"MR250","apoio":"engaste"}""",
        """{"tipo":"gerar_galpao","vao":15,"modulos":[6],"alturaPilar":7,"alturaCumeeira":8,"tercas":-1,"secaoPilar":"W 360 x 44,6","secaoViga":"W 310 x 32,7","secaoTerca":"W 150 x 13,0","secaoContraventamento":"Redondo 15,88","material":"MR250","apoio":"engaste"}""",
        """{"tipo":"gerar_trelica","vao":0,"paineis":4,"altura":1,"secaoBanzo":"W 150 x 13,0","secaoDiagonal":"W 150 x 13,0","material":"MR250"}""",
        """{"tipo":"gerar_vento","v0":-30,"cpi":[0.2]}""",
        """{"tipo":"gerar_vento","v0":300,"cpi":[0.2]}""",
        """{"tipo":"gerar_vento","v0":30,"cpi":[]}""",
        """{"tipo":"gerar_vento","v0":30,"cpi":[0.2],"categoria":"IX"}""",
        """{"tipo":"gerar_vento","v0":30,"cpi":[0.2],"direcoes":[45]}""",
        """{"tipo":"alterar_barras","barras":[999]}""",
        """{"tipo":"definir_imperfeicao","direcao":"+Z","razao":333}""",
        """{"tipo":"definir_imperfeicao","direcao":"+X","razao":-1}""",
        """{"tipo":"acrescentar_caso_sismico","nome":"E","agG":5,"classeTerreno":"Z","sistema":"xx"}""",
        """{"tipo":"importar_csv","csv":"lixo"}""",
        """{"tipo":"acrescentar_placa","contorno":[[0,0,3],[1,0,3]],"espessura":0.1,"material":"C30"}""",
        """{"tipo":"acrescentar_placa","contorno":[[0,0,3],[5,0,3],[5,5,3],[0,5,3]],"espessura":-0.1,"material":"C30"}""",
        """{"tipo":"cor_caso","caso":"Q","cor":"vermelho"}""",
        """{"tipo":"cor_caso","caso":"X","cor":"#FF0000"}""",
        """{"tipo":"acrescentar_ligacao","ligacao":"xx","no":1,"apoio":1,"apoiada":2,"face":"mesa"}""",
        """{"tipo":"acrescentar_ligacao","ligacao":"chapa_cisalhamento","no":999,"apoio":1,"apoiada":2,"face":"mesa"}""",
        """{"tipo":"tipo_laje","laje":999,"sistema":"macica"}""",
        """{"tipo":"agrupar_barras","nome":"G","barras":[999]}""",
        """{"tipo":"unir_peca","barras":[1,999]}""",
        """{"tipo":"gerar_ligacoes","nos":[999]}""",
        """{"tipo":"modelo_ligacao","modelo":"inexistente","no":2,"apoio":1,"apoiada":2,"face":"mesa"}""",
        """{"tipo":"fundacao","elemento":"sapata","pilares":[{"no":999,"ap":0.2,"bp":0.4}],"a":2,"b":2,"altura":0.6,"fck":30,"solo":300}""",
        """{"tipo":"fundacao","elemento":"sapata","pilares":[{"no":1,"ap":0.2,"bp":0.4}],"a":-2,"b":2,"altura":0.6,"fck":30,"solo":300}""",
        """{"tipo":"fundacao","elemento":"sapata","pilares":[{"no":1,"ap":0.2,"bp":0.4}],"a":2,"b":2,"altura":0.6,"fck":30000,"solo":300}""",
        """{"tipo":"armadura","barra":999}""",
        """{"tipo":"armadura","barra":1,"inferior":{"quantidade":-2,"diametro":0.01}}""",
        """{"tipo":"criterio_madeira","barras":[1],"carregamento":9}""",
        """{"tipo":"acrescentar_caso","nome":"","natureza":"permanente"}""",
        """{"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"}""",
        """{"tipo":"acrescentar_caso","nome":"Z","natureza":"xxx"}""",
        """{"tipo":"acrescentar_carga_barra","caso":"Q","barras":[999],"valor":-1}""",
        """{"tipo":"acrescentar_carga_barra","caso":"Nada","barras":[1],"valor":-1}""",
        """{"tipo":"abertura","contorno":[[100,100,3],[101,100,3],[101,101,3]]}""",
        """{"tipo":"carga_laje","caso":"Q","lajes":[999],"valor":-1}""",
        """{"tipo":"acrescentar_pano","contorno":[[0,0,0],[1,0,0]]}""",
        """{"tipo":"carga_pano","caso":"Q","valor":-1}""",
        """{"tipo":"armadura_laje","laje":999}""",
        """{"tipo":"vento_dinamico","edificacao":"xx","ca":1.2}""",
        """{"tipo":"vento_barras","barras":[999]}""",
        """{"tipo":"cabo_laje","laje":999}""",
        """{"tipo":"gerar_grelha","vaosX":[-1],"vaosY":[1],"secao":"W 150 x 13,0","material":"MR250"}""",
        """{"tipo":"gerar_portico_espacial","vaosX":[5],"vaosY":[4],"alturas":[3],"secaoPilar":"Ret 20x40","secaoViga":"Ret 15x40","material":"C30","apoio":"xx"}""",
        """{"tipo":"gerar_predio_aco","vaosX":[8],"vaosY":[9],"alturas":[-3]}""",
        """{"tipo":"dimensionar_aco","grupos":"xx"}""",
        """{"tipo":"inexistente"}""",
    ];

    private static DocumentSession Frame()
    {
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"gerar_portico","vaos":[5],"alturas":[3],"secaoPilar":"W 310 x 32,7","secaoViga":"W 310 x 32,7","material":"MR250","apoio":"engaste"},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"}]
            """);
        return s;
    }

    private static Proposal Propose(DocumentSession s, string op) =>
        Proposal.Create(s.Document, "teste", "", JsonSerializer.Deserialize<ProposalOperation[]>("[" + op + "]", ProposalTools.JsonOptions)!);

    [Fact]
    public void Pedido_errado_e_recusado_com_mensagem_e_o_modelo_fica_como_estava()
    {
        var s = Frame();
        var before = s.Document;
        foreach (var op in Invalid)
        {
            var e = Record.Exception(() => Propose(s, op));
            Assert.True(e is ProposalException or JsonException, $"{op}: {e?.GetType().Name ?? "aceito"} {e?.Message}");
            Assert.False(string.IsNullOrWhiteSpace(e!.Message), op);
        }

        Assert.Same(before, s.Document);
        Assert.Contains("Já existe o nó", Assert.Throws<ProposalException>(() => Propose(s, """{"tipo":"acrescentar_no","x":0,"y":0,"z":0}""")).Message);
        Assert.Contains("C20 a C90", Assert.Throws<ProposalException>(() => Propose(s,
            """{"tipo":"fundacao","elemento":"sapata","pilares":[{"no":1,"ap":0.2,"bp":0.4}],"a":2,"b":2,"altura":0.6,"fck":30000,"solo":300}""")).Message);
    }

    [Theory]
    [InlineData("""{"tipo":"acrescentar_carga_nodal","caso":"Q","nos":[2],"fz":-50000}""", "N ou kgf")]
    [InlineData("""{"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":0,"xf":3000,"yf":0,"zf":0,"secao":"W 310 x 32,7","material":"MR250"}""", "mm ou cm")]
    [InlineData("""{"tipo":"gerar_portico","vaos":[5000],"alturas":[3000],"secaoPilar":"W 310 x 32,7","secaoViga":"W 310 x 32,7","material":"MR250","apoio":"engaste","y":10}""", "mm ou cm")]
    [InlineData("""{"tipo":"acrescentar_placa","contorno":[[0,0,3],[5,0,3],[5,5,3],[0,5,3]],"espessura":12,"material":"C30"}""", "em cm")]
    [InlineData("""{"tipo":"acrescentar_carga_barra","caso":"Q","barras":[1],"valor":-5000}""", "N/m ou kgf/m")]
    public void Valor_possivel_mas_suspeito_vem_com_o_aviso_da_unidade(string op, string hint)
    {
        var p = Propose(Frame(), op);
        Assert.Contains(p.Changes[0], c => c.Depois.Contains(hint, StringComparison.Ordinal));
    }

    [Fact]
    public void Leituras_com_pedido_errado_recusam_e_modelo_sem_apoio_nao_parece_verificado()
    {
        var s = Frame();
        var path = Save(s);
        var loose = new DocumentSession();
        Approve(loose, """
            [{"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":0,"xf":3,"yf":0,"zf":0,"secao":"W 310 x 32,7","material":"MR250"},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"},
             {"tipo":"acrescentar_carga_nodal","caso":"Q","nos":[2],"fz":-1},
             {"tipo":"gerar_combinacoes"}]
            """);
        var nosup = Save(loose);
        var dir = Directory.CreateTempSubdirectory("invalido-").FullName;
        try
        {
            Assert.Throws<McpException>(() => ReadTools.ReadModel("x.reacao"));
            Assert.Throws<McpException>(() => ReadTools.ReadModel("/tmp/nao-existe.reacao"));
            Assert.Throws<McpException>(() => ReadTools.Results(path, "Nada"));
            Assert.Throws<McpException>(() => DesignTools.Checks(path, barra: 999));
            Assert.Throws<McpException>(() => ConnectionTools.Connections(path, ligacao: 999));
            Assert.Throws<McpException>(() => ExportTools.Export("pdf", dir, path: path));
            Assert.Throws<McpException>(() => ExportTools.Export("memorial", dir, path: path, nivel: "xx"));

            // Sem apoio: nada calcula, e nenhuma resposta dá a entender que atende.
            Assert.Throws<McpException>(() => ExportTools.Export("memorial", dir, "m", path: nosup));
            Assert.Contains("não calcularam", DesignTools.Checks(nosup).Aviso);
            Assert.Contains("não foi calculado", StabilityTools.Stability(nosup).Aviso);
            Assert.Contains("não foi calculado", ConcreteTools.Concrete(nosup).Aviso);
            Assert.False(DesignTools.Review(nosup).Limpo);
            Assert.Empty(Directory.GetFiles(dir));
        }
        finally
        {
            File.Delete(path);
            File.Delete(nosup);
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Fundacao_e_ligacao_sem_verificacao_entram_na_revisao()
    {
        var s = Frame();
        Approve(s, """
            [{"tipo":"fundacao","elemento":"sapata","pilares":[{"no":1,"ap":0.2,"bp":0.4}],"a":2,"b":2,"altura":0.6,"fck":30,"solo":300},
             {"tipo":"gerar_ligacoes"}]
            """);
        var path = Save(s); // sem combinação: nada é verificado
        try
        {
            var review = DesignTools.Review(path);
            Assert.False(review.Limpo);
            Assert.Equal([1], review.VerificacoesOmitidas.FundacoesNaoVerificadas);
            Assert.NotEmpty(review.VerificacoesOmitidas.LigacoesNaoVerificadas);
            Assert.All(ConnectionTools.Connections(path).Ligacoes, c => Assert.Equal("não verificada", c.Situacao));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
