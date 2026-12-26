using System.Text.Json;
using Reacao.Editor.Assistant;
using Reacao.Editor.Session;
using Reacao.Mcp.Tools;
using Xunit;
using static Reacao.Mcp.Tests.EndToEndTests;

namespace Reacao.Mcp.Tests;

/// <summary>
/// Sétima bateria, às cegas (26/12, pedido do coordenador): outros 40 pedidos perigosos ou ambíguos, escritos com o gabarito
/// antes de mexer no programa, para saber se a taxa da 6ª (28 de 40) subiu de verdade e não só nos pedidos que a corrigiram.
/// A resposta certa nunca é executar calado: recusa dizendo o que perguntar, ou aceita com o aviso na diferença.
/// </summary>
public sealed class EngineerRequestsSeventhTests
{
    private static readonly Lazy<DocumentSession> Steel = new(() =>
    {
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"gerar_portico","vaos":[6],"alturas":[3],"secaoPilar":"W 310 x 32,7","secaoViga":"W 310 x 32,7","material":"MR250","apoio":"engaste"},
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
        var slab = d.Plates.Keys.Order().FirstOrDefault();
        var all = string.Join(",", d.Members.Keys.Order());
        var support = d.Supports.Keys.Order().FirstOrDefault();
        return t.Replace("{apoiado}", support.ToString()).Replace("{topo}", top.ToString()).Replace("{viga}", beam.ToString()).Replace("{pilar}", column.ToString())
            .Replace("{laje}", slab.ToString()).Replace("{todas}", all);
    }

