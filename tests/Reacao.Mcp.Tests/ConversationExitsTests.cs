using System.Text.Json;
using Reacao.Editor.Assistant;
using Reacao.Editor.Session;
using Reacao.Mcp.Tools;
using Xunit;
using static Reacao.Mcp.Tests.EndToEndTests;

namespace Reacao.Mcp.Tests;

/// <summary>
/// As saídas para a tela que a conversa de ponta a ponta achou (IfcToPdfConversationTests) viraram operações (26/12):
/// P-Delta, sapatas dimensionadas com aterro, aterro na fundação, mesa travada pela laje, vibração do piso e máscara. Cada
/// uma recusa o pedido sem o dado do usuário (unidade, arquivo, viga que não é mista) e diz o que perguntar.
/// </summary>
public sealed class ConversationExitsTests
{
    private static readonly Lazy<DocumentSession> Steel = new(() =>
    {
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"gerar_portico","vaos":[6],"alturas":[3],"secaoPilar":"W 310 x 32,7","secaoViga":"W 310 x 32,7","material":"MR250","apoio":"engaste"},
             {"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true},
             {"tipo":"acrescentar_carga_barra","caso":"G","barras":[3],"valor":-10},
             {"tipo":"gerar_combinacoes"}]
            """);
        return s;
    });

    private static readonly string Dxf = Path.Combine(Path.GetTempPath(), "reacao-conversa-planta.dxf");

    // (pedido; operação; trecho esperado, alternativas separadas por " || ")
    public static TheoryData<string, string, string> Requests => new()
    {
        { "considere o P-Delta", """{"tipo":"segunda_ordem"}""", "P-Delta em cada combinação" },
        { "P-Delta (sem imperfeição no modelo)", """{"tipo":"segunda_ordem"}""", "definir_imperfeicao" },
        { "sapatas com solo de 200 kPa e 50 cm de aterro", """{"tipo":"dimensionar_sapatas","solo":200,"fck":25,"aterro":0.5}""", "aterro 0.5 m" },
        { "sapatas com aterro de 50 (cm)", """{"tipo":"dimensionar_sapatas","solo":200,"fck":25,"aterro":50}""", "metros" },
        { "sapatas com solo de 0,2 (MPa)", """{"tipo":"dimensionar_sapatas","solo":0.2,"fck":25}""", "kPa" },
        { "aterro de 1800 kgf/m³ na sapata", """{"tipo":"fundacao","elemento":"sapata","pilares":[{"no":1,"ap":0.3,"bp":0.3}],"a":1.2,"b":1.2,"altura":0.4,"fck":25,"solo":200,"aterro":0.5,"pesoAterro":1800}""", "17,7 kN/m³" },
        { "sapata com 0,5 m de aterro", """{"tipo":"fundacao","elemento":"sapata","pilares":[{"no":1,"ap":0.3,"bp":0.3}],"a":1.2,"b":1.2,"altura":0.4,"fck":25,"solo":200,"aterro":0.5}""", "aterro 0.5 m" },
        { "a laje trava a mesa de cima a cada 50 cm", """{"tipo":"criterio_aco","barras":[3],"lb":0.5,"mesa":"superior"}""", "na mesa superior" },
        { "só a mesa de cima é travada (sem dizer onde)", """{"tipo":"criterio_aco","barras":[3],"mesa":"superior"}""", "informe um deles" },
        { "vibração do piso numa viga que não é mista", """{"tipo":"vibracao_piso","barras":[3],"larguraPiso":12}""", "viga_mista" },
        { "planta em DXF sem dizer a unidade", "{\"tipo\":\"mascara\",\"arquivo\":" + JsonSerializer.Serialize(Dxf) + "}", "pergunte em que unidade" },
        { "planta em DXF desenhada em mm", "{\"tipo\":\"mascara\",\"arquivo\":" + JsonSerializer.Serialize(Dxf) + ",\"escala\":0.001}", "escala 0.001" },
        { "máscara num arquivo que não existe", """{"tipo":"mascara","arquivo":"/nao/existe/planta.dwg","escala":0.001}""", "não existe" },
        { "máscara pelo nome do arquivo só", """{"tipo":"mascara","arquivo":"planta.dxf","escala":1}""", "caminho absoluto" },
    };

    [Theory]
    [MemberData(nameof(Requests))]
    public void Saida_da_conversa_vira_operacao_e_pergunta_o_que_falta(string request, string operation, string expected)
    {
        File.WriteAllText(Dxf, "0\nEOF\n");
        var s = Steel.Value;
        var before = s.History.Current;
        string answer;
        try
        {
            var p = Proposal.Create(s.Document, "teste", request, ProposalTools.Read("[" + operation + "]"));
            answer = "ACEITO: " + string.Join(" | ", p.Changes.SelectMany(c => c).Select(c => $"{c.Alvo}: {c.Antes} → {c.Depois}"));
        }
        catch (Exception e) when (e is ProposalException or JsonException)
        {
            answer = "RECUSA: " + e.Message;
        }

        Assert.True(expected.Split(" || ").Any(x => answer.Contains(x, StringComparison.OrdinalIgnoreCase)), $"{request}\n{answer[..Math.Min(600, answer.Length)]}");
        Assert.Same(before, s.History.Current);
    }

    [Fact]
    public void Mesa_superior_trava_so_a_de_cima()
    {
        var s = new DocumentSession();
        Approve(s, """[{"tipo":"gerar_portico","vaos":[6],"alturas":[3],"secaoPilar":"W 310 x 32,7","secaoViga":"W 310 x 32,7","material":"MR250","apoio":"engaste"}]""");
        Approve(s, """[{"tipo":"criterio_aco","barras":[3],"lb":0.5,"mesa":"superior"}]""");
        var lb = Reacao.Editor.Editing.CriterionEdits.Effective(s.Document, s.Document.Members[3]).LateralBuckling!;
        Assert.Equal(0.5, lb.Top!.UnbracedLength);
        Assert.Null(lb.Bottom);
    }

    [Fact]
    public void Segunda_ordem_liga_o_P_Delta_no_criterio_do_calculo()
    {
        var s = new DocumentSession();
        Approve(s, """[{"tipo":"gerar_portico","vaos":[6],"alturas":[3],"secaoPilar":"W 310 x 32,7","secaoViga":"W 310 x 32,7","material":"MR250","apoio":"engaste"}]""");
        Approve(s, """[{"tipo":"segunda_ordem"}]""");
        Assert.True(s.Document.Analysis.PDelta.Enabled);
    }
}
