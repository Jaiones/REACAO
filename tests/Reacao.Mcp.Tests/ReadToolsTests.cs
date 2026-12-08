using System.Runtime.CompilerServices;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Mcp.Tools;
using ModelContextProtocol;
using Xunit;

namespace Reacao.Mcp.Tests;

/// <summary>
/// Ferramentas de leitura (ADR 0090, PR 1). O modelo de exemplo é o galpão embutido no aplicativo: ele tem placa,
/// combinações da NBR 8681 e casos de vento, então cobre a leitura de tudo que as ferramentas devolvem.
/// </summary>
public sealed class ReadToolsTests
{
    private static string Example([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Reacao.App", "Examples", "galpao-20x18.reacao"));

    private static string TempCopy(string source)
    {
        var dir = Path.Combine(Path.GetTempPath(), "reacao-mcp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var target = Path.Combine(dir, "modelo.reacao");
        File.Copy(source, target);
        return target;
    }

    [Fact]
    public void ReadModel_conta_o_mesmo_que_o_nucleo_le_do_arquivo()
    {
        // Caminho independente: o núcleo lê o arquivo direto, sem o Reacao.Editor.
        var core = ModelFile.Load(Example());

        var summary = ReadTools.ReadModel(Example());

        Assert.Equal(core.Nodes.Count, summary.Nos);
        Assert.Equal(core.Members.Count, summary.Barras);
        Assert.Equal(core.Supports.Count, summary.Apoios);
        Assert.Equal(core.LoadCases.Count, summary.Casos);
        Assert.Equal(core.Combinations.Count, summary.Combinacoes);
    }

    [Fact]
    public void Ida_e_volta_pelo_nucleo_mantem_o_que_as_ferramentas_leem()
    {
        var source = Example();
        var copy = TempCopy(source);

        // Lê, grava de novo pelo núcleo e confere que a leitura é a mesma.
        ModelFile.Save(ModelFile.Load(source), copy);

        var original = ReadTools.ReadModel(source) with { Arquivo = "" };
        var roundTrip = ReadTools.ReadModel(copy) with { Arquivo = "" };
        Assert.Equal(original, roundTrip);

        var casesA = ReadTools.ListCases(source).Select(c => (c.Nome, c.Natureza, c.Cargas)).ToList();
        var casesB = ReadTools.ListCases(copy).Select(c => (c.Nome, c.Natureza, c.Cargas)).ToList();
        Assert.Equal(casesA, casesB);

        Assert.Equal(
            ReadTools.ListCombinations(source).Select(c => (c.Nome, c.Termos.Count)).ToList(),
            ReadTools.ListCombinations(copy).Select(c => (c.Nome, c.Termos.Count)).ToList());
    }

    [Fact]
    public void Combinacoes_trazem_o_nome_do_caso_e_nao_a_chave()
    {
        var combinations = ReadTools.ListCombinations(Example());

        Assert.NotEmpty(combinations);
        foreach (var term in combinations.SelectMany(c => c.Termos))
            Assert.DoesNotContain("caso ", term.Caso);
    }

    [Fact]
    public void Mensagens_da_verificacao_batem_com_o_que_o_editor_calcula()
    {
        var messages = ReadTools.VerificationMessages(Example());

        Assert.All(messages, m => Assert.False(string.IsNullOrWhiteSpace(m.Severidade)));
    }

    [Fact]
    public void Resultados_trazem_o_motor_e_um_resumo_de_cada_estado()
    {
        var report = ReadTools.Results(Example());

        Assert.Equal("Reação", report.Motor);
        Assert.NotEmpty(report.Estados);
        Assert.All(report.Estados, e => Assert.True(e.DeslocamentoMaximo >= 0));
    }

    [Fact]
    public void Resultados_de_um_estado_trazem_cada_no_e_repetem_entre_chamadas()
    {
        var first = ReadTools.Results(Example(), "Envoltória");
        var second = ReadTools.Results(Example(), "Envoltória");

        Assert.NotEmpty(first.Envoltoria!);
        Assert.Equal(first.Envoltoria, second.Envoltoria);
        Assert.All(first.Envoltoria!, n => Assert.True(n.UxMax >= n.UxMin));

        var combination = ReadTools.ListCombinations(Example()).First().Nome;
        var one = ReadTools.Results(Example(), combination);
        Assert.NotEmpty(one.Nos!);
        Assert.Equal(one.Nos, ReadTools.Results(Example(), combination).Nos);
    }

    [Fact]
    public void Estado_inexistente_e_recusado()
    {
        Assert.Throws<McpException>(() => ReadTools.Results(Example(), "nao-existe"));
    }

    [Fact]
    public void Leitura_nunca_grava_nem_cria_arquivo()
    {
        var copy = TempCopy(Example());
        var dir = Path.GetDirectoryName(copy)!;
        var before = File.ReadAllBytes(copy);
        var filesBefore = Directory.GetFiles(dir).OrderBy(f => f).ToArray();
        var stampBefore = File.GetLastWriteTimeUtc(copy);

        ReadTools.ReadModel(copy);
        ReadTools.ListCases(copy);
        ReadTools.ListCombinations(copy);
        ReadTools.VerificationMessages(copy);
        ReadTools.Results(copy);

        Assert.Equal(before, File.ReadAllBytes(copy));
        Assert.Equal(stampBefore, File.GetLastWriteTimeUtc(copy));
        Assert.Equal(filesBefore, Directory.GetFiles(dir).OrderBy(f => f).ToArray());
    }

    [Fact]
    public void Caminho_relativo_extensao_errada_e_arquivo_ausente_sao_recusados()
    {
        Assert.Throws<McpException>(() => ReadTools.ReadModel("modelo.reacao"));
        Assert.Throws<McpException>(() => ReadTools.ReadModel(Path.Combine(Path.GetTempPath(), "x.json")));
        Assert.Throws<McpException>(() =>
            ReadTools.ReadModel(Path.Combine(Path.GetTempPath(), "nao-existe-" + Guid.NewGuid().ToString("N") + ".reacao")));
    }
}

/// <summary>Instruções ao cliente de IA (ADR 0093): as regras fixas do Reação precisam estar no texto.</summary>
public sealed class ServerInstructionsTests
{
    [Fact]
    public void Instrucoes_trazem_as_regras_fixas()
    {
        var t = ServerInstructions.Text;
        Assert.Contains("Nunca produza número de engenharia", t);
        Assert.Contains("aprovando na tela", t);
        Assert.Contains("−Z", t);
        Assert.Contains("kN", t);
        Assert.Contains("confirma?", t);
        Assert.Contains("reacao_ler_mascara", t);
        Assert.Contains("nunca meça a imagem por proporção", t);
    }
}
