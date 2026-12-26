using System.Text.Json;
using Reacao.Editor.Assistant;
using Reacao.Editor.Session;
using Reacao.Mcp.Tools;
using Xunit;
using static Reacao.Mcp.Tests.EndToEndTests;

namespace Reacao.Mcp.Tests;

/// <summary>
/// Terceira bateria, de pedidos novos (geradores, sismo, imperfeição, madeira, pano, nós, critérios, grupos e
/// consultas), escrita depois dos consertos da segunda, sem olhar o código que os atende, e medida antes de qualquer
/// conserto. O trecho esperado é o que uma resposta certa precisa ter; "a || b" aceita qualquer um. Primeira rodada (26/12): 30 de 40 certos. Dos 10 errados, 6 eram
/// defeito do Reação (perfil com nome fora do catálogo sem os parecidos: a cantoneira "L 50 x 50 x 5" que o catálogo
/// guarda como "L 50 x 5", em 3 pedidos; nó movido para 300 m e grelha de 600 m aceitos calados; sistema sísmico com
/// erro de digitação sem sugestão) e 4 eram do texto esperado escrito aqui (o Reação respondeu certo com outras
/// palavras). As três taxas estão em docs/assistente-baterias.md.
/// </summary>
public sealed class EngineerRequestsThirdTests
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

    private static readonly Lazy<DocumentSession> Empty = new(() => new DocumentSession());

    private static int Top(DocumentSession s) => s.Document.Nodes.Values.Where(n => n.Z == 3).OrderBy(n => n.X).First().Id;
    private static int Beam(DocumentSession s) => s.Document.Members.Values.Single(m => m.Start.Z == 3 && m.End.Z == 3).Id;

    // (modelo: a = pórtico de aço, v = vazio; pedido; operação com {topo}, {viga}; trecho esperado)
    public static TheoryData<string, string, string, string> Requests => new()
    {
        // Geradores
        { "v", "galpão de 20 m com vão em cm", """{"tipo":"gerar_galpao","vao":2000,"modulos":[6,6],"alturaPilar":6,"alturaCumeeira":8,"tercas":4,"secaoPilar":"W 310 x 32,7","secaoViga":"W 310 x 32,7","secaoTerca":"U 152 x 12,2","secaoContraventamento":"L 50 x 5","material":"MR250"}""", "cm" },
        { "v", "galpão com cumeeira abaixo do pilar", """{"tipo":"gerar_galpao","vao":20,"modulos":[6,6],"alturaPilar":8,"alturaCumeeira":6,"tercas":4,"secaoPilar":"W 310 x 32,7","secaoViga":"W 310 x 32,7","secaoTerca":"U 152 x 12,2","secaoContraventamento":"L 50 x 5","material":"MR250"}""", "cumeeira" },
        { "v", "treliça pratt com painéis ímpares", """{"tipo":"gerar_trelica","modelo":"pratt","vao":12,"paineis":7,"alturaApoio":1,"alturaMeio":1,"secaoBanzo":"L 50 x 5","secaoDiagonal":"L 50 x 5","material":"MR250"}""", "par" },
        { "v", "treliça Howe maiúscula", """{"tipo":"gerar_trelica","modelo":"Howe","vao":12,"paineis":6,"alturaApoio":1,"alturaMeio":1.5,"secaoBanzo":"L 50 x 5","secaoDiagonal":"L 50 x 5","material":"MR250"}""", "ACEITO" },
        { "v", "pórtico espacial sem vãos em Y", """{"tipo":"gerar_portico_espacial","vaosX":[5,5],"alturas":[3],"secaoPilar":"W 310 x 32,7","secaoViga":"W 310 x 32,7","material":"MR250"}""", "vaosY" },
        { "v", "grelha com vão de 600 cm", """{"tipo":"gerar_grelha","vaosX":[600],"vaosY":[4],"secaoViga":"W 310 x 32,7","material":"MR250"}""", "cm" },
        { "v", "torre de 2 lados", """{"tipo":"gerar_torre","lados":2,"larguraBase":2,"larguraTopo":1,"altura":20,"paineis":10,"diagonal":"x","secaoMontante":"L 75 x 6","secaoDiagonal":"L 50 x 5","material":"MR250"}""", "3 || lados" },
        { "v", "torre mais larga no topo", """{"tipo":"gerar_torre","lados":4,"larguraBase":1,"larguraTopo":2,"altura":20,"paineis":10,"diagonal":"x","secaoMontante":"L 75 x 6","secaoDiagonal":"L 50 x 5","material":"MR250"}""", "topo" },
        { "v", "prédio de aço sem material", """{"tipo":"gerar_predio_aco","vaosX":[6],"vaosY":[6],"alturas":[3],"secaoPilar":"W 310 x 32,7","secaoViga":"W 310 x 32,7","secaoSecundaria":"W 200 x 15","secaoContraventamento":"L 75 x 6"}""", "Falta \"material\"" },
        { "v", "pórtico com altura negativa", """{"tipo":"gerar_portico","vaos":[5],"alturas":[-3],"secaoPilar":"W 310 x 32,7","secaoViga":"W 310 x 32,7","material":"MR250"}""", "altura" },
        // Sismo e imperfeição
        { "a", "sismo com ag/g 0,25", """{"tipo":"acrescentar_caso_sismico","nome":"E","agG":0.25,"classeTerreno":"C","sistema":"portico-aco-usual"}""", "0,15 || 0.15" },
        { "a", "sismo com terreno F", """{"tipo":"acrescentar_caso_sismico","nome":"E","agG":0.1,"classeTerreno":"F","sistema":"portico-aco-usual"}""", "estudo específico || A, B, C, D ou E" },
        { "a", "sismo com sistema digitado errado", """{"tipo":"acrescentar_caso_sismico","nome":"E","agG":0.1,"classeTerreno":"C","sistema":"portico-aco-usaul"}""", "Você quis dizer" },
        { "a", "imperfeição h/300 em +x minúsculo", """{"tipo":"definir_imperfeicao","direcao":"+x","razao":300}""", "+X" },
        { "a", "imperfeição com razão 0,003", """{"tipo":"definir_imperfeicao","direcao":"+X","razao":0.003}""", "333 || h/" },
        // Madeira
        { "a", "critério de madeira em barra de aço", """{"tipo":"criterio_madeira","barras":[{viga}],"carregamento":2,"umidade":1}""", "madeira" },
        { "a", "carregamento 6 na madeira", """{"tipo":"criterio_madeira","barras":[{viga}],"carregamento":6,"umidade":1}""", "não é de madeira || 1 a 5" },
        // Nós, barras, apoios
        { "a", "mover nó para 300 cm", """{"tipo":"mover_no","no":{topo},"x":0,"y":0,"z":300}""", "cm" },
        { "a", "mover nó que não existe", """{"tipo":"mover_no","no":99,"x":0,"y":0,"z":3}""", "99" },
        { "a", "acrescentar nó sem z", """{"tipo":"acrescentar_no","x":1,"y":0}""", "Falta \"z\"" },
        { "a", "trocar seção para perfil inexistente", """{"tipo":"trocar_secao","barras":[{viga}],"secao":"W 999 x 1"}""", "catálogo || não existe || desconhecid" },
        { "a", "trocar seção com W310x38,7", """{"tipo":"trocar_secao","barras":[{viga}],"secao":"W310x38,7"}""", "W 310 x 38,7" },
        { "a", "rótula nas duas pontas com 'as duas'", """{"tipo":"alterar_barras","barras":[{viga}],"rotulas":"as duas"}""", "ambas" },
        { "a", "função de terça com acento", """{"tipo":"alterar_barras","barras":[{viga}],"funcao":"terça"}""", "terca || terça" },
        { "a", "girar a barra 9000 graus", """{"tipo":"alterar_barras","barras":[{viga}],"rotacao":9000}""", "graus || rotação" },
        { "a", "apoio num ponto sem nó", """{"tipo":"definir_apoio","pontos":[[2.5,0,7]],"apoio":"engaste"}""", "nó" },
        // Pano, casos, cargas
        { "a", "pano com contorno de 2 pontos", """{"tipo":"acrescentar_pano","contorno":[[0,0,3],[5,0,3]],"caso":"Q","valor":-1}""", "três cantos || 3 pontos" },
        { "a", "caso de vento com acento e maiúscula", """{"tipo":"acrescentar_caso","nome":"V1","natureza":"Vento"}""", "vento" },
        { "a", "peso próprio num caso variável", """{"tipo":"acrescentar_caso","nome":"Q2","natureza":"variavel","pesoProprio":true}""", "permanente" },
        { "a", "caso com nome repetido", """{"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"}""", "Já existe || já existe" },
        { "a", "carga nodal em caso que não existe", """{"tipo":"acrescentar_carga_nodal","caso":"SC","nos":[{topo}],"fz":-10}""", "SC" },
        { "a", "momento de 5000 kN·m (era kgf·m)", """{"tipo":"acrescentar_carga_nodal","caso":"Q","nos":[{topo}],"my":5000}""", "kgf || N·m" },
        // Critérios, grupos, ligações
        { "a", "flecha L/0", """{"tipo":"criterio_aco","barras":[{viga}],"flecha":0}""", "flecha" },
        { "a", "travamento fora da barra", """{"tipo":"criterio_aco","barras":[{viga}],"travamentos":[7]}""", "5 || comprimento" },
        { "a", "agrupar com barra inexistente", """{"tipo":"agrupar_barras","nome":"V","barras":[{viga},99]}""", "99" },
        { "a", "unir em peça barras que não seguem em linha", """{"tipo":"unir_peca","barras":[1,{viga}]}""", "alinhad || linha || cadeia" },
        { "a", "dimensionar grupos por 'tipos'", """{"tipo":"dimensionar_aco","grupos":"tipos"}""", "tipo" },
        { "a", "ligações nos nós 99", """{"tipo":"gerar_ligacoes","nos":[99]}""", "99" },
        { "a", "cor do caso por nome", """{"tipo":"cor_caso","caso":"Q","cor":"vermelho"}""", "#RRGGBB || #" },
        { "a", "cantoneira escrita com as duas abas", """{"tipo":"trocar_secao","barras":[{viga}],"secao":"L 50 x 50 x 5"}""", "L 50 x 5" },
        { "a", "combinação ELS com fator 1,5", """{"tipo":"acrescentar_combinacao","nome":"ELS 1","fatores":{"Q":"1,5"}}""", "ponto decimal" },
    };

    /// <summary>Os pedidos prontos para mandar, para a medida de "falhar bem" (<see cref="FailureQualityTests"/>).</summary>
    internal static IEnumerable<(string Request, DocumentSession Session, string Json)> Cases() => Requests.Select(r =>
    {
        var (model, request, operation) = ((string)((Xunit.ITheoryDataRow)r).GetData()[0]!, (string)((Xunit.ITheoryDataRow)r).GetData()[1]!, (string)((Xunit.ITheoryDataRow)r).GetData()[2]!);
        var s = model == "a" ? Steel.Value : Empty.Value;
        var json = model == "a" ? operation.Replace("{topo}", Top(s).ToString()).Replace("{viga}", Beam(s).ToString()) : operation;
        return (request, s, "[" + json + "]");
    });

    [Theory]
    [MemberData(nameof(Requests))]
    public void Pedido_da_terceira_bateria_e_recusado_com_o_que_corrigir_ou_aceito_com_aviso(string model, string request, string operation, string expected)
    {
        var s = model == "a" ? Steel.Value : Empty.Value;
        string Fill(string t) => model == "a" ? t.Replace("{topo}", Top(s).ToString()).Replace("{viga}", Beam(s).ToString()) : t;
        string answer;
        try
        {
            var p = Proposal.Create(s.Document, "teste", request, ProposalTools.Read("[" + Fill(operation) + "]"));
            answer = "ACEITO: " + string.Join(" | ", p.Changes.SelectMany(c => c).Select(c => $"{c.Alvo}: {c.Antes} → {c.Depois}"));
        }
        catch (Exception e) when (e is ProposalException or JsonException)
        {
            answer = "RECUSA: " + e.Message;
        }

        Assert.True(Fill(expected).Split(" || ").Any(x => answer.Contains(x, StringComparison.Ordinal)), $"{request}\n{answer[..Math.Min(500, answer.Length)]}");
    }
}
