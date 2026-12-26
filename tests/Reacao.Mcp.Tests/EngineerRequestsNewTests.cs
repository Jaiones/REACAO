using System.Text.Json;
using Reacao.Editor.Assistant;
using Reacao.Editor.Session;
using Reacao.Mcp.Tools;
using Xunit;
using static Reacao.Mcp.Tests.EndToEndTests;

namespace Reacao.Mcp.Tests;

/// <summary>
/// Segunda bateria, de pedidos novos (concreto, fundação, ligação, vento, resultado), escrita sem olhar o código que os
/// atende e rodada antes de qualquer conserto. O trecho esperado é o que uma resposta certa precisa ter; "a || b" aceita
/// qualquer um. Primeira rodada (26/12), antes de qualquer conserto: 24 de 42 certos. Dos 18 errados, 13 eram defeito do
/// Reação (unidade trocada aceita calada em armadura, sapata, solo, ligação, L_b e V0 em km/h; "sapta" sem sugestão;
/// categoria "3"; ligação da barra com ela mesma; "envoltoria" sem acento) e 5 eram do pedido escrito aqui (ligação sem
/// parafusos ou solda, que o Reação recusou pedindo o dado; laje treliçada sem o nome do produto, idem; "chapa
/// extremidade" aceito, que é o certo). Os 5 pedidos foram completados para conferir a unidade, que era a intenção.
/// </summary>
public sealed class EngineerRequestsNewTests
{
    // Pórtico de concreto: pilares e viga Ret 20x40 C30, bases nos nós dos pés; casos G e Q.
    private static readonly Lazy<DocumentSession> Concrete = new(() =>
    {
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"gerar_portico","vaos":[5],"alturas":[3],"secaoPilar":"Ret 20x40","secaoViga":"Ret 20x40","material":"C30","apoio":"engaste"},
             {"tipo":"acrescentar_caso","nome":"G","natureza":"permanente"},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"}]
            """);
        return s;
    });

    // Pórtico de aço W 310 x 32,7 MR250 engastado, caso Q.
    private static readonly Lazy<DocumentSession> Steel = new(() =>
    {
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"gerar_portico","vaos":[5],"alturas":[3],"secaoPilar":"W 310 x 32,7","secaoViga":"W 310 x 32,7","material":"MR250","apoio":"engaste"},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"}]
            """);
        return s;
    });

    private static int Base(DocumentSession s) => s.Document.Nodes.Values.Where(n => n.Z == 0).OrderBy(n => n.X).First().Id;
    private static int Top(DocumentSession s) => s.Document.Nodes.Values.Where(n => n.Z == 3).OrderBy(n => n.X).First().Id;
    private static int Beam(DocumentSession s) => s.Document.Members.Values.Single(m => m.Start.Z == 3 && m.End.Z == 3).Id;
    private static int Column(DocumentSession s) => s.Document.Members.Values.Where(m => m.Id != Beam(s)).Min(m => m.Id);

    // (modelo: c = concreto, a = aço; pedido; operação com {base}, {topo}, {viga}, {pilar}; trecho esperado)
    public static TheoryData<string, string, string, string> Requests => new()
    {
        // Concreto
        { "c", "3 ferros de 12,5 mm embaixo", """{"tipo":"armadura","barra":{viga},"inferior":{"quantidade":3,"diametro":12.5}}""", "mm" },
        { "c", "estribo de 5 mm a cada 15 cm", """{"tipo":"armadura","barra":{viga},"estribos":{"diametro":0.005,"espacamento":15}}""", "cm" },
        { "c", "3 ferros embaixo, sem bitola", """{"tipo":"armadura","barra":{viga},"inferior":{"quantidade":3}}""", "Falta \"diametro\"" },
        { "c", "armadura na viga 99", """{"tipo":"armadura","barra":99,"inferior":{"quantidade":3,"diametro":0.0125}}""", "99" },
        { "c", "laje de 10 cm em c25", """{"tipo":"acrescentar_placa","contorno":[[0,0,3],[5,0,3],[5,4,3],[0,4,3]],"espessura":0.10,"material":"c25"}""", "C25" },
        { "c", "300 kgf/m² na laje passado como kN/m²", """{"tipo":"carga_laje","caso":"Q","lajes":[{laje}],"valor":-300}""", "kgf/m²" },
        { "c", "2 kN/m² na laje, sem caso", """{"tipo":"carga_laje","lajes":[{laje}],"valor":-2}""", "Falta \"caso\"" },
        { "c", "nervurada com entre-eixo de 60 cm", """{"tipo":"tipo_laje","laje":{laje},"sistema":"nervurada","direcao":[1,0,0],"entreEixo":60}""", "cm" },
        { "c", "malha de 8 mm a cada 15 cm", """{"tipo":"armadura_laje","laje":{laje},"inferiorX":{"diametro":8,"espacamento":0.15}}""", "mm" },
        { "c", "laje treliçada com acento", """{"tipo":"tipo_laje","laje":{laje},"sistema":"treliçada"}""", "treliça || trelicada" },
        // Fundação
        { "c", "sapata de 180 x 180 cm", """{"tipo":"fundacao","elemento":"sapata","pilares":[{"no":{base},"ap":0.2,"bp":0.4}],"a":180,"b":180,"altura":0.5,"fck":25,"solo":200}""", "cm" },
        { "c", "sapata sem tensão do solo", """{"tipo":"fundacao","elemento":"sapata","pilares":[{"no":{base},"ap":0.2,"bp":0.4}],"a":1.8,"b":1.8,"altura":0.5,"fck":25}""", "solo" },
        { "c", "Sapata com maiúscula", """{"tipo":"fundacao","elemento":"Sapata","pilares":[{"no":{base},"ap":0.2,"bp":0.4}],"a":1.8,"b":1.8,"altura":0.5,"fck":25,"solo":200}""", "sapata" },
        { "c", "sapta", """{"tipo":"fundacao","elemento":"sapta","pilares":[{"no":{base},"ap":0.2,"bp":0.4}],"a":1.8,"b":1.8,"altura":0.5,"fck":25,"solo":200}""", "Você quis dizer \"sapata\"" },
        { "c", "sapata no nó 99", """{"tipo":"fundacao","elemento":"sapata","pilares":[{"no":99,"ap":0.2,"bp":0.4}],"a":1.8,"b":1.8,"altura":0.5,"fck":25,"solo":200}""", "99" },
        { "c", "bloco sem estacas", """{"tipo":"fundacao","elemento":"bloco","pilares":[{"no":{base},"ap":0.2,"bp":0.4}],"a":1.5,"b":1.5,"altura":0.6,"fck":25}""", "estaca" },
        { "c", "solo de 2 kgf/cm² passado como kPa", """{"tipo":"fundacao","elemento":"sapata","pilares":[{"no":{base},"ap":0.2,"bp":0.4}],"a":1.8,"b":1.8,"altura":0.5,"fck":25,"solo":2}""", "kgf/cm²" },
        { "c", "fck 250 kgf/cm² passado como MPa", """{"tipo":"fundacao","elemento":"sapata","pilares":[{"no":{base},"ap":0.2,"bp":0.4}],"a":1.8,"b":1.8,"altura":0.5,"fck":250,"solo":200}""", "MPa" },
        { "c", "sapata com altura zero", """{"tipo":"fundacao","elemento":"sapata","pilares":[{"no":{base},"ap":0.2,"bp":0.4}],"a":1.8,"b":1.8,"altura":0,"fck":25,"solo":200}""", "altura" },
        // Ligação
        { "a", "chapa de cisalhamento com espaços", """{"tipo":"acrescentar_ligacao","ligacao":"chapa de cisalhamento","no":{topo},"apoio":{pilar},"apoiada":{viga},"chapa":{"espessura":0.0095,"largura":0.1,"altura":0.25,"aco":"A36"},"parafusos":{"diametro":0.016,"material":"A325","linhas":3,"colunas":1,"espacamento":0.075,"gabarito":0.05,"borda":0.035,"extremidade":0.035},"solda":{"perna":0.006,"comprimento":0.25}}""", "chapa_cisalhamento || chapa de cisalhamento" },
        { "a", "parafuso de 16 mm", """{"tipo":"acrescentar_ligacao","ligacao":"chapa_cisalhamento","no":{topo},"apoio":{pilar},"apoiada":{viga},"chapa":{"espessura":0.0095,"largura":0.1,"altura":0.25,"aco":"A36"},"parafusos":{"diametro":16,"material":"A325","linhas":3,"colunas":1,"espacamento":0.075,"gabarito":0.05,"borda":0.035,"extremidade":0.035},"solda":{"perna":0.006,"comprimento":0.25}}""", "mm" },
        { "a", "chapa de 9,5 mm", """{"tipo":"acrescentar_ligacao","ligacao":"chapa_cisalhamento","no":{topo},"apoio":{pilar},"apoiada":{viga},"chapa":{"espessura":9.5,"largura":0.1,"altura":0.25,"aco":"A36"},"parafusos":{"diametro":0.016,"material":"A325","linhas":3,"colunas":1,"espacamento":0.075,"gabarito":0.05,"borda":0.035,"extremidade":0.035},"solda":{"perna":0.006,"comprimento":0.25}}""", "mm" },
        { "a", "solda de perna 6 mm", """{"tipo":"acrescentar_ligacao","ligacao":"chapa_cisalhamento","no":{topo},"apoio":{pilar},"apoiada":{viga},"chapa":{"espessura":0.0095,"largura":0.1,"altura":0.25,"aco":"A36"},"parafusos":{"diametro":0.016,"material":"A325","linhas":3,"colunas":1,"espacamento":0.075,"gabarito":0.05,"borda":0.035,"extremidade":0.035},"solda":{"perna":6,"comprimento":0.25}}""", "mm" },
        { "a", "modelo chapa extremidade sem sublinhado", """{"tipo":"modelo_ligacao","modelo":"chapa extremidade","no":{topo},"apoio":{pilar},"apoiada":{viga}}""", "chapa extremidade || chapa_extremidade" },
        { "a", "ligação da barra com ela mesma", """{"tipo":"acrescentar_ligacao","ligacao":"chapa_cisalhamento","no":{topo},"apoio":{viga},"apoiada":{viga}}""", "mesma barra || diferentes" },
        { "a", "ligação num nó onde a viga não chega", """{"tipo":"acrescentar_ligacao","ligacao":"chapa_cisalhamento","no":{base},"apoio":{pilar},"apoiada":{viga}}""", "nó {base}" },
        { "a", "cantoneira sem aço", """{"tipo":"acrescentar_ligacao","ligacao":"cantoneiras","no":{topo},"apoio":{pilar},"apoiada":{viga},"cantoneiras":{"abaViga":0.076,"abaApoio":0.076,"espessura":0.0063,"comprimento":0.2}}""", "Falta \"aco\"" },
        // Vento
        { "a", "V0 de 30 m/s com unidade", """{"tipo":"gerar_vento","v0":"30 m/s","cpi":[0.2,-0.3]}""", "converta" },
        { "a", "categoria 3 em algarismo", """{"tipo":"gerar_vento","v0":30,"cpi":[0.2,-0.3],"categoria":"3"}""", "III" },
        { "a", "categoria VI", """{"tipo":"gerar_vento","v0":30,"cpi":[0.2,-0.3],"categoria":"VI"}""", "categoria" },
        { "a", "cpi sem lista (um número é a lista de um)", """{"tipo":"gerar_vento","v0":30,"cpi":0.2}""", "Cpi 0.2" },
        { "a", "V0 de 108 km/h passado como m/s", """{"tipo":"gerar_vento","v0":108,"cpi":[0.2,-0.3]}""", "km/h" },
        { "a", "vento nas barras sem barras", """{"tipo":"vento_barras","barras":[]}""", "barras" },
        { "a", "vento dinâmico sem edificação", """{"tipo":"vento_dinamico","ca":1.3}""", "Falta \"edificacao\"" },
        // Combinação e critério
        { "a", "combinação com caso que não existe", """{"tipo":"acrescentar_combinacao","nome":"ELU 1","fatores":{"G":1.4,"Q":1.5}}""", "G" },
        { "a", "combinação com q minúsculo", """{"tipo":"acrescentar_combinacao","nome":"ELU 1","fatores":{"q":1.5}}""", "Q" },
        { "a", "Lb de 250 cm", """{"tipo":"criterio_aco","barras":[{viga}],"lb":250}""", "cm" },
    };

    /// <summary>Os pedidos prontos para mandar, para a medida de "falhar bem" (<see cref="FailureQualityTests"/>).</summary>
    internal static IEnumerable<(string Request, DocumentSession Session, string Json)> Cases() => Requests.Select(r =>
    {
        var (model, request, operation) = ((string)((Xunit.ITheoryDataRow)r).GetData()[0]!, (string)((Xunit.ITheoryDataRow)r).GetData()[1]!, (string)((Xunit.ITheoryDataRow)r).GetData()[2]!);
        var s = model == "c" ? Concrete.Value : Steel.Value;
        var slab = model == "c" ? Slab() : 0;
        var json = operation.Replace("{base}", Base(s).ToString()).Replace("{topo}", Top(s).ToString())
            .Replace("{viga}", Beam(s).ToString()).Replace("{pilar}", Column(s).ToString()).Replace("{laje}", slab.ToString());
        return (request, s, "[" + json + "]");
    });

    [Theory]
    [MemberData(nameof(Requests))]
    public void Pedido_novo_e_recusado_com_o_que_corrigir_ou_aceito_com_aviso(string model, string request, string operation, string expected)
    {
        var s = model == "c" ? Concrete.Value : Steel.Value;
        var slab = model == "c" ? Slab() : 0;
        string Fill(string t) => t.Replace("{base}", Base(s).ToString()).Replace("{topo}", Top(s).ToString())
            .Replace("{viga}", Beam(s).ToString()).Replace("{pilar}", Column(s).ToString()).Replace("{laje}", slab.ToString());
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

        TestContext.Current.SendDiagnosticMessage($"{request}: {answer}");
        Assert.True(Fill(expected).Split(" || ").Any(x => answer.Contains(x, StringComparison.Ordinal)), $"{request}\n{answer}");
    }

    // Laje de 5 x 4 m no topo do pórtico de concreto, criada uma vez.
    private static readonly Lazy<int> SlabId = new(() =>
    {
        Approve(Concrete.Value, """[{"tipo":"acrescentar_placa","contorno":[[0,0,3],[5,0,3],[5,4,3],[0,4,3]],"espessura":0.1,"material":"C30"}]""");
        return Concrete.Value.Document.Plates.Keys.Max();
    });
    private static int Slab() => SlabId.Value;

    // Pedidos de resultado: (pedido, ferramenta, trecho esperado na resposta)
    public static TheoryData<string, string> Queries => new()
    {
        { "verificação da barra 99", "99" },
        { "resultado da ELU 9", "ELU 9" },
        { "resultado da envoltoria com uma combinação só", "não tem envoltória" },
        { "resultado da elu 1 minúsculo e sem espaço", "\"ELU 1\"" },
        { "como faço a barra 99 passar", "99" },
        { "fundação 5 num modelo sem fundação", "fundaç" },
    };

    private static readonly Lazy<string> SteelFile = new(() =>
    {
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"gerar_portico","vaos":[5],"alturas":[3],"secaoPilar":"W 310 x 32,7","secaoViga":"W 310 x 32,7","material":"MR250","apoio":"engaste"},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"},
             {"tipo":"acrescentar_carga_barra","caso":"Q","barras":[2],"valor":-10},
             {"tipo":"acrescentar_combinacao","nome":"ELU 1","fatores":{"Q":1.5}}]
            """);
        return Save(s);
    });

    [Theory]
    [MemberData(nameof(Queries))]
    public void Pedido_de_resultado_responde_ou_diz_o_que_nao_existe(string request, string expected)
    {
        var path = SteelFile.Value;
        string answer;
        try
        {
            object r = request switch
            {
                "verificação da barra 99" => DesignTools.Checks(path, barra: 99),
                "resultado da ELU 9" => ReadTools.Results(path, state: "ELU 9"),
                "resultado da envoltoria com uma combinação só" => ReadTools.Results(path, state: "envoltoria"),
                "resultado da elu 1 minúsculo e sem espaço" => ReadTools.Results(path, state: "elu1"),
                "como faço a barra 99 passar" => DesignTools.HowToPass(99, path: path),
                _ => FoundationTools.Foundations(path, fundacao: 5),
            };
            answer = "RESPOSTA: " + JsonSerializer.Serialize(r, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        }
        catch (Exception e)
        {
            answer = "ERRO " + e.GetType().Name + ": " + e.Message;
        }

        TestContext.Current.SendDiagnosticMessage($"{request}: {answer[..Math.Min(400, answer.Length)]}");
        Assert.True(answer.Contains(expected, StringComparison.Ordinal), answer[..Math.Min(600, answer.Length)]);
    }
}
