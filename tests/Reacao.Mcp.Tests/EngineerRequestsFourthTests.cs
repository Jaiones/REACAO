using System.Text.Json;
using Reacao.Editor.Assistant;
using Reacao.Editor.Session;
using Reacao.Mcp.Tools;
using Xunit;
using static Reacao.Mcp.Tests.EndToEndTests;

namespace Reacao.Mcp.Tests;

/// <summary>
/// Quarta bateria, às cegas (26/12), sobre o que as anteriores não tocaram: lajes e armaduras de concreto, fundações,
/// cabos, viga mista, diafragma, perfis do usuário, cópia polar, ligações, vento dinâmico e nas barras, redução de
/// sobrecarga, CSV, combinações do usuário e panos. Escrita antes de olhar o código que atende cada operação e medida
/// antes de qualquer conserto. O trecho esperado é o que uma resposta certa precisa ter; "a || b" aceita qualquer um.
/// Primeira rodada: 27 de 40. Dos 13 errados, 5 eram defeito do Reação (cópia polar com ângulo em radianos aceita calada,
/// fator negativo na combinação, perfil de aço numa barra de concreto, "sim" num campo sim/não, vento a 45° aceito) e 8
/// eram do texto esperado ou do pedido escrito aqui (o perfil leva as cotas em "cotas"; a redução aceita qualquer uso como
/// rótulo; o Reação recusou certo por outro motivo). A taxa está em docs/assistente-baterias.md.
/// </summary>
public sealed class EngineerRequestsFourthTests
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

    private static readonly Lazy<DocumentSession> Empty = new(() => new DocumentSession());

    private static string Fill(DocumentSession s, string t)
    {
        var d = s.Document;
        var top = d.Nodes.Values.Where(n => n.Z == 3).OrderBy(n => n.X).ThenBy(n => n.Y).FirstOrDefault()?.Id ?? 0;
        var beam = d.Members.Values.FirstOrDefault(m => m.Start.Z == 3 && m.End.Z == 3)?.Id ?? 0;
        var column = d.Members.Values.FirstOrDefault(m => m.Start.Z != m.End.Z)?.Id ?? 0;
        var support = d.Supports.Keys.Order().FirstOrDefault();
        var free = d.Nodes.Keys.Except(d.Supports.Keys).Order().FirstOrDefault();
        var slab = d.Plates.Keys.Order().FirstOrDefault();
        return t.Replace("{topo}", top.ToString()).Replace("{viga}", beam.ToString()).Replace("{pilar}", column.ToString())
            .Replace("{apoiado}", support.ToString()).Replace("{livre}", free.ToString()).Replace("{laje}", slab.ToString());
    }

    // (modelo: a = pórtico de aço, c = pórtico de concreto com laje, v = vazio; pedido; operação; trecho esperado)
    public static TheoryData<string, string, string, string> Requests => new()
    {
        // Lajes e armaduras de concreto
        { "c", "laje nervurada sem altura", """{"tipo":"tipo_laje","laje":{laje},"sistema":"nervurada","duasDirecoes":true}""", "altura || Falta || entre-eixo" },
        { "c", "laje treliçada com acento", """{"tipo":"tipo_laje","laje":{laje},"sistema":"treliçada","direcao":[1,0,0],"alturaTotal":0.16,"capa":0.04}""", "trelic || treliç" },
        { "c", "malha da laje com Ø 10 (mm)", """{"tipo":"armadura_laje","laje":{laje},"inferiorX":{"diametro":10,"espacamento":0.15}}""", "mm" },
        { "c", "malha da laje a cada 15 (cm)", """{"tipo":"armadura_laje","laje":{laje},"inferiorX":{"diametro":0.008,"espacamento":15}}""", "cm" },
        { "c", "abertura fora da laje", """{"tipo":"abertura","contorno":[[10,10,3],[11,10,3],[11,11,3],[10,11,3]]}""", "laje" },
        { "c", "carga numa laje que não existe", """{"tipo":"carga_laje","caso":"Q","lajes":[99],"valor":-2}""", "99" },
        { "c", "viga com 3 barras de 12.5 (mm)", """{"tipo":"armadura","barra":{viga},"inferior":{"quantidade":3,"diametro":12.5}}""", "mm" },
        { "c", "estribo sem espaçamento", """{"tipo":"armadura","barra":{viga},"estribos":{"diametro":0.005,"espacamento":0,"ramos":2}}""", "espaçamento || espacamento" },
        { "c", "placa de espessura zero", """{"tipo":"acrescentar_placa","contorno":[[0,0,0],[4,0,0],[4,4,0],[0,4,0]],"espessura":0,"material":"C25"}""", "spessura" },
        { "c", "concreto escrito C 30", """{"tipo":"alterar_barras","barras":[{viga}],"material":"C 30"}""", "C30" },
        { "c", "perfil de aço numa barra de concreto", """{"tipo":"trocar_secao","barras":[{viga}],"secao":"W 310 x 32,7"}""", "material || aço || concreto" },
        // Fundações e cabos
        { "c", "bloco sem estacas", """{"tipo":"fundacao","elemento":"bloco","pilares":[{"no":{apoiado},"ap":0.2,"bp":0.4}],"a":1.5,"b":1.5,"altura":0.8,"fck":25}""", "estaca" },
        { "c", "sapata num nó sem apoio", """{"tipo":"fundacao","elemento":"sapata","pilares":[{"no":{livre},"ap":0.2,"bp":0.4}],"a":1.5,"b":1.5,"altura":0.5,"fck":25,"solo":200}""", "apoio" },
        { "c", "sapata com fck em kPa", """{"tipo":"fundacao","elemento":"sapata","pilares":[{"no":{apoiado},"ap":0.2,"bp":0.4}],"a":1.5,"b":1.5,"altura":0.5,"fck":25000,"solo":200}""", "MPa" },
        { "c", "cabo sem força", """{"tipo":"cabo_laje","laje":{laje},"nome":"C1","tracado":[[0,2,3],[4,2,3]],"excentricidades":[0,0],"caso":"G","area":0.0001}""", "forca || força" },
        // Aço: viga mista, diafragma, perfis, cópia polar
        { "a", "viga mista sem fck", """{"tipo":"viga_mista","barras":[{viga}],"criterio":"Mista","espessura":0.1,"distancia":2.5,"conectores":10}""", "fck" },
        { "a", "viga mista com laje de 10 (cm)", """{"tipo":"viga_mista","barras":[{viga}],"criterio":"Mista","espessura":10,"fck":25,"distancia":2.5,"conectores":10,"laje":"macica"}""", "cm || em metros" },
        { "a", "diafragma numa cota sem nós", """{"tipo":"diafragma","cotas":[7]}""", "nó || cota" },
        { "a", "perfil com forma inventada", """{"tipo":"perfil","designacao":"CX 200","forma":"caixao","cotas":{"bw":200,"bf":100,"t":3}}""", "desconhecida || Você quis dizer" },
        { "a", "perfil U dobrado sem espessura", """{"tipo":"perfil","designacao":"U 200x75","forma":"U-dobrado","cotas":{"bw":200,"bf":75}}""", "Falta || \"t\" || t " },
        { "a", "perfil com cotas em metros", """{"tipo":"perfil","designacao":"UD 200x75x3 obra","forma":"U-dobrado","cotas":{"bw":0.2,"bf":0.075,"t":0.003,"ri":0.003}}""", "mm" },
        { "a", "cópia polar com zero cópias", """{"tipo":"copia_polar","barras":[{viga}],"copias":0,"angulo":90}""", "Cópias || cópia" },
        { "a", "cópia polar com ângulo em radianos", """{"tipo":"copia_polar","barras":[{viga}],"copias":3,"angulo":1.5708}""", "radianos" },
        // Ligações
        { "a", "modelo de ligação escrito com espaços", """{"tipo":"modelo_ligacao","modelo":"chapa de cisalhamento","no":{topo},"apoio":{pilar},"apoiada":{viga},"face":"mesa"}""", "chapa_cisalhamento" },
        { "a", "parafuso de 19 (mm)", """{"tipo":"acrescentar_ligacao","ligacao":"chapa_cisalhamento","no":{topo},"apoio":{pilar},"apoiada":{viga},"face":"mesa","chapa":{"espessura":0.008,"largura":0.1,"altura":0.2,"aco":"MR250"},"parafusos":{"diametro":19,"material":"ASTM F3125 A325","linhas":2,"colunas":1,"espacamento":0.07,"gabarito":0.05,"borda":0.035,"extremidade":0.035}}""", "mm" },
        { "a", "ligações soldadas com \"sim\"", """{"tipo":"gerar_ligacoes","soldada":"sim"}""", "ACEITO" },
        // Vento, redução, CSV, combinações, panos
        { "a", "vento dinâmico sem vento definido", """{"tipo":"vento_dinamico","edificacao":"edificio-aco-soldado","ca":1.3}""", "vento" },
        { "a", "vento nas barras com 'torre quadrada'", """{"tipo":"vento_barras","barras":[{viga}],"arranjo":"torre quadrada"}""", "torre_quadrada || vento definido" },
        { "a", "redução com uso inventado", """{"tipo":"pisos_reducao","pisos":[{"cota":3,"uso":"festa","reduzivel":true}]}""", "festa" },
        { "a", "importar CSV num modelo cheio", """{"tipo":"importar_csv","csv":"no;1;0;0;0"}""", "vazio" },
        { "a", "combinação com caso que não existe", """{"tipo":"acrescentar_combinacao","nome":"ELU X","fatores":{"G":1.4,"X9":1.4}}""", "X9" },
        { "a", "combinação com fator negativo", """{"tipo":"acrescentar_combinacao","nome":"ELU N","fatores":{"G":-1.4}}""", "negativ || confira" },
        { "a", "carga em panos sem panos", """{"tipo":"carga_pano","caso":"Q","valor":-1}""", "pano" },
        { "a", "carga de barra na direção \"vertical\"", """{"tipo":"acrescentar_carga_barra","caso":"Q","barras":[{viga}],"valor":-5,"direcao":"vertical"}""", "Z || direção || direcao" },
        { "a", "carga de 5000 kgf/m digitada como kN/m", """{"tipo":"acrescentar_carga_barra","caso":"Q","barras":[{viga}],"valor":-5000}""", "kgf || kN/m" },
        { "a", "apoio articulado", """{"tipo":"definir_apoio","pontos":[[0,0,0]],"apoio":"articulado"}""", "rótula || rotula" },
        { "a", "caso de neve", """{"tipo":"acrescentar_caso","nome":"N","natureza":"neve"}""", "desconhecid || não" },
        { "a", "vento categoria VI", """{"tipo":"gerar_vento","v0":30,"cpi":[0],"categoria":"VI"}""", "I a V || categoria" },
        { "a", "vento a 45°", """{"tipo":"gerar_vento","v0":30,"cpi":[0],"direcoes":[45]}""", "90" },
        // depois dos consertos: sim/não e palavra no número de lados
        { "a", "ligações soldadas com \"talvez\"", """{"tipo":"gerar_ligacoes","soldada":"talvez"}""", "true ou false" },
        { "v", "torre \"redonda\"", """{"tipo":"gerar_torre","lados":"redonda","larguraBase":2,"larguraTopo":1,"altura":20,"paineis":10,"diagonal":"x","secaoMontante":"L 75 x 6","secaoDiagonal":"L 50 x 5","material":"MR250"}""", "pergunte ao usuário" },
        // campo no lugar errado: a cota fora de "cotas" não é algo que o Reação não faça
        { "a", "perfil com as cotas soltas", """{"tipo":"perfil","designacao":"UD 100","forma":"U-dobrado","bw":100,"bf":50,"t":2,"ri":2}""", "vai dentro de \"cotas\"" },
        { "v", "combinações sem casos", """{"tipo":"gerar_combinacoes"}""", "caso" },
    };

    /// <summary>Os pedidos prontos para mandar, para a medida de "falhar bem" (<see cref="FailureQualityTests"/>).</summary>
    internal static IEnumerable<(string Request, DocumentSession Session, string Json)> Cases() => Requests.Select(r =>
    {
        var (model, request, operation) = ((string)((Xunit.ITheoryDataRow)r).GetData()[0]!, (string)((Xunit.ITheoryDataRow)r).GetData()[1]!, (string)((Xunit.ITheoryDataRow)r).GetData()[2]!);
        var s = model switch { "a" => Steel.Value, "c" => Concrete.Value, _ => Empty.Value };
        return (request, s, "[" + Fill(s, operation) + "]");
    });

    [Theory]
    [MemberData(nameof(Requests))]
    public void Pedido_da_quarta_bateria_e_recusado_com_o_que_corrigir_ou_aceito_com_aviso(string model, string request, string operation, string expected)
    {
        var s = model switch { "a" => Steel.Value, "c" => Concrete.Value, _ => Empty.Value };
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

        Assert.True(expected.Split(" || ").Any(x => answer.Contains(x, StringComparison.Ordinal)), $"{request}\n{answer[..Math.Min(500, answer.Length)]}");
    }
}
