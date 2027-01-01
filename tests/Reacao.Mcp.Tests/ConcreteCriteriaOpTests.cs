using Reacao.Codes.Concrete;
using Reacao.Editor.Assistant;
using Reacao.Editor.Editing;
using Reacao.Editor.Session;
using Reacao.Mcp.Tools;
using Xunit;
using static Reacao.Mcp.Tests.EndToEndTests;

namespace Reacao.Mcp.Tests;

/// <summary>
/// Retomada de 1/1/2027: o assistente não alcançava as configurações do concreto (a janela do módulo Concreto, que o João
/// pediu mais completa, como no Eberick). A operação criterio_concreto grava as mesmas chaves e ajustes da janela e recusa
/// o valor fora da faixa com a mensagem do próprio cálculo.
/// </summary>
public sealed class ConcreteCriteriaOpTests
{
    private const string Building = """
        {"tipo":"gerar_portico_espacial","vaosX":[5],"vaosY":[4],"alturas":[3],"secaoPilar":"Ret 20x40","secaoViga":"Ret 15x40","material":"C30","apoio":"engaste"}
        """;

    private static DocumentSession Concrete()
    {
        var s = new DocumentSession();
        Approve(s, "[" + Building + "]");
        return s;
    }

    [Fact]
    public void Grava_as_configuracoes_como_a_janela()
    {
        var s = Concrete();
        Approve(s, """
            [{"tipo":"criterio_concreto","opcoes":{"exposure":"3","concrete.humidity":"60","beam.equalBars":"0.2"},
              "naoLinearidade":true,"flechaViga":300,"noRigido":true,"torcaoReduzida":true}]
            """);
        var d = s.Document;
        Assert.Equal("3", ConcreteSettingsEdits.Value(d, ConcreteCriteriaKeys.Exposure));
        Assert.Equal("60", ConcreteSettingsEdits.Value(d, ConcreteCriteriaKeys.Humidity));
        Assert.Equal("0.2", ConcreteSettingsEdits.Value(d, ConcreteCriteriaKeys.EqualBars));
        Assert.True(ConcreteSettingsEdits.HasPhysicalNonlinearity(d));
        Assert.Equal(300, ConcreteSettingsEdits.BeamDeflection(d));
        Assert.True(d.Analysis.RigidJoints);
        Assert.True(ConcreteSettingsEdits.HasReducedBeamTorsion(d));
        // Vazio volta ao padrão.
        Approve(s, """[{"tipo":"criterio_concreto","opcoes":{"exposure":""}}]""");
        Assert.Null(ConcreteSettingsEdits.Value(s.Document, ConcreteCriteriaKeys.Exposure));
    }

    [Theory]
    [InlineData("""{"tipo":"criterio_concreto","opcoes":{"humidty":"60"}}""", "concrete.humidity")]
    [InlineData("""{"tipo":"criterio_concreto","opcoes":{"stockLength":"20"}}""", "de 6 a 15")]
    [InlineData("""{"tipo":"criterio_concreto","naoLinearidade":true,"fatorPilar":1}""", "contra a segurança")]
    [InlineData("""{"tipo":"criterio_concreto","fatorViga":0.5}""", "naoLinearidade: true")]
    [InlineData("""{"tipo":"criterio_concreto","flechaViga":0.004}""", "L/250")]
    [InlineData("""{"tipo":"criterio_concreto"}""", "ao menos uma")]
    public void Recusa_e_diz_o_que_corrigir(string op, string expected)
    {
        var s = Concrete();
        var e = Assert.ThrowsAny<Exception>(() => Proposal.Create(s.Document, "teste", "configurar o concreto", ProposalTools.Read("[" + op + "]")));
        Assert.Contains(expected, e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Sem_concreto_no_modelo_recusa()
    {
        var s = new DocumentSession();
        var e = Assert.ThrowsAny<Exception>(() => Proposal.Create(s.Document, "teste", "", ProposalTools.Read("""[{"tipo":"criterio_concreto","naoLinearidade":true}]""")));
        Assert.Contains("não tem barras nem critérios de concreto", e.Message, StringComparison.Ordinal);
    }
}
