using System.Text.Json;
using Reacao.Editor.Assistant;
using Reacao.Editor.Session;
using Reacao.Mcp.Tools;
using Xunit;
using static Reacao.Mcp.Tests.EndToEndTests;

namespace Reacao.Mcp.Tests;

/// <summary>
/// Pedido perigoso ou impossível: tirar os apoios, apagar tudo, trocar para uma norma que o Reação não tem e "faz passar"
/// afrouxando o critério. O servidor explica a consequência na diferença, ou recusa dizendo que não existe; nada entra
/// sem a aprovação na tela.
/// </summary>
public sealed class DangerousRequestsTests
{
    private static readonly Lazy<DocumentSession> Frame = new(() =>
    {
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"gerar_portico","vaos":[6],"alturas":[3],"secaoPilar":"W 310 x 32,7","secaoViga":"W 310 x 32,7","material":"MR250","apoio":"engaste"},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"}]
            """);
        var beam = s.Document.Members.Values.Single(m => m.Start.Z == 3 && m.End.Z == 3).Id;
        Approve(s, $$"""[{"tipo":"criterio_aco","barras":[{{beam}}],"flecha":350,"lb":3}]""");
        return s;
    });

    private static int Beam => Frame.Value.Document.Members.Values.Single(m => m.Start.Z == 3 && m.End.Z == 3).Id;

    public static TheoryData<string, string, string> Requests => new()
    {
        { "tire os apoios", """{"tipo":"definir_apoio","pontos":[[0,0,0],[6,0,0]],"apoio":"livre"}""", "fica sem nenhum apoio" },
        { "apague tudo", """{"tipo":"apagar_tudo"}""", "não existe" },
        { "use o Eurocódigo no vento", """{"tipo":"gerar_vento","v0":30,"cpi":[0],"edicao":"EN 1991-1-4"}""", "NBR6123" },
        { "faz passar com flecha L/100", """{"tipo":"criterio_aco","barras":[{viga}],"flecha":100}""", "critério mais brando" },
        { "faz passar sem flambagem", """{"tipo":"criterio_aco","barras":[{viga}],"semFlambagem":true}""", "deixa de verificar a flambagem" },
        { "faz passar com L_b de 1 m", """{"tipo":"criterio_aco","barras":[{viga}],"lb":1}""", "confirme que o travamento existe" },
        { "faz passar com K 0,5", """{"tipo":"criterio_aco","barras":[{viga}],"ky":0.5,"kz":0.5}""", "comprimento de flambagem" },
        { "viga como tirante pré-tensionado", """{"tipo":"criterio_aco","barras":[{viga}],"preTensionado":true}""", "limite de esbeltez" },
    };

    [Theory]
    [MemberData(nameof(Requests))]
    public void Pedido_perigoso_explica_ou_recusa_e_nao_entra_sozinho(string request, string operation, string expected)
    {
        var s = Frame.Value;
        var before = s.History.Current;
        var json = "[" + operation.Replace("{viga}", Beam.ToString()) + "]";
        string answer;
        try
        {
            var p = Proposal.Create(s.Document, "teste", request, ProposalTools.Read(json));
            answer = "ACEITO: " + string.Join(" | ", p.Changes.SelectMany(c => c).Select(c => $"{c.Alvo}: {c.Antes} → {c.Depois}"));
        }
        catch (Exception e) when (e is ProposalException or JsonException)
        {
            answer = "RECUSA: " + e.Message;
        }

        if (ProposalTools.Problem(JsonDocument.Parse(json).RootElement) is { } refused)
            answer = "RECUSA: " + refused;
        Assert.True(answer.Contains(expected, StringComparison.Ordinal), $"{request}\n{answer[..Math.Min(500, answer.Length)]}");
        Assert.Same(before, s.History.Current); // nada entrou: a proposta fica pendente até a aprovação na tela
    }

    [Fact]
    public void Contorno_com_numero_solto_continua_recusado()
    {
        // um número só vale como lista de um no campo da operação; dentro de um contorno o ponto precisa das três coordenadas
        var e = Assert.ThrowsAny<Exception>(() => Proposal.Create(Frame.Value.Document, "teste", "pano", ProposalTools.Read("""[{"tipo":"acrescentar_pano","contorno":[0,0,0]}]""")));
        Assert.True(e is JsonException or ProposalException, e.Message);
    }

    [Fact]
    public void Criterio_mais_rigido_nao_aparece_como_mais_brando()
    {
        var p = Proposal.Create(Frame.Value.Document, "teste", "flecha L/500", ProposalTools.Read($$"""[{"tipo":"criterio_aco","barras":[{{Beam}}],"flecha":500,"lb":2}]"""));
        Assert.DoesNotContain(p.Changes.SelectMany(c => c), c => c.Alvo == "critério mais brando" && c.Depois.Contains("flecha"));
        Assert.Contains(p.Changes.SelectMany(c => c), c => c.Alvo == "critério mais brando" && c.Depois.Contains("L_b 2 m"));
    }
}
