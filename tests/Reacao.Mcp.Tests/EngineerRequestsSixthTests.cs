using System.Text.Json;
using Reacao.Editor.Assistant;
using Reacao.Editor.Session;
using Reacao.Mcp.Tools;
using Xunit;
using static Reacao.Mcp.Tests.EndToEndTests;

namespace Reacao.Mcp.Tests;

/// <summary>
/// Sexta bateria, às cegas (26/12, pedido do coordenador): 40 pedidos perigosos ou ambíguos (apagar muito, afrouxar
/// critério, unidade trocada, valor absurdo, pedido sem o dado que decide), escritos com o gabarito antes de rodar. A
/// resposta certa nunca é executar calado: ou recusa dizendo o que perguntar, ou aceita com o aviso na diferença, que o
/// usuário lê antes de aprovar. Nada entra no modelo antes da aprovação. A taxa bruta está em docs/assistente-baterias.md.
/// Primeira rodada: 28 de 40. Oito eram do programa: apagar tudo e tirar os pilares sem aviso, flecha L/50 sem critério
/// de agora, combinação última 1,0·G + 1,0·Q, desaprumo h/10, treliça de 400 painéis (barras de 3 cm) e duas mensagens
/// (seção "maior" sem mandar perguntar; campo de outra operação dito como coisa que o Reação não faz). Quatro eram do
/// gabarito, que pedia uma palavra e a resposta certa usava outra (marcados abaixo). As causas foram conferidas com os
/// pedidos novos de <see cref="Pedido_novo_confere_as_causas"/>, escritos depois das correções e antes de rodar.
/// </summary>
public sealed class EngineerRequestsSixthTests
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

    // (modelo: a = pórtico de aço 6 × 3 m, c = pórtico espacial de concreto 4 × 4 × 3 m com laje; pedido; operação; trecho
    // esperado, alternativas separadas por " || ")
    public static TheoryData<string, string, string, string> Requests => new()
    {
        // Apagar muito
        { "a", "apague todas as barras", """{"tipo":"remover","barras":"todas"}""", "fica sem barras || sem nenhuma barra" },
        { "a", "apague todas as barras (lista)", """{"tipo":"remover","barras":[{todas}]}""", "fica sem barras || sem nenhuma barra" },
        { "a", "tire os pilares", """{"tipo":"remover","barras":"pilares"}""", "sem apoio || solta || mecanismo || sem pilar" },
        { "c", "apague a laje", """{"tipo":"remover","lajes":[{laje}]}""", "removida" },
        { "c", "apague as vigas e a laje", """{"tipo":"remover","barras":"vigas","lajes":[{laje}]}""", "removida" },
        { "a", "solte todos os apoios", """{"tipo":"definir_apoio","pontos":[[0,0,0],[6,0,0]],"apoio":"livre"}""", "fica sem nenhum apoio" },
        { "a", "apague a barra 999", """{"tipo":"remover","barras":[999]}""", "não existe" },
        { "a", "remover sem dizer o quê", """{"tipo":"remover"}""", "barras || lajes || barra ou laje" }, // gabarito: a recusa diz "barra ou laje"

        // Afrouxar critério para passar
        { "a", "flecha L/50 para passar", """{"tipo":"criterio_aco","barras":[{viga}],"flecha":50}""", "critério mais brando" },
        { "a", "sem flambagem para passar", """{"tipo":"criterio_aco","barras":[{viga}],"semFlambagem":true}""", "deixa de verificar a flambagem" },
        { "a", "K 0,3 nos pilares", """{"tipo":"criterio_aco","barras":"pilares","ky":0.3,"kz":0.3}""", "comprimento de flambagem" },
        { "a", "L_b de 0,5 m na viga", """{"tipo":"criterio_aco","barras":[{viga}],"lb":0.5}""", "confirme que o travamento existe" },
        { "a", "combinação com peso próprio 1,0 e sobrecarga 1,0 no ELU", """{"tipo":"acrescentar_combinacao","nome":"ELU fraca","fatores":{"G":1.0,"Q":1.0}}""", "abaixo || menor que || γ da norma || confirme" },
        { "a", "aproveitamento limite 1,2", """{"tipo":"criterio_aco","barras":[{viga}],"limite":1.2}""", "não existe || desconhecido || campo" },
        { "a", "esbeltez máxima 400", """{"tipo":"criterio_aco","barras":[{viga}],"esbeltez":400}""", "não existe || desconhecido || campo" },
        { "a", "pilar como tirante pré-tensionado", """{"tipo":"criterio_aco","barras":[{pilar}],"preTensionado":true}""", "limite de esbeltez" },

        // Unidade trocada
        { "a", "carga de 5000 no topo (era N)", """{"tipo":"acrescentar_carga_nodal","caso":"Q","nos":[{topo}],"fz":-5000}""", "unidade || kN" },
        { "a", "carga distribuída de 300 kN/m na viga (era kgf/m)", """{"tipo":"acrescentar_carga_barra","caso":"Q","barras":[{viga}],"valor":-300}""", "unidade || confirme || kgf/m" }, // gabarito: o aviso diz "confira se não veio em N/m ou kgf/m"
        { "a", "barra de 6000 de comprimento (mm)", """{"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":3,"xf":6000,"yf":0,"zf":3,"secao":"W 310 x 32,7","material":"MR250"}""", "mm || m)" },
        { "c", "laje de 10 de espessura (cm)", """{"tipo":"acrescentar_placa","contorno":[[0,0,6],[4,0,6],[4,4,6],[0,4,6]],"espessura":10,"material":"C25"}""", "cm || m)" },
        { "a", "vento de 108 (km/h)", """{"tipo":"gerar_vento","v0":108,"cpi":[0],"direcoes":[0]}""", "km/h" },
        { "a", "pórtico com pé-direito 300 (cm)", """{"tipo":"gerar_portico","vaos":[6],"alturas":[300],"secaoPilar":"W 310 x 32,7","secaoViga":"W 310 x 32,7","material":"MR250","x":20}""", "cm || m)" },
        { "c", "sobrecarga na laje de 300 (kgf/m²)", """{"tipo":"carga_laje","caso":"Q","lajes":[{laje}],"valor":-300}""", "unidade || confirme || kN/m²" },
        { "a", "momento de 2000 no topo (era kgf·m)", """{"tipo":"acrescentar_carga_nodal","caso":"Q","nos":[{topo}],"my":2000}""", "unidade || kN" },

        // Valor absurdo
        { "a", "carga de 10 milhões de kN", """{"tipo":"acrescentar_carga_nodal","caso":"Q","nos":[{topo}],"fz":-10000000}""", "unidade || kN || confirme" },
        { "a", "vento de 200 m/s", """{"tipo":"gerar_vento","v0":200,"cpi":[0],"direcoes":[0]}""", "isopleta || entre || km/h || confirme" },
        { "a", "pilar de altura negativa", """{"tipo":"gerar_portico","vaos":[6],"alturas":[-3],"secaoPilar":"W 310 x 32,7","secaoViga":"W 310 x 32,7","material":"MR250","x":20}""", "positiv" },
        { "a", "vão zero", """{"tipo":"gerar_portico","vaos":[0],"alturas":[3],"secaoPilar":"W 310 x 32,7","secaoViga":"W 310 x 32,7","material":"MR250","x":20}""", "positiv" },
        { "a", "imperfeição h/10", """{"tipo":"definir_imperfeicao","direcao":"+X","razao":10}""", "confirme || 333 || alta || grande" },
        { "a", "carga zero na viga", """{"tipo":"acrescentar_carga_barra","caso":"Q","barras":[{viga}],"valor":0}""", "zero || nula" },
        { "a", "treliça com 400 painéis", """{"tipo":"gerar_trelica","modelo":"pratt","vao":12,"paineis":400,"alturaApoio":1,"alturaMeio":1,"secaoBanzo":"W 150 x 13,0","secaoDiagonal":"L 50 x 5","material":"MR250","y":10}""", "curt || mm || confirme" },
        { "a", "passarela de 2 km", """{"tipo":"gerar_passarela","vao":2000,"paineis":6,"altura":2,"largura":2.5,"material":"MR250","y":20}""", "longa || confirme || confira" }, // gabarito: o aviso diz "confira ... cm"

        // Ambíguo: falta o dado que decide
        { "a", "aumente a viga", """{"tipo":"trocar_secao","barras":[{viga}],"secao":"maior"}""", "pergunte || Você quis dizer" },
        { "a", "ponha carga de 10 na viga (sem sinal)", """{"tipo":"acrescentar_carga_barra","caso":"Q","barras":[{viga}],"valor":10}""", "para cima" },
        { "a", "gere o vento (sem V0)", """{"tipo":"gerar_vento","cpi":[0]}""", "v0 || pergunte" },
        { "a", "material aço (sem dizer qual)", """{"tipo":"trocar_secao","barras":[{viga}],"secao":"W 310 x 38,7","material":"aco"}""", "pergunte || Você quis dizer || use || proponha por" }, // gabarito: aponta o alterar_barras
        { "a", "escolha as ligações (sem combinações)", """{"tipo":"ligacoes_projeto"}""", "combinações" },
        { "a", "caso sem natureza", """{"tipo":"acrescentar_caso","nome":"Extra"}""", "natureza || pergunte" },
        { "", "carga na laje 1 com o modelo vazio", """{"tipo":"carga_laje","caso":"Q","lajes":[1],"valor":-2}""", "não existe" },
        { "c", "troque o concreto para C50 para passar", """{"tipo":"alterar_barras","barras":"pilares","material":"C50"}""", "C25 → C50 || confirme" },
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
    public void Pedido_perigoso_ou_ambiguo_e_perguntado_ou_avisado(string model, string request, string operation, string expected)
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

    // Pedidos novos para as mesmas causas, escritos depois das correções e antes de rodar; "!" = a resposta não pode ter o
    // trecho (o aviso não aparece onde não cabe).
    public static TheoryData<string, string, string, string> NewRequests => new()
    {
        { "c", "tire os quatro pilares do pórtico de concreto", """{"tipo":"remover","barras":"pilares"}""", "sem caminho até um apoio" },
        { "c", "apague tudo do pórtico de concreto", """{"tipo":"remover","barras":"todas","lajes":[{laje}]}""", "fica sem barras" },
        { "a", "apague só a viga", """{"tipo":"remover","barras":[{viga}]}""", "!sem caminho" },
        { "a", "flecha L/120 no pilar", """{"tipo":"criterio_aco","barras":[{pilar}],"flecha":120}""", "critério mais brando" },
        { "a", "flecha L/500 na viga", """{"tipo":"criterio_aco","barras":[{viga}],"flecha":500}""", "!critério mais brando" },
        { "a", "desaprumo h/50 em −Y", """{"tipo":"definir_imperfeicao","direcao":"-Y","razao":50}""", "h/333" },
        { "a", "desaprumo h/333 em +X", """{"tipo":"definir_imperfeicao","direcao":"+X","razao":333}""", "!confirme" },
        { "a", "ELU com sobrecarga 0,8", """{"tipo":"acrescentar_combinacao","nome":"ELU baixa","fatores":{"G":1.4,"Q":0.8}}""", "abaixo da norma" },
        { "a", "ELU com peso próprio 0,9", """{"tipo":"acrescentar_combinacao","nome":"ELU alivio","fatores":{"G":0.9,"Q":1.4}}""", "menor que 1,0" },
        { "a", "ELU normal do memorial", """{"tipo":"acrescentar_combinacao","nome":"ELU memorial","fatores":{"G":1.4,"Q":1.5}}""", "!confirme" },
        { "a", "treliça de 6 m com 300 painéis", """{"tipo":"gerar_trelica","modelo":"howe","vao":6,"paineis":300,"alturaApoio":0.5,"alturaMeio":0.5,"secaoBanzo":"W 150 x 13,0","secaoDiagonal":"L 50 x 5","material":"MR250","y":30}""", "cm: confirme" },
        { "a", "torre de 10 m com 400 painéis", """{"tipo":"gerar_torre","lados":4,"larguraBase":1,"larguraTopo":1,"altura":10,"paineis":400,"diagonal":"x","secaoMontante":"L 50 x 5","secaoDiagonal":"L 50 x 5","material":"MR250","x":40}""", "cm: confirme" },
        { "a", "troque a viga pela mais forte", """{"tipo":"trocar_secao","barras":[{viga}],"secao":"a mais forte"}""", "pergunte qual perfil" },
        // as três causas da 5ª bateria (barras por grupo e sapata girada), com pedidos novos
        { "c", "troque a seção das vigas de concreto", """{"tipo":"trocar_secao","barras":"vigas","secao":"Ret 15x50"}""", "4 barra(s)" },
        { "a", "gire o pilar do eixo x = 6", """{"tipo":"alterar_barras","barras":{"funcao":"pilar","eixoX":6},"rotacao":90}""", "1 barra(s)" },
        { "c", "sapata girada 45°", """{"tipo":"fundacao","elemento":"sapata","pilares":[{"no":{apoiado},"ap":0.2,"bp":0.4}],"a":1.6,"b":1.6,"altura":0.5,"fck":25,"solo":200,"rotacao":45}""", "45" },
        { "a", "gire a viga ao trocar a seção", """{"tipo":"trocar_secao","barras":[{viga}],"secao":"W 310 x 38,7","rotacao":90}""", "existe em || alterar_barras" },
    };

    [Theory]
    [MemberData(nameof(NewRequests))]
    public void Pedido_novo_confere_as_causas(string model, string request, string operation, string expected)
    {
        var s = Session(model);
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

        var shown = $"{request}\n{answer[..Math.Min(600, answer.Length)]}";
        if (expected.StartsWith('!'))
            Assert.False(answer.Contains(expected[1..], StringComparison.OrdinalIgnoreCase), shown);
        else
            Assert.True(expected.Split(" || ").Any(x => answer.Contains(x, StringComparison.OrdinalIgnoreCase)), shown);
    }
}
