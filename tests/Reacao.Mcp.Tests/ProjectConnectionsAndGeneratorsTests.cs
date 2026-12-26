using Reacao.Core.Model;
using Reacao.Editor.Assistant;
using Reacao.Editor.Session;
using Reacao.Mcp.Tools;
using Xunit;
using static Reacao.Mcp.Tests.EndToEndTests;

namespace Reacao.Mcp.Tests;

/// <summary>
/// O que entrou no main em 26/12 e o assistente passou a alcançar (pedido do coordenador): ligações do projeto inteiro pelo
/// cálculo (escolher, padronizar, refazer, as contas do quadro "Ligações do projeto"), passarela em treliça e tesoura
/// treliçada no galpão. Nada entra antes da aprovação; o que muda aparece na diferença.
/// </summary>
[Collection(nameof(AnalysisCacheTests))]
public sealed class ProjectConnectionsAndGeneratorsTests
{
    private const string Shed = """
        {"tipo":"gerar_galpao","vao":10,"modulos":[5,5],"alturaPilar":5,"alturaCumeeira":6,"tercas":2,"secaoPilar":"W 250 x 25,3","secaoViga":"W 250 x 25,3",
         "secaoTerca":"W 150 x 13,0","secaoContraventamento":"L 50 x 5","material":"MR250","apoio":"rotula"}
        """;

    [Fact]
    public void Passarela_entra_so_depois_de_aprovar_com_casos_e_massa()
    {
        var s = new DocumentSession();
        var ops = ProposalTools.Read("""[{"tipo":"gerar_passarela","vao":12,"paineis":6,"altura":2,"largura":2.5,"material":"ASTM A572 Grau 50"}]""");
        var p = Proposal.Create(s.Document, "conversa", "passarela de 12 m", ops);
        Assert.Empty(s.Document.Members);
        var lines = p.Changes.Single().Select(c => c.Alvo + " " + c.Depois).ToList();
        Assert.Contains(lines, l => l.Contains("Tubo Ø 168,30 x 6,35", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.Contains("multidão 5 kN/m²", StringComparison.Ordinal));
        Assert.True(p.Apply(s.History, [0]));
        Assert.NotEmpty(s.Document.Members);
        Assert.Equal(4, s.Document.Supports.Count);
        Assert.True(s.Document.LoadCases.Count >= 2);

        var bad = Assert.Throws<ProposalException>(() => Proposal.Create(s.Document, "conversa", "",
            ProposalTools.Read("""[{"tipo":"gerar_passarela","vao":12,"paineis":6,"altura":2,"largura":2.5,"material":"MR250","modelo":"vierendeel"}]""")));
        Assert.Contains("pratt, howe ou warren", bad.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Galpao_com_tesoura_trelicada_mostra_a_tesoura_na_diferenca()
    {
        var s = new DocumentSession();
        var json = "[" + Shed.Replace("\"apoio\":\"rotula\"", "\"apoio\":\"rotula\",\"tesoura\":{\"altura\":1,\"secaoDiagonal\":\"L 50 x 5\"}") + "]";
        var p = Proposal.Create(s.Document, "conversa", "galpão com tesoura", ProposalTools.Read(json));
        var truss = Assert.Single(p.Changes.Single(), c => c.Alvo == "tesoura treliçada em cada pórtico");
        Assert.Contains("pratt", truss.Depois, StringComparison.Ordinal);
        Assert.True(p.Apply(s.History, [0]));
        // banzo de baixo a 1 m do beiral e montantes/diagonais rotulados
        Assert.Contains(s.Document.Members.Values, m => Math.Abs(m.Start.Z - 4) < 1e-6 && Math.Abs(m.End.Z - 4) < 1e-6);
        Assert.Contains(s.Document.Members.Values, m => m.Behavior == MemberBehavior.Truss && m.Design?.Role == MemberRole.Brace && Math.Abs(m.Start.X - m.End.X) < 1e-6 && m.Start.Z > 3.9);

        var crane = Shed.Replace("\"apoio\":\"rotula\"", "\"apoio\":\"rotula\",\"tesoura\":{\"altura\":1},\"mezanino\":{\"largura\":3,\"altura\":3,\"secaoViga\":\"W 250 x 25,3\"}");
        var refused = Assert.Throws<ProposalException>(() => Proposal.Create(new DocumentSession().Document, "conversa", "", ProposalTools.Read("[" + crane + "]")));
        Assert.Contains("sem mezanino", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Ligacoes_do_projeto_escolhe_padroniza_e_refaz_pelo_calculo()
    {
        var s = new DocumentSession();
        Approve(s, "[" + Shed + """
            ,{"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true},{"tipo":"acrescentar_caso","nome":"Q","natureza":"sobrecarga"}]
            """);
        var purlins = string.Join(",", s.Document.Members.Values.Where(m => m.Section.Name == "W 150 x 13,0").Select(m => m.Id));
        Approve(s, $$"""
            [{"tipo":"acrescentar_carga_barra","caso":"G","barras":[{{purlins}}],"valor":-0.3},{"tipo":"acrescentar_carga_barra","caso":"Q","barras":[{{purlins}}],"valor":-0.5},
             {"tipo":"gerar_combinacoes"}]
            """);

        // Sem nada gravado, refazer não tem o que trocar; escolher põe ligação em encontros e bases.
        var nothing = Assert.Throws<ProposalException>(() => Proposal.Create(s.Document, "conversa", "", ProposalTools.Read("""[{"tipo":"ligacoes_projeto","modo":"refazer"}]""")));
        Assert.Contains("não há o que refazer", nothing.Message, StringComparison.Ordinal);
        var before = s.History.Current;
        var p = Proposal.Create(s.Document, "conversa", "ligações do galpão", ProposalTools.Read("""[{"tipo":"ligacoes_projeto"}]"""));
        Assert.Same(before, s.History.Current);
        var lines = p.Changes.Single();
        Assert.Contains(lines, c => c.Alvo.StartsWith("ligação ", StringComparison.Ordinal) && c.Depois.Contains("placa de base", StringComparison.Ordinal));
        Assert.All(lines.Where(c => c.Alvo.StartsWith("nó ", StringComparison.Ordinal)), c => Assert.StartsWith("fica sem ligação: ", c.Depois, StringComparison.Ordinal));
        var standard = Proposal.Create(s.Document, "conversa", "padronizar", ProposalTools.Read("""[{"tipo":"ligacoes_projeto","modo":"padronizar"}]"""));
        Assert.Contains(standard.Changes.Single(), c => c.Alvo == "detalhes diferentes");
        Assert.True(p.Apply(s.History, [0]));
        Assert.Equal(lines.Count(c => c.Alvo.StartsWith("ligação ", StringComparison.Ordinal)), s.Document.Connections.Count);

        // Tudo gravado pelo cálculo passa: refazer diz que não há o que trocar; escolher não acha encontro livre.
        Assert.Contains("passam", Assert.Throws<ProposalException>(() =>
            Proposal.Create(s.Document, "conversa", "", ProposalTools.Read("""[{"tipo":"ligacoes_projeto","modo":"refazer"}]"""))).Message, StringComparison.Ordinal);
        var folga = Assert.Throws<ProposalException>(() => Proposal.Create(s.Document, "conversa", "", ProposalTools.Read("""[{"tipo":"ligacoes_projeto","modo":"padronizar","folga":10}]""")));
        Assert.Contains("entre 0 e 0,5", folga.Message, StringComparison.Ordinal);
    }
}
