using Reacao.Editor.Assistant;
using Reacao.Editor.Session;
using Reacao.Mcp.Tools;
using Xunit;
using static Reacao.Mcp.Tests.EndToEndTests;

namespace Reacao.Mcp.Tests;

/// <summary>
/// Perguntas sobre o resultado (pedido do coordenador, 26/12): "qual o pilar mais crítico e por quê", "de onde veio este
/// momento" e "o que muda se o vento for 40 m/s". Cada resposta traz a barra, a combinação e o item da norma, com os
/// números da aba de verificações; nada é calculado pelo assistente. Galpão pequeno de 10 × 10 m com vento da NBR 6123.
/// </summary>
[Collection(nameof(AnalysisCacheTests))]
public sealed class ResultQuestionsTests
{
    private const string Wind = """{"tipo":"gerar_vento","v0":{v0},"cpi":[0],"direcoes":[0,90],"categoria":"II"}""";

    private static readonly Lazy<string> Shed = new(() =>
    {
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"gerar_galpao","vao":10,"modulos":[5,5],"alturaPilar":5,"alturaCumeeira":6,"tercas":2,"secaoPilar":"W 250 x 25,3","secaoViga":"W 250 x 25,3",
              "secaoTerca":"W 150 x 13,0","secaoContraventamento":"L 50 x 5","material":"MR250","apoio":"rotula"},
             {"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true},{"tipo":"acrescentar_caso","nome":"Q","natureza":"sobrecarga"},
             {"tipo":"acrescentar_pano","contorno":[[0,0,0],[10,0,0],[10,0,5],[5,0,6],[0,0,5]]},
             {"tipo":"acrescentar_pano","contorno":[[0,10,0],[10,10,0],[10,10,5],[5,10,6],[0,10,5]]},
             {"tipo":"acrescentar_pano","contorno":[[0,0,0],[0,10,0],[0,10,5],[0,0,5]]},
             {"tipo":"acrescentar_pano","contorno":[[10,0,0],[10,10,0],[10,10,5],[10,0,5]]},
             {"tipo":"acrescentar_pano","contorno":[[0,0,5],[0,10,5],[5,10,6],[5,0,6]],"vao":[1,0,0.2]},
             {"tipo":"acrescentar_pano","contorno":[[5,0,6],[5,10,6],[10,10,5],[10,0,5]],"vao":[1,0,-0.2]},
             {{wind}}]
            """.Replace("{{wind}}", Wind.Replace("{v0}", "30")));
        var purlins = string.Join(",", s.Document.Members.Values.Where(m => m.Section.Name == "W 150 x 13,0").Select(m => m.Id));
        Approve(s, $$"""
            [{"tipo":"acrescentar_carga_barra","caso":"G","barras":[{{purlins}}],"valor":-0.3},{"tipo":"acrescentar_carga_barra","caso":"Q","barras":[{{purlins}}],"valor":-0.5},
             {"tipo":"gerar_combinacoes"}]
            """);
        return Save(s);
    });

    /// <summary>
    /// Tempo de cada pergunta, como o cliente faz em sequência no mesmo arquivo: a primeira leitura calcula; as seguintes
    /// usam o cálculo guardado. Os números (máquina de 4 núcleos da nuvem) estão em docs/assistente-baterias.md.
    /// </summary>
    [Fact]
    public void Perguntas_em_sequencia_reaproveitam_o_calculo()
    {
        // Cópia só deste teste: outro teste da classe pode já ter calculado o arquivo do galpão, e aí a primeira pergunta
        // também sairia do cálculo guardado.
        var path = Path.Combine(Path.GetDirectoryName(Shed.Value)!, Guid.NewGuid() + Path.GetExtension(Shed.Value));
        File.Copy(Shed.Value, path);
        var times = new List<(string What, double Ms)>();
        T Timed<T>(string what, Func<T> run)
        {
            var w = System.Diagnostics.Stopwatch.StartNew();
            var r = run();
            times.Add((what, w.Elapsed.TotalMilliseconds));
            return r;
        }

        var column = Timed("pilar mais crítico (calcula)", () => DesignTools.Checks(path, limite: 1, funcao: "pilar")).Barras.Single();
        var analysis = AssistantReports.Analyze(ReadTools.Open(path).Document);
        Timed("de onde veio o momento", () => DesignTools.ForceOrigin(column.No, path: path));
        Timed("todas as verificações", () => DesignTools.Checks(path, limite: 40));
        // Refeita a análise, o objeto seria outro. Tempo não serve de prova: com a máquina do CI cheia, a segunda passava da primeira.
        Assert.Same(analysis, AssistantReports.Analyze(ReadTools.Open(path).Document));
        // A verificação de todas as barras também fica guardada: a revisão e a barra pedida depois não refazem a conta.
        var doc = ReadTools.Open(path).Document;
        var all = AssistantReports.Design(AssistantReports.ModelOf(doc), new Reacao.Editor.Results.ResultDesignForces(analysis), null).Results;
        Assert.Same(all.Single(r => r.MemberId == column.No),
            AssistantReports.Design(AssistantReports.ModelOf(doc), new Reacao.Editor.Results.ResultDesignForces(analysis), [column.No]).Results.Single());
        Timed("vento de 40 m/s", () => ProposalTools.Analyze(ProposalTools.Read("[" + Wind.Replace("{v0}", "40") + "]"), path));
        foreach (var (what, ms) in times)
            TestContext.Current.TestOutputHelper?.WriteLine($"{what}: {ms:0} ms");
    }

    [Fact]
    public void Filtro_por_aproveitamento_pega_as_barras_da_verificacao()
    {
        var all = DesignTools.Checks(Shed.Value, limite: 1000).Barras;
        var expected = all.Where(b => b.Aproveitamento >= 0.5).Select(b => b.No).Order().ToList();
        Assert.NotEmpty(expected);
        var document = ReadTools.Open(Shed.Value).Document;
        var p = Reacao.Editor.Assistant.Proposal.Create(document, "teste", "as barras acima de 50 %",
            ProposalTools.Read("""[{"tipo":"alterar_barras","barras":{"aproveitamentoMin":0.5},"rotacao":0}]"""));
        Assert.Equal(expected, ((IEnumerable<int>)p.Operations[0].GetType().GetProperty("Barras")!.GetValue(p.Operations[0])!).Order());
        Assert.Contains(p.Changes[0], c => c.Depois.StartsWith($"{expected.Count} barra(s)", StringComparison.Ordinal));
    }

    [Fact]
    public void Pilar_mais_critico_vem_com_o_porque()
    {
        var all = DesignTools.Checks(Shed.Value, limite: 1000);
        var critical = Assert.Single(DesignTools.Checks(Shed.Value, limite: 1, funcao: "pilar").Barras);
        var document = ReadTools.Open(Shed.Value).Document;
        var columns = document.Members.Values.Where(m => Math.Abs(m.End.Z - m.Start.Z) > 0.9 * m.Length).Select(m => m.Id).ToHashSet();
        Assert.Contains(critical.No, columns);
        // o mesmo número da lista inteira (a aba de verificações): o pilar de maior aproveitamento
        Assert.Equal(all.Barras.Where(b => columns.Contains(b.No)).Max(b => b.Aproveitamento), critical.Aproveitamento);
        Assert.NotNull(critical.Governa);
        Assert.False(string.IsNullOrEmpty(critical.Governa!.Item), "item da norma");
        Assert.False(string.IsNullOrEmpty(critical.Governa.Combinacao), "combinação");
    }

    [Fact]
    public void Origem_do_momento_soma_as_parcelas_dos_casos()
    {
        var column = DesignTools.Checks(Shed.Value, limite: 1, funcao: "pilar").Barras.Single();
        var origin = DesignTools.ForceOrigin(column.No, path: Shed.Value);
        Assert.NotNull(origin.Governa);
        Assert.Equal(column.Governa!.Combinacao, origin.Combinacao);
        Assert.Equal(column.Governa.X, origin.X);
        // O galpão gerado sai com P-Delta ligado: as parcelas dos casos (1ª ordem) somam o total a menos de 1%.
        Assert.Contains("P-Delta", origin.Nota, StringComparison.Ordinal);
        Assert.Contains("é o total", origin.Nota, StringComparison.Ordinal);
        var scale = origin.Total.Max(Math.Abs);
        for (var i = 0; i < 6; i++)
            Assert.Equal(origin.Total[i], origin.SomaDasParcelas[i], 0.01 * scale);
        Assert.Contains(origin.Parcelas, p => p.Natureza == "Wind" || p.Natureza == "Permanent");

        Assert.Contains("não existe", Assert.ThrowsAny<Exception>(() => DesignTools.ForceOrigin(column.No, "ELU 999", 0, Shed.Value)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Vento_de_40_mostra_o_que_muda_nas_verificacoes()
    {
        var ops = ProposalTools.Read("[" + Wind.Replace("{v0}", "40") + "]");
        var a = ProposalTools.Analyze(ops, Shed.Value);
        var v = Assert.IsType<Reacao.Editor.Assistant.CheckChanges>(a.Verificacoes);
        Assert.NotEmpty(v.Barras);
        Assert.All(v.Barras, b => Assert.NotNull(b.Governa));
        // vento maior: a barra que mais mudou passa a trabalhar mais
        Assert.True(v.Barras[0].Antes is { } before && v.Barras[0].Depois > before + 1e-6, v.Barras[0].ToString());
        Assert.True(v.NaoAtendemDepois >= v.NaoAtendemAntes);
    }
}
