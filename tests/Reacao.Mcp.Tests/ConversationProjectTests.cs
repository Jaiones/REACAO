using System.Text.Json;
using Reacao.Editor.Assistant;
using Reacao.Editor.Session;
using Reacao.Mcp.Tools;
using Xunit;
using static Reacao.Mcp.Tests.EndToEndTests;

namespace Reacao.Mcp.Tests;

/// <summary>
/// Projeto inteiro por conversa, do pedido em texto ao memorial: galpão, sobrado de concreto e torre. Cada fala do
/// engenheiro traz as tentativas que um cliente de IA mandaria, na ordem, com os erros naturais da transcrição (dado que
/// o engenheiro não deu, perfil escrito do jeito dele, unidade trocada). O servidor recusa ou avisa; a recusa que manda
/// perguntar ao usuário conta como pergunta, as outras como correção. A última tentativa de cada fala entra limpa. Os
/// números de perguntas e correções estão em docs/assistente-baterias.md.
/// </summary>
public sealed class ConversationProjectTests
{
    /// <summary>Uma fala: o pedido, as tentativas do cliente e, para cada recusa que pede pergunta, a resposta do engenheiro.</summary>
    private sealed record Turn(string Pedido, params Func<DocumentSession, string>[] Tentativas);

    private sealed record Count(int Perguntas, int Correcoes, List<string> Log);

    private static Count Talk(DocumentSession s, IEnumerable<Turn> turns)
    {
        var count = new Count(0, 0, []);
        var (questions, corrections) = (0, 0);
        foreach (var t in turns)
        {
            for (var i = 0; i < t.Tentativas.Length; i++)
            {
                var json = "[" + t.Tentativas[i](s) + "]";
                string? problem;
                try
                {
                    var p = Proposal.Create(s.Document, "conversa", t.Pedido, ProposalTools.Read(json));
                    var text = string.Join(" | ", p.Changes.SelectMany(c => c).Select(c => $"{c.Alvo}: {c.Depois}"));
                    problem = text.Contains("confira se", StringComparison.Ordinal) ? "AVISO " + text : null;
                }
                catch (Exception e) when (e is ProposalException or JsonException)
                {
                    problem = "RECUSA " + e.Message;
                }

                if (i == t.Tentativas.Length - 1)
                {
                    Assert.True(problem is null, $"{t.Pedido}: a última tentativa precisa entrar limpa.\n{problem}");
                    Approve(s, json);
                }
                else
                {
                    Assert.True(problem is not null, $"{t.Pedido}: a tentativa {i + 1} entrou, mas a conversa esperava recusa ou aviso.");
                    var question = problem.Contains("Pergunte ao usuário", StringComparison.Ordinal) || problem.Contains("Falta ", StringComparison.Ordinal);
                    if (question) questions++; else corrections++;
                    count.Log.Add($"{(question ? "pergunta" : "correção")} em \"{t.Pedido}\": {problem[..Math.Min(220, problem.Length)]}");
                }
            }
        }

        return count with { Perguntas = questions, Correcoes = corrections };
    }

    private static string Ids(DocumentSession s, Func<Reacao.Core.Model.Member, bool> which) =>
        string.Join(",", s.Document.Members.Values.Where(which).Select(m => m.Id));

    private static void Report(string project, Count c, string path, string folder)
    {
        foreach (var line in c.Log)
            TestContext.Current.TestOutputHelper?.WriteLine(line);
        TestContext.Current.TestOutputHelper?.WriteLine($"{project}: {c.Perguntas} pergunta(s), {c.Correcoes} correção(ões)");
        var checks = DesignTools.Checks(path, limite: 1000);
        Assert.Null(checks.Aviso);
        Assert.NotEmpty(checks.Barras);
        var memorial = ExportTools.Export("memorial", folder, project, path: path, nivel: "resumo");
        Assert.True(new FileInfo(memorial.Gravados.Single()).Length > 1000);
    }

