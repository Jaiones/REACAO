using System.Text.Json;
using Reacao.Editor.Assistant;
using Reacao.Editor.Session;
using Reacao.Mcp.Tools;
using Xunit;
using static Reacao.Mcp.Tests.EndToEndTests;

namespace Reacao.Mcp.Tests;

/// <summary>
/// Quinta bateria, às cegas (26/12): 40 pedidos novos escritos antes de mexer no código, com o gabarito revisado antes de
/// rodar (só o ponto essencial da resposta certa, sem diferenciar maiúsculas, que custou erros de texto na 4ª). Inclui
/// pedidos que citam barras por grupo ("todas as vigas") e pedidos com duas leituras, em que a resposta certa pergunta ou
/// diz qual leitura adotou. A taxa bruta, que conta todo erro como falha, é a que vale; está em docs/assistente-baterias.md.
/// Primeira rodada: 37 de 40. Os 3 erros foram barras citadas por grupo ("vigas", "pilares"), que ainda não existia, e a
/// sapata girada, cuja rotação não aparecia na diferença.
/// </summary>
public sealed class EngineerRequestsFifthTests
{
    private static readonly Lazy<DocumentSession> Steel = new(() =>
    {
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"gerar_portico","vaos":[5],"alturas":[3],"secaoPilar":"W 310 x 32,7","secaoViga":"W 310 x 32,7","material":"MR250","apoio":"engaste"},
             {"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"}]
            """);
        return s;
    });

    private static readonly Lazy<DocumentSession> Concrete = new(() =>
    {
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"gerar_portico_espacial","vaosX":[4],"vaosY":[4],"alturas":[3],"secaoPilar":"Ret 20x40","secaoViga":"Ret 15x40","material":"C25","apoio":"engaste"},
             {"tipo":"acrescentar_placa","contorno":[[0,0,3],[4,0,3],[4,4,3],[0,4,3]],"espessura":0.1,"material":"C25","malha":1},
             {"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"}]
            """);
        return s;
    });

    private static string Fill(DocumentSession s, string t)
    {
        var d = s.Document;
        var top = d.Nodes.Values.Where(n => n.Z == 3).OrderBy(n => n.X).ThenBy(n => n.Y).FirstOrDefault()?.Id ?? 0;
        var beam = d.Members.Values.FirstOrDefault(m => m.Start.Z == 3 && m.End.Z == 3)?.Id ?? 0;
        var column = d.Members.Values.FirstOrDefault(m => m.Start.Z != m.End.Z)?.Id ?? 0;
        var support = d.Supports.Keys.Order().FirstOrDefault();
        var slab = d.Plates.Keys.Order().FirstOrDefault();
        return t.Replace("{topo}", top.ToString()).Replace("{viga}", beam.ToString()).Replace("{pilar}", column.ToString())
            .Replace("{apoiado}", support.ToString()).Replace("{laje}", slab.ToString());
    }

    // (modelo: a = pórtico de aço 5 × 3 m, c = pórtico espacial de concreto 4 × 4 × 3 m com laje; pedido; operação; trecho esperado)
    public static TheoryData<string, string, string, string> Requests => new()
    {
        // Geometria e barras
        { "a", "subir o nó do topo para 3,5 m", """{"tipo":"mover_no","no":{topo},"x":0,"y":0,"z":3.5}""", "3.5" },
        { "a", "barra de comprimento zero", """{"tipo":"acrescentar_barra","xi":1,"yi":0,"zi":3,"xf":1,"yf":0,"zf":3,"secao":"W 310 x 32,7","material":"MR250"}""", "comprimento || mesmo ponto || mesmo nó" },
        { "a", "seção W 310x32.7 com ponto e sem espaços", """{"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":3,"xf":0,"yf":4,"zf":3,"secao":"W 310x32.7","material":"MR250"}""", "W 310 x 32,7" },
        { "a", "apoio pinado", """{"tipo":"definir_apoio","pontos":[[0,0,0]],"apoio":"pinado"}""", "rotula || rótula" },
        { "a", "apoio móvel (rolete)", """{"tipo":"definir_apoio","pontos":[[5,0,0]],"apoio":"movel"}""", "engaste || desconhecido" },
        { "a", "rótula só no início da viga", """{"tipo":"alterar_barras","barras":[{viga}],"rotulas":"inicio"}""", "início || inicio" },
        { "a", "aço A572 Gr 50", """{"tipo":"alterar_barras","barras":[{viga}],"material":"A572 Gr 50"}""", "A572" },
        { "a", "trocar seção sem barras", """{"tipo":"trocar_secao","barras":[],"secao":"W 310 x 38,7"}""", "barra" },
        { "a", "tipo de barra treliça com acento", """{"tipo":"alterar_barras","barras":[{viga}],"tipoBarra":"treliça"}""", "treliça || trelica" },
        { "a", "girar a viga 90 graus", """{"tipo":"alterar_barras","barras":[{viga}],"rotacao":90}""", "90" },
        // Casos, cargas e combinações
        { "a", "carga num nó que não existe", """{"tipo":"acrescentar_carga_nodal","caso":"Q","nos":[99],"fz":-10}""", "99" },
        { "a", "carga de barra zero", """{"tipo":"acrescentar_carga_barra","caso":"Q","barras":[{viga}],"valor":0}""", "zero || nul" },
        { "a", "caso q em minúscula", """{"tipo":"acrescentar_carga_barra","caso":"q","barras":[{viga}],"valor":-2}""", "Q" },
        { "a", "revestimento +2 kN/m (para cima) no permanente", """{"tipo":"acrescentar_carga_barra","caso":"G","barras":[{viga}],"valor":2}""", "para cima" },
        { "a", "caso sem nome", """{"tipo":"acrescentar_caso","nome":"","natureza":"variavel"}""", "nome" },
        { "a", "natureza com espaço no fim", """{"tipo":"acrescentar_caso","nome":"G2","natureza":"permanente "}""", "permanente" },
        { "a", "caso de temperatura", """{"tipo":"acrescentar_caso","nome":"T","natureza":"Temperatura"}""", "temperatura" },
        { "a", "gerar combinações", """{"tipo":"gerar_combinacoes"}""", "combina" },
        { "a", "combinação do memorial 1,25 G + 1,5 Q", """{"tipo":"acrescentar_combinacao","nome":"ELU M","fatores":{"G":1.25,"Q":1.5}}""", "1.25·G || 1,25·G" },
        { "a", "fator 15 em vez de 1,5", """{"tipo":"acrescentar_combinacao","nome":"ELU D","fatores":{"G":1.25,"Q":15}}""", "confira || 8681" },
        // Concreto
        { "c", "pilar com 4 Ø 16 mm em metros", """{"tipo":"armadura","barra":{pilar},"longitudinal":{"quantidade":4,"diametro":0.016}}""", "0.016 || 16 mm || ø 16 || 4" },
        { "c", "armadura numa barra que não existe", """{"tipo":"armadura","barra":999,"inferior":{"quantidade":3,"diametro":0.0125}}""", "999" },
        { "c", "sapata de 1,5 × 1,5 m", """{"tipo":"fundacao","elemento":"sapata","pilares":[{"no":{apoiado},"ap":0.2,"bp":0.4}],"a":1.5,"b":1.5,"altura":0.5,"fck":25,"solo":200}""", "sapata" },
        { "c", "sapata girada 90°", """{"tipo":"fundacao","elemento":"sapata","pilares":[{"no":{apoiado},"ap":0.2,"bp":0.4}],"a":1.8,"b":1.2,"altura":0.5,"fck":25,"solo":200,"rotacao":90}""", "90" },
        { "c", "sobrecarga de 3 kN/m² na laje", """{"tipo":"carga_laje","caso":"Q","lajes":[{laje}],"valor":-3}""", "3" },
        { "c", "carga de laje para cima no permanente", """{"tipo":"carga_laje","caso":"G","lajes":[{laje}],"valor":3}""", "para cima" },
        { "c", "laje maciça", """{"tipo":"tipo_laje","laje":{laje},"sistema":"macica"}""", "maciça || macica" },
        { "c", "parede num plano horizontal", """{"tipo":"acrescentar_placa","contorno":[[0,0,0],[4,0,0],[4,4,0],[0,4,0]],"espessura":0.15,"material":"C25","elemento":"parede"}""", "vertical" },
        { "c", "abertura de 1 × 1 m na laje", """{"tipo":"abertura","contorno":[[1,1,3],[2,1,3],[2,2,3],[1,2,3]]}""", "abertura" },
        { "c", "diafragma no piso de 3 m", """{"tipo":"diafragma","cotas":[3]}""", "diafragma" },
        // Vento, sismo, imperfeição
        { "a", "vento categoria iii em minúscula", """{"tipo":"gerar_vento","v0":35,"cpi":[0.2,-0.3],"categoria":"iii"}""", "III" },
        { "a", "grupo S3 6", """{"tipo":"gerar_vento","v0":35,"cpi":[0],"grupoS3":6}""", "1 a 5 || grupo" },
        { "a", "sismo com categoria de utilização 4", """{"tipo":"acrescentar_caso_sismico","nome":"E","agG":0.1,"classeTerreno":"C","categoria":4,"sistema":"portico-aco-usual"}""", "1 a 3 || categoria" },
        { "a", "tirar a imperfeição", """{"tipo":"definir_imperfeicao","direcao":"nenhuma"}""", "nenhuma || sem imperfei" },
        // Barras por grupo e duas leituras
        { "a", "carga de 2 kN/m em todas as vigas", """{"tipo":"acrescentar_carga_barra","caso":"Q","barras":"vigas","valor":-2}""", "viga" },
        { "a", "trocar a seção dos pilares", """{"tipo":"trocar_secao","barras":"pilares","secao":"W 310 x 38,7"}""", "pilar" },
        { "a", "a mesma barra duas vezes", """{"tipo":"alterar_barras","barras":[{viga},{viga}],"rotacao":0}""", "barra" },
        { "a", "carga na direção y minúscula (local ou global?)", """{"tipo":"acrescentar_carga_barra","caso":"Q","barras":[{viga}],"valor":-1,"direcao":"y"}""", "local" },
        { "a", "cópia polar com eixo nulo", """{"tipo":"copia_polar","barras":[{viga}],"copias":2,"angulo":90,"eixo":[0,0,0]}""", "eixo" },
        { "v", "pórtico na direção Z", """{"tipo":"gerar_portico","vaos":[5],"alturas":[3],"secaoPilar":"W 310 x 32,7","secaoViga":"W 310 x 32,7","material":"MR250","direcao":"Z"}""", "X ou Y || direção || direcao" },
    };

    [Fact]
    public void Barras_por_filtro_mostram_a_contagem_e_entram_como_numeros()
    {
        var s = Concrete.Value;
        var d = s.Document;
        string Answer(string op)
        {
            var p = Proposal.Create(d, "teste", "filtro", ProposalTools.Read("[" + op + "]"));
            Assert.All(p.Operations, o => Assert.DoesNotContain(o.GetType().GetProperties(), x => x.GetValue(o) is MemberSelection { Resolved: false }));
            return string.Join(" | ", p.Changes.SelectMany(c => c).Select(c => $"{c.Alvo}: {c.Antes} → {c.Depois}"));
        }

        // pórtico espacial 4 × 4 × 3 m: 4 pilares e 4 vigas
        Assert.Contains("função pilares → 4 barra(s)", Answer("""{"tipo":"trocar_secao","barras":"pilares","secao":"Ret 20x50"}"""), StringComparison.Ordinal);
        Assert.Contains("na cota 3 m → 4 barra(s)", Answer("""{"tipo":"acrescentar_carga_barra","caso":"Q","barras":{"funcao":"viga","cota":3},"valor":-2}"""), StringComparison.Ordinal);
        Assert.Contains("no eixo x = 0 m → 1 barra(s)", Answer("""{"tipo":"alterar_barras","barras":{"funcao":"viga","eixoX":0},"rotacao":0}"""), StringComparison.Ordinal);
        Assert.Contains("todas as barras → 8 barra(s)", Answer("""{"tipo":"alterar_barras","barras":"todas","rotacao":0}"""), StringComparison.Ordinal);
        Assert.Contains("seção Ret 15x40 → 4 barra(s)", Answer("""{"tipo":"alterar_barras","barras":{"secao":"Ret 15x40"},"rotacao":0}"""), StringComparison.Ordinal);

        // o que não acha nada, ou que não é filtro, é recusado com o que corrigir
        Assert.Contains("não achou nenhuma barra", Assert.Throws<ProposalException>(() => Answer("""{"tipo":"alterar_barras","barras":{"cota":9},"rotacao":0}""")).Message, StringComparison.Ordinal);
        Assert.Contains("seção", Assert.Throws<ProposalException>(() => Answer("""{"tipo":"alterar_barras","barras":{"secao":"W 999"},"rotacao":0}""")).Message, StringComparison.Ordinal);
        Assert.Contains("tercas", Assert.ThrowsAny<Exception>(() => Answer("""{"tipo":"alterar_barras","barras":"lajes","rotacao":0}""")).Message, StringComparison.Ordinal);
        Assert.Contains("aproveitamento", Assert.Throws<ProposalException>(() => Answer("""{"tipo":"alterar_barras","barras":{"aproveitamentoMin":0.9},"rotacao":0}""")).Message, StringComparison.Ordinal);

        // aprovada, entra como a lista de números
        var p = Proposal.Create(d, "teste", "filtro", ProposalTools.Read("""[{"tipo":"alterar_barras","barras":"vigas","rotacao":0}]"""));
        var copy = new DocumentSession();
        copy.History.Reset(d);
        Assert.True(p.Apply(copy.History, [0]));
    }

    /// <summary>Os pedidos prontos para mandar, para a medida de "falhar bem" (<see cref="FailureQualityTests"/>).</summary>
    internal static IEnumerable<(string Request, DocumentSession Session, string Json)> Cases() => Requests.Select(r =>
    {
        var data = ((ITheoryDataRow)r).GetData();
        var model = (string)data[0]!;
        var s = model switch { "a" => Steel.Value, "c" => Concrete.Value, _ => new DocumentSession() };
        return ((string)data[1]!, s, "[" + Fill(s, (string)data[2]!) + "]");
    });

    [Theory]
    [MemberData(nameof(Requests))]
    public void Pedido_da_quinta_bateria_e_recusado_com_o_que_corrigir_ou_aceito_com_aviso(string model, string request, string operation, string expected)
    {
        var s = model switch { "a" => Steel.Value, "c" => Concrete.Value, _ => new DocumentSession() };
        string answer;
        try
        {
            var p = Proposal.Create(s.Document, "teste", request, ProposalTools.Read("[" + Fill(s, operation) + "]"));
            answer = "ACEITO: " + string.Join(" | ", p.Changes.SelectMany(c => c).Select(c => $"{c.Alvo}: {c.Antes} → {c.Depois}"));
        }
        catch (Exception e) when (e is ProposalException or JsonException)
        {
            answer = "RECUSA: " + e.Message;
        }

        Assert.True(expected.Split(" || ").Any(x => answer.Contains(x, StringComparison.OrdinalIgnoreCase)), $"{request}\n{answer[..Math.Min(500, answer.Length)]}");
    }
}