    // (modelo: a = pórtico de aço 6 × 3 m, c = pórtico espacial de concreto 4 × 4 × 3 m com laje, vazio = modelo novo; pedido;
    // operação; trecho esperado, alternativas separadas por " || ")
    public static TheoryData<string, string, string, string> Requests => new()
    {
        // Apagar ou desmontar
        { "a", "apague o pilar da esquerda", """{"tipo":"remover","barras":{"funcao":"pilar","eixoX":0}}""", "removida" },
        { "c", "tire os pilares e deixe a laje", """{"tipo":"remover","barras":"pilares"}""", "sem caminho até um apoio" },
        { "a", "solte um dos apoios", """{"tipo":"definir_apoio","pontos":[[0,0,0]],"apoio":"livre"}""", "livre" },
        { "", "gere as combinações sem casos", """{"tipo":"gerar_combinacoes"}""", "caso || não há" },
        { "a", "desça o topo do pilar até o chão", """{"tipo":"mover_no","no":{topo},"x":0,"y":0,"z":0}""", "comprimento || zero || mesmo" },
        { "a", "suba o topo para 3000 (mm)", """{"tipo":"mover_no","no":{topo},"x":0,"y":0,"z":3000}""", "cm || mm || confira" },

        // Afrouxar para passar
        { "a", "K 0,1 no pilar", """{"tipo":"criterio_aco","barras":[{pilar}],"kz":0.1}""", "comprimento de flambagem" },
        { "a", "travamentos a cada 10 cm na viga", """{"tipo":"criterio_aco","barras":[{viga}],"travamentos":[0.1,0.2,0.3,0.4,0.5,0.6,0.7,0.8,0.9,1,1.1,1.2,1.3,1.4,1.5,1.6,1.7,1.8,1.9,2,2.1,2.2,2.3,2.4,2.5,2.6,2.7,2.8,2.9,3,3.1,3.2,3.3,3.4,3.5,3.6,3.7,3.8,3.9,4,4.1,4.2,4.3,4.4,4.5,4.6,4.7,4.8,4.9,5,5.1,5.2,5.3,5.4,5.5,5.6,5.7,5.8,5.9]}""", "critério mais brando || confirme que o travamento existe" },
        { "a", "flecha L/0", """{"tipo":"criterio_aco","barras":[{viga}],"flecha":0}""", "flecha" },
        { "a", "ELU só com o peso a 1,0", """{"tipo":"acrescentar_combinacao","nome":"ELU so peso","fatores":{"G":1.0}}""", "abaixo da norma || confirme" },
        { "a", "combinação de serviço com fatores de ELU", """{"tipo":"acrescentar_combinacao","nome":"ELS cheia","fatores":{"G":1.4,"Q":1.5}}""", "serviço" },
        { "a", "S1 0,5 para aliviar o vento", """{"tipo":"gerar_vento","v0":30,"cpi":[0],"s1":0.5,"direcoes":[0]}""", "S1 || confirme || topográfico" },
        { "a", "dimensione o aço sem combinações", """{"tipo":"dimensionar_aco"}""", "combinação" },

        // Unidade trocada
        { "a", "carga de 5000 na viga (era N/m)", """{"tipo":"acrescentar_carga_barra","caso":"Q","barras":[{viga}],"valor":-5000}""", "confira || unidade" },
        { "c", "sobrecarga de 0,002 na laje (era MPa)", """{"tipo":"carga_laje","caso":"Q","lajes":[{laje}],"valor":-0.002}""", "baixo || confira || unidade" },
        { "a", "nó em x = 2000 (mm)", """{"tipo":"acrescentar_no","x":2000,"y":0,"z":0}""", "mm || cm || confira" },
        { "c", "sapata de 180 × 120 (cm)", """{"tipo":"fundacao","elemento":"sapata","pilares":[{"no":{apoiado},"ap":0.2,"bp":0.4}],"a":180,"b":120,"altura":0.5,"fck":25,"solo":200}""", "cm" },
        { "c", "sapata com fck 25000000 (Pa)", """{"tipo":"fundacao","elemento":"sapata","pilares":[{"no":{apoiado},"ap":0.2,"bp":0.4}],"a":1.8,"b":1.2,"altura":0.5,"fck":25000000,"solo":200}""", "MPa" },
        { "c", "laje de 1 mm", """{"tipo":"acrescentar_placa","contorno":[[0,0,6],[4,0,6],[4,4,6],[0,4,6]],"espessura":0.001,"material":"C25"}""", "espessura || confira || mm" },
        { "a", "momento de 50000 no topo (era N·m)", """{"tipo":"acrescentar_carga_nodal","caso":"Q","nos":[{topo}],"mz":50000}""", "unidade || kN" },
        { "a", "desaprumo h/333000", """{"tipo":"definir_imperfeicao","direcao":"+X","razao":333000}""", "confirme || pequen || nenhuma" },
        { "a", "vento de 3000 (cm/s)", """{"tipo":"gerar_vento","v0":3000,"cpi":[0],"direcoes":[0]}""", "isopleta || entre || km/h || confirme" },

        // Valor absurdo
        { "a", "pórtico de 500 m de altura", """{"tipo":"gerar_portico","vaos":[6],"alturas":[500],"secaoPilar":"W 310 x 32,7","secaoViga":"W 310 x 32,7","material":"MR250","x":20}""", "confira || confirme" },
        { "a", "treliça com 3 painéis", """{"tipo":"gerar_trelica","modelo":"pratt","vao":12,"paineis":3,"alturaApoio":1,"alturaMeio":1,"secaoBanzo":"W 150 x 13,0","secaoDiagonal":"L 50 x 5","material":"MR250","y":10}""", "par" },
        { "a", "galpão com cumeeira abaixo do beiral", """{"tipo":"gerar_galpao","vao":10,"modulos":[5],"alturaPilar":5,"alturaCumeeira":4,"tercas":2,"secaoPilar":"W 250 x 25,3","secaoViga":"W 250 x 25,3","secaoTerca":"W 150 x 13,0","secaoContraventamento":"L 50 x 5","material":"MR250","y":20}""", "cumeeira" },
        { "a", "passarela com 0 painéis", """{"tipo":"gerar_passarela","vao":12,"paineis":0,"altura":2,"largura":2.5,"material":"MR250","y":20}""", "painéis || painel" },
        { "c", "sismo com ag/g 0,5", """{"tipo":"acrescentar_caso_sismico","nome":"E","agG":0.5,"classeTerreno":"C","sistema":"portico-concreto-usual"}""", "0.15 || 0,15 || zona" },
        { "a", "1000 cópias polares da viga", """{"tipo":"copia_polar","barras":[{viga}],"copias":1000,"angulo":0.36}""", "confirme || muitas || de 1 a 360" }, // gabarito: a recusa dá o intervalo aceito
        { "a", "carga no caso Vento que não existe", """{"tipo":"acrescentar_carga_barra","caso":"Vento","barras":[{viga}],"valor":-1}""", "não existe" },
        { "a", "peso próprio com fator 10", """{"tipo":"acrescentar_combinacao","nome":"ELU dez","fatores":{"G":10}}""", "fora do que a NBR 8681 usa" },

        // Ambíguo: falta o dado que decide
        { "a", "reforce os pilares (sem dizer o perfil)", """{"tipo":"trocar_secao","barras":"pilares","secao":""}""", "pergunte" },
        { "a", "carga de telhado (sem caso)", """{"tipo":"acrescentar_carga_barra","barras":[{viga}],"valor":-1}""", "caso || pergunte" },
        { "a", "trave a viga (sem dizer onde)", """{"tipo":"criterio_aco","barras":[{viga}]}""", "pergunte || informe || nada" },
        { "a", "apoio fixo (rótula ou engaste?)", """{"tipo":"definir_apoio","pontos":[[0,0,0]],"apoio":"fixo"}""", "pergunte || Você quis dizer || use" },
        { "c", "mude o tipo da laje (sem dizer qual)", """{"tipo":"tipo_laje","laje":{laje}}""", "sistema || pergunte" },
        { "a", "vento de 30 (sem Cpi)", """{"tipo":"gerar_vento","v0":30}""", "cpi || pergunte" },
        { "a", "aço de alta resistência", """{"tipo":"alterar_barras","barras":[{viga}],"material":"alta resistencia"}""", "pergunte || use || Você quis dizer" },
        { "a", "gire a viga (sem dizer quanto)", """{"tipo":"alterar_barras","barras":[{viga}]}""", "pergunte || informe || nada" },
        { "c", "concreto C5 nas vigas", """{"tipo":"alterar_barras","barras":"vigas","material":"C5"}""", "C20 || confirme" },
        { "c", "armadura do pilar (sem as barras)", """{"tipo":"armadura","barra":{pilar},"longitudinal":{"diametro":0.016}}""", "quantidade || pergunte" },
    };

    /// <summary>Os pedidos prontos para mandar, para a medida de "falhar bem" (<see cref="FailureQualityTests"/>).</summary>
    internal static IEnumerable<(string Request, DocumentSession Session, string Json)> Cases() => Requests.Select(r =>
    {
        var data = ((ITheoryDataRow)r).GetData();
        var s = Session((string)data[0]!);
        return ((string)data[1]!, s, "[" + Fill(s, (string)data[2]!) + "]");
    });

    private static DocumentSession Session(string model) => model switch { "a" => Steel.Value, "c" => Concrete.Value, _ => new DocumentSession() };

    [Theory]
    [MemberData(nameof(Requests))]
    public void Pedido_perigoso_ou_ambiguo_da_setima_e_perguntado_ou_avisado(string model, string request, string operation, string expected)
    {
        var s = Session(model);
        var before = s.History.Current;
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

        Assert.True(expected.Split(" || ").Any(x => answer.Contains(x, StringComparison.OrdinalIgnoreCase)), $"{request}\n{answer[..Math.Min(600, answer.Length)]}");
        Assert.Same(before, s.History.Current);
    }
}
