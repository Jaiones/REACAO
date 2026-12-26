using Reacao.Editor.Assistant;
using Reacao.Editor.Session;
using Reacao.Mcp.Tools;
using Xunit;
using static Reacao.Mcp.Tests.EndToEndTests;

namespace Reacao.Mcp.Tests;

/// <summary>
/// Bateria de pedidos como um engenheiro escreve e como o cliente de IA os transcreve: erros de digitação, acento,
/// maiúscula, vírgula decimal, unidade no número, kgf ou cm passados como kN ou m, e dados faltando. O certo é recusar
/// com o que corrigir (ou o que perguntar ao usuário) ou aceitar com o aviso da unidade na diferença; nunca aceitar
/// calado nem falhar sem motivo. Primeira rodada (26/12): 19 de 26 certos; os 7 que falhavam estão consertados.
/// Roda sem cliente de IA: o que se confere é o que o servidor devolve para o texto que o cliente mandaria.
/// </summary>
public sealed class EngineerRequestsTests
{
    // (pedido do engenheiro, operação que chega ao servidor, trecho esperado na recusa ou na diferença)
    public static TheoryData<string, string, string> Requests => new()
    {
        { "gera um galpão de 15 m", """{"tipo":"gerar_galpão","vao":15}""", "Você quis dizer \"gerar_galpao\"" },
        { "Gerar Galpao", """{"tipo":"Gerar_Galpao","vao":15}""", "Você quis dizer \"gerar_galpao\"" },
        { "carga nas barras", """{"tipo":"acrescentar_carga_barras","caso":"Q","barras":[3],"valor":-2}""", "\"acrescentar_carga_barra\"" },
        { "acresentar carga no nó", """{"tipo":"acresentar_carga_nodal","caso":"Q","nos":[2],"fz":-2}""", "\"acrescentar_carga_nodal\"" },
        { "valro -2", """{"tipo":"acrescentar_carga_barra","caso":"Q","barras":[3],"valro":-2}""", "Você quis dizer \"valor\"" },
        { "secao do pillar", """{"tipo":"gerar_portico","vaos":[5],"alturas":[3],"secaoPillar":"W 310 x 32,7","secaoViga":"W 310 x 32,7","material":"MR250","y":9}""", "\"secaoPilar\"" },
        { "6,5 kN/m", """{"tipo":"acrescentar_carga_barra","caso":"Q","barras":[3],"valor":"6,5"}""", "ponto decimal" },
        { "5 tf", """{"tipo":"acrescentar_carga_barra","caso":"Q","barras":[3],"valor":"5 tf"}""", "converta e mostre a conversão" },
        { "500 kgf/m passado como kN/m", """{"tipo":"acrescentar_carga_barra","caso":"Q","barras":[3],"valor":-500}""", "N/m ou kgf/m" },
        { "50 tf passado como kgf", """{"tipo":"acrescentar_carga_nodal","caso":"Q","nos":[2],"fz":-50000}""", "N ou kgf" },
        { "20 kN no nó 2, sem caso", """{"tipo":"acrescentar_carga_nodal","nos":[2],"fz":-20}""", "Falta \"caso\"" },
        { "20 kN no caso Q, sem nó", """{"tipo":"acrescentar_carga_nodal","caso":"Q","fz":-20}""", "Falta \"nos\"" },
        { "viga de 300 cm passada em m", """{"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":3,"xf":300,"yf":0,"zf":3,"secao":"W 310 x 32,7","material":"MR250"}""", "veio em cm" },
        { "laje de 12 cm", """{"tipo":"acrescentar_placa","contorno":[[0,0,3],[5,0,3],[5,5,3],[0,5,3]],"espessura":12,"material":"C30"}""", "em cm" },
        { "W310x32,7 sem espaço", """{"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":3,"xf":0,"yf":4,"zf":3,"secao":"W310x32,7","material":"MR250"}""", "W 310 x 32,7, MR250" },
        { "32.7 com ponto", """{"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":3,"xf":0,"yf":4,"zf":3,"secao":"W 310 x 32.7","material":"MR250"}""", "W 310 x 32,7" },
        { "minúsculas", """{"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":3,"xf":0,"yf":4,"zf":3,"secao":"w 310 x 32,7","material":"mr250"}""", "W 310 x 32,7, MR250" },
        { "aço A36", """{"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":3,"xf":0,"yf":4,"zf":3,"secao":"W 310 x 32,7","material":"A36"}""", "ASTM A36" },
        { "barra sem perfil", """{"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":3,"xf":0,"yf":4,"zf":3,"material":"MR250"}""", "pergunte ao usuário qual perfil" },
        { "caso q minúsculo", """{"tipo":"acrescentar_carga_barra","caso":"q","barras":[3],"valor":-2}""", "caso Q" },
        { "base engastada", """{"tipo":"definir_apoio","pontos":[[5,0,0]],"apoio":"engastado"}""", "engaste" },
        { "base articulada", """{"tipo":"definir_apoio","pontos":[[5,0,0]],"apoio":"articulado"}""", "rótula" },
        { "variável com acento", """{"tipo":"acrescentar_caso","nome":"Q2","natureza":"variável"}""", "variavel" },
        { "para baixo em -Z", """{"tipo":"acrescentar_carga_barra","caso":"Q","barras":[3],"valor":-2,"direcao":"-Z"}""", "sinal do valor" },
        { "vento sem V0 nem local", """{"tipo":"gerar_vento","cpi":[0.2]}""", "Falta \"v0\"" },
        { "pedido sem tipo", """{"vao":15}""", "campo \"tipo\"" },
    };

    private static readonly Lazy<DocumentSession> Frame = new(() =>
    {
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"gerar_portico","vaos":[5],"alturas":[3],"secaoPilar":"W 310 x 32,7","secaoViga":"W 310 x 32,7","material":"MR250","apoio":"engaste"},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"}]
            """);
        return s;
    });

    /// <summary>Os pedidos prontos para mandar, para a medida de "falhar bem" (<see cref="FailureQualityTests"/>).</summary>
    internal static IEnumerable<(string Request, DocumentSession Session, string Json)> Cases() =>
        Requests.Select(r => ((string)((Xunit.ITheoryDataRow)r).GetData()[0]!, Frame.Value, "[" + (string)((Xunit.ITheoryDataRow)r).GetData()[1]! + "]"));

    [Theory]
    [MemberData(nameof(Requests))]
    public void Pedido_como_o_engenheiro_escreve_e_recusado_com_o_que_corrigir_ou_aceito_com_aviso(string request, string operation, string expected)
    {
        string answer;
        try
        {
            var p = Proposal.Create(Frame.Value.Document, "teste", request, ProposalTools.Read("[" + operation + "]"));
            answer = string.Join(" | ", p.Changes.SelectMany(c => c).Select(c => $"{c.Alvo}: {c.Antes} → {c.Depois}"));
        }
        catch (Exception e) when (e is ProposalException or System.Text.Json.JsonException)
        {
            answer = e.Message;
        }

        Assert.Contains(expected, answer, StringComparison.Ordinal);
    }
}
