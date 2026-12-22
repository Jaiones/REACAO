using System.Diagnostics;
using System.Text.Json;
using Reacao.Core.IO;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Session;
using Reacao.Mcp.Tools;
using Xunit;

namespace Reacao.Mcp.Tests;

/// <summary>
/// Assistente de ponta a ponta: do modelo vazio até as verificações, só com as operações de reacao_propor (no JSON que
/// o cliente MCP manda) aprovadas como na tela, e as ferramentas de leitura sobre o arquivo salvo.
/// </summary>
public sealed class EndToEndTests
{
    private static void Approve(DocumentSession s, string json)
    {
        var ops = JsonSerializer.Deserialize<ProposalOperation[]>(json, ProposalTools.JsonOptions)!;
        var p = Proposal.Create(s.Document, "e2e", "", ops);
        Assert.True(p.Apply(s.History, [.. Enumerable.Range(0, ops.Length)]), json);
    }

    private static string Save(DocumentSession s)
    {
        var path = Path.Combine(Path.GetTempPath(), $"e2e-{Guid.NewGuid():N}.reacao");
        File.WriteAllText(path, ModelFile.ToJson(ModelBridge.ToModel(s.Document)));
        return path;
    }

    private static T Timed<T>(string what, Func<T> run)
    {
        var w = Stopwatch.StartNew();
        var r = run();
        var size = JsonSerializer.Serialize(r).Length;
        TestContext.Current.TestOutputHelper?.WriteLine($"{what}: {w.ElapsedMilliseconds} ms, {size / 1024.0:0.0} kB");
        return r;
    }

    [Fact]
    public void Galpao_do_zero_ate_as_verificacoes()
    {
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"gerar_galpao","vao":20,"modulos":[6,6,6],"alturaPilar":6,"alturaCumeeira":8,"tercas":3,
              "secaoPilar":"W 360 x 32,9","secaoViga":"W 360 x 32,9","secaoTerca":"U 152 x 12,2","secaoContraventamento":"L 50,80 x 4,76",
              "material":"MR250","apoio":"rotula"}]
            """);
        var purlins = s.Document.Members.Values.Where(m => m.Section.Name.StartsWith("U ", StringComparison.Ordinal)).Select(m => m.Id).ToList();
        Assert.NotEmpty(purlins);
        Approve(s, $$"""
            [{"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"},
             {"tipo":"acrescentar_carga_barra","caso":"G","barras":[{{string.Join(",", purlins)}}],"valor":-0.3},
             {"tipo":"acrescentar_carga_barra","caso":"Q","barras":[{{string.Join(",", purlins)}}],"valor":-0.5},
             {"tipo":"gerar_combinacoes"}]
            """);
        var path = Save(s);
        try
        {
            var combos = Timed("combinações", () => ReadTools.ListCombinations(path));
            Assert.Contains(combos, c => c.Nome.StartsWith("ELU", StringComparison.Ordinal));
            var checks = Timed("verificações", () => DesignTools.Checks(path));
            Assert.Null(checks.Aviso);
            Assert.Equal(s.Document.Members.Count, checks.Resumo!.Barras);
            checks = DesignTools.Checks(path, limite: 1000);
            foreach (var g in checks.Barras.Where(b => b.Aproveitamento is null).GroupBy(b => (b.Secao, string.Join(" | ", b.Notas))))
                TestContext.Current.TestOutputHelper?.WriteLine($"sem verificação: {g.Count()}× {g.Key.Secao}: [{g.Key.Item2}] ({g.First().Situacao}, {g.First().Norma}, gov {g.First().Governa?.Titulo})");
            TestContext.Current.TestOutputHelper?.WriteLine("maior: " + string.Join("; ", checks.Barras.Take(3).Select(b => $"{b.No} {b.Secao} {b.Aproveitamento:0.00} {b.Governa?.Titulo}")));
            // Contraventamento só de tração fica desligado com a carga de gravidade: sem esforço, sem verificação, e a nota diz por quê.
            Assert.All(checks.Barras, b => Assert.True(b.Aproveitamento is not null || b.Notas.Count > 0, $"barra {b.No} sem nota"));
            Timed("estabilidade", () => StabilityTools.Stability(path));
            Timed("quantitativos", () => QuantityTools.Quantities(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(2, 2, 3)]
    [InlineData(6, 6, 10)] // modelo grande: tempo e tamanho das respostas
    public void Predio_do_zero_ate_as_verificacoes(int baysX, int baysY, int floors)
    {
        var s = new DocumentSession();
        string List(int n, double v) => string.Join(",", Enumerable.Repeat(v, n));
        Approve(s, $$"""
            [{"tipo":"gerar_portico_espacial","vaosX":[{{List(baysX, 5)}}],"vaosY":[{{List(baysY, 4)}}],"alturas":[{{List(floors, 3)}}],
              "secaoPilar":"W 310 x 97,0","secaoViga":"W 310 x 32,7","material":"MR250","apoio":"engaste"}]
            """);
        var beams = s.Document.Members.Values.Where(m => m.Start.Z == m.End.Z).Select(m => m.Id).ToList();
        Approve(s, $$"""
            [{"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"},
             {"tipo":"acrescentar_carga_barra","caso":"G","barras":[{{string.Join(",", beams)}}],"valor":-12},
             {"tipo":"acrescentar_carga_barra","caso":"Q","barras":[{{string.Join(",", beams)}}],"valor":-6},
             {"tipo":"definir_imperfeicao","direcao":"+X","razao":333},
             {"tipo":"gerar_combinacoes"}]
            """);
        var path = Save(s);
        try
        {
            TestContext.Current.TestOutputHelper?.WriteLine($"{s.Document.Members.Count} barras, {s.Document.Combinations.Count} combinações");
            var checks = Timed("verificações", () => DesignTools.Checks(path));
            Assert.Null(checks.Aviso);
            Assert.Equal(s.Document.Members.Count, checks.Resumo!.Barras);
            Assert.Equal(Math.Min(40, s.Document.Members.Count), checks.Barras.Count);
            Assert.True(JsonSerializer.Serialize(checks).Length < 64 * 1024);
            Assert.All(DesignTools.Checks(path, limite: 10000).Barras, b => Assert.True(b.Aproveitamento is not null || b.Notas.Count > 0, $"barra {b.No} sem nota"));
            TestContext.Current.TestOutputHelper?.WriteLine("maior: " + string.Join("; ", checks.Barras.Take(2).Select(b => $"{b.No} {b.Secao} {b.Aproveitamento:0.00} {b.Governa?.Titulo}")));
            Timed("uma barra", () => DesignTools.Checks(path, checks.Barras[0].No));
            Timed("resultados", () => ReadTools.Results(path));
            Timed("estabilidade", () => StabilityTools.Stability(path));
            Timed("quantitativos", () => QuantityTools.Quantities(path));
            Timed("modelo", () => ReadTools.ReadModel(path));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