    [Fact]
    public void Galpao_de_Belem_por_conversa_ate_o_memorial()
    {
        var s = new DocumentSession();
        const string shed = """
            "tipo":"gerar_galpao","vao":20,"modulos":[5,5,5,5,5,5],"alturaPilar":6,"alturaCumeeira":8,
            "secaoPilar":"W 360 x 32,9","secaoViga":"W 360 x 32,9","secaoTerca":"W 150 x 13,0","material":"MR250","apoio":"rotula"
            """;
        var c = Talk(s,
        [
            new("Galpão de 20 × 30 m em Belém, pé-direito 6 m, cumeeira a 8 m, pórticos a cada 5 m, pilares e vigas W 360 x 32,9, terças W 150 x 13,0, contraventamento L 50 x 50 x 5, MR250, bases rotuladas",
                _ => "{" + shed + ""","secaoContraventamento":"L 50 x 50 x 5"}""",                        // não disse quantas terças
                _ => "{" + shed + ""","tercas":3,"secaoContraventamento":"L 50 x 50 x 5"}""",             // "3 por água"
                _ => "{" + shed + ""","tercas":3,"secaoContraventamento":"L 50 x 5"}"""),                 // "a L 50 x 5"
            new("Peso próprio, telha 0,3 kN/m e sobrecarga de 0,5 kN/m nas terças",
                x => $$"""{"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true},{"tipo":"acrescentar_caso","nome":"Q","natureza":"sobrecarga"}""",
                x => $$"""
                    {"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true},{"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"},
                    {"tipo":"acrescentar_carga_barra","caso":"G","barras":[{{Ids(x, m => m.Section.Name == "W 150 x 13,0")}}],"valor":-0.3},
                    {"tipo":"acrescentar_carga_barra","caso":"Q","barras":[{{Ids(x, m => m.Section.Name == "W 150 x 13,0")}}],"valor":-0.5}
                    """),
            new("Vento de Belém, Cpi 0,2, só a 0° e 90°",
                _ => """{"tipo":"gerar_vento","v0":0,"latitude":-1.4558,"longitude":-48.4902,"cpi":0.2,"direcoes":[0,90]}""",
                _ => """
                    {"tipo":"acrescentar_pano","contorno":[[0,0,0],[20,0,0],[20,0,6],[10,0,8],[0,0,6]]},
                    {"tipo":"acrescentar_pano","contorno":[[0,30,0],[20,30,0],[20,30,6],[10,30,8],[0,30,6]]},
                    {"tipo":"acrescentar_pano","contorno":[[0,0,0],[0,30,0],[0,30,6],[0,0,6]]},
                    {"tipo":"acrescentar_pano","contorno":[[20,0,0],[20,30,0],[20,30,6],[20,0,6]]},
                    {"tipo":"acrescentar_pano","contorno":[[0,0,6],[0,30,6],[10,30,8],[10,0,8]],"vao":[1,0,0.2]},
                    {"tipo":"acrescentar_pano","contorno":[[10,0,8],[10,30,8],[20,30,6],[20,0,6]],"vao":[1,0,-0.2]},
                    {"tipo":"gerar_vento","v0":0,"latitude":-1.4558,"longitude":-48.4902,"cpi":[0.2],"direcoes":[0,90]}
                    """),
            new("Gere as combinações", _ => """{"tipo":"gerar_combinacoes"}"""),
        ]);
        var path = Save(s);
        var folder = Directory.CreateTempSubdirectory("conversa-").FullName;
        try
        {
            Report("galpao", c, path, folder);
            Assert.Equal((2, 2), (c.Perguntas, c.Correcoes));
        }
        finally
        {
            File.Delete(path);
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void Sobrado_de_concreto_por_conversa_ate_o_memorial()
    {
        var s = new DocumentSession();
        static string Frame(string column, string beam) => $$"""
            {"tipo":"gerar_portico_espacial","vaosX":[4,4],"vaosY":[5],"alturas":[2.8,2.8],"secaoPilar":"{{column}}","secaoViga":"{{beam}}","material":"C25","apoio":"engaste"}
            """;
        static string Slabs(double t) => string.Join(",", new[] { 2.8, 5.6 }.Select(z => $$"""
            {"tipo":"acrescentar_placa","contorno":[[0,0,{{z}}],[8,0,{{z}}],[8,5,{{z}}],[0,5,{{z}}]],"espessura":{{t}},"material":"C25","malha":1}
            """));
        string Plates(DocumentSession x) => string.Join(",", x.Document.Plates.Keys);
        string Bases(DocumentSession x, double a) => string.Join(",", x.Document.Supports.Keys.Order().Select(n => $$"""
            {"tipo":"fundacao","elemento":"sapata","pilares":[{"no":{{n}},"ap":0.2,"bp":0.4}],"a":{{a}},"b":{{a}},"altura":0.4,"fck":25,"solo":150}
            """));
        var c = Talk(s,
        [
            new("Sobrado de concreto de 8 × 5 m, dois pavimentos de 2,8 m, pilares 20x40 nos cantos e no meio do lado de 8 m, vigas 15x40, C25, bases engastadas",
                _ => Frame("20x40", "15x40"),
                _ => Frame("Ret 20x40", "Ret 15x40")),
            new("Lajes maciças de 10 cm nos dois pisos",
                _ => Slabs(10),
                _ => Slabs(0.1)),
            new("Peso próprio, revestimento de 1 kN/m² e sobrecarga residencial de 1,5 kN/m² nas lajes",
                x => $$"""
                    {"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true},{"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"},
                    {"tipo":"carga_laje","caso":"G","lajes":[{{Plates(x)}}],"valor":1},{"tipo":"carga_laje","caso":"Q","lajes":[{{Plates(x)}}],"valor":1.5}
                    """,
                x => $$"""
                    {"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true},{"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"},
                    {"tipo":"carga_laje","caso":"G","lajes":[{{Plates(x)}}],"valor":-1},{"tipo":"carga_laje","caso":"Q","lajes":[{{Plates(x)}}],"valor":-1.5}
                    """),
            new("Gere as combinações", _ => """{"tipo":"gerar_combinacoes"}"""),
            new("Sapatas de 120 × 120 cm, 40 cm de altura, solo de 150 kPa, fck 25",
                x => Bases(x, 120),
                x => Bases(x, 1.2)),
        ]);
        var path = Save(s);
        var folder = Directory.CreateTempSubdirectory("conversa-").FullName;
        try
        {
            Report("sobrado", c, path, folder);
            Assert.Equal(s.Document.Supports.Count, FoundationTools.Foundations(path).Fundacoes.Count);
            Assert.Equal((0, 4), (c.Perguntas, c.Correcoes));
        }
        finally
        {
            File.Delete(path);
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void Torre_de_telecomunicacao_por_conversa_ate_o_memorial()
    {
        var s = new DocumentSession();
        static string Tower(string sides) => $$"""
            {"tipo":"gerar_torre","lados":{{sides}},"larguraBase":3,"larguraTopo":1,"altura":30,"paineis":15,"diagonal":"x",
             "secaoMontante":"L 75 x 8","secaoDiagonal":"L 50 x 5","material":"MR250","apoio":"rotula"}
            """;
        var c = Talk(s,
        [
            new("Torre quadrada de 30 m, base de 3 m e topo de 1 m, 15 painéis, diagonais em X, montantes L 75 x 8, diagonais L 50 x 5, MR250, bases rotuladas",
                _ => Tower("\"quadrada\""),
                _ => Tower("4")),
            new("Vento de V0 30 m/s, categoria II, direto nas barras da torre",
                x => $$"""{"tipo":"vento_barras","barras":[{{Ids(x, _ => true)}}],"arranjo":"torre_quadrada"}""",
                _ => """{"tipo":"gerar_vento","v0":30,"cpi":[0],"categoria":"II"}"""),
            new("(continua) as barras da torre recebem o vento",
                x => $$"""{"tipo":"vento_barras","barras":[{{Ids(x, _ => true)}}],"arranjo":"torre_quadrada","direcoes":[0,45]}"""),
            new("Peso próprio e antenas de 2 kN em cada canto do topo",
                x => $$"""
                    {"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true},
                    {"tipo":"acrescentar_carga_nodal","caso":"G","nos":[{{string.Join(",", x.Document.Nodes.Values.Where(n => Math.Abs(n.Z - 30) < 1e-6).Select(n => n.Id))}}],"fz":-2}
                    """),
            new("Gere as combinações", _ => """{"tipo":"gerar_combinacoes"}"""),
        ]);
        var path = Save(s);
        var folder = Directory.CreateTempSubdirectory("conversa-").FullName;
        try
        {
            Report("torre", c, path, folder);
            Assert.Equal((0, 2), (c.Perguntas, c.Correcoes));
        }
        finally
        {
            File.Delete(path);
            Directory.Delete(folder, true);
        }
    }
}
