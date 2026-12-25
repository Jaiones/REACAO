using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Reacao.Core.IO;

namespace Reacao.Codes.Tests;

/// <summary>
/// Leitura do arquivo diante de texto estragado: arquivo truncado, caracteres trocados, formato mais novo e cada formato
/// antigo. Toda recusa tem de vir como <see cref="InvalidDataException"/>, que a tela mostra ao usuário sem perder o
/// projeto aberto.
/// </summary>
public class FileRobustnessTests
{
    private static string Example(string name, [CallerFilePath] string here = "") =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Reacao.App", "Examples", name)));

    private static void RefusedClearly(string json, string what)
    {
        try
        {
            ModelFile.FromJson(json);
        }
        catch (InvalidDataException e)
        {
            Assert.False(string.IsNullOrWhiteSpace(e.Message), what);
        }
        catch (Exception e)
        {
            Assert.Fail($"{what}: {e.GetType().Name} em vez de InvalidDataException: {e.Message}");
        }
    }

    [Theory]
    [InlineData("galpao-20x18.reacao")]
    [InlineData("galpao-mezanino.reacao")]
    public void TruncatedFileIsRefusedWithAMessage(string name)
    {
        var json = Example(name);
        for (var cut = 0; cut < json.Length - 1; cut += Math.Max(1, json.Length / 400))
            RefusedClearly(json[..cut], $"cortado em {cut}");
    }

    [Theory]
    [InlineData("galpao-20x18.reacao")]
    [InlineData("galpao-mezanino.reacao")]
    public void DamagedValuesNeverCrash(string name)
    {
        var json = Example(name);
        var random = new Random(31);
        string[] junk = ["null", "-1", "0", "1e400", "\"x\"", "[]", "{}", "true", "999999"];
        var numbers = System.Text.RegularExpressions.Regex.Matches(json, @"(?<=: )(-?\d[\d.eE+-]*|""[^""]*""|true|false|null)").ToList();
        for (var i = 0; i < 600; i++)
        {
            var m = numbers[random.Next(numbers.Count)];
            var bad = json[..m.Index] + junk[random.Next(junk.Length)] + json[(m.Index + m.Length)..];
            RefusedClearly(bad, $"valor trocado em {m.Index}");
        }
    }

    [Fact]
    public void NewerFormatSaysSo()
    {
        var root = JsonNode.Parse(Example("galpao-20x18.reacao"))!.AsObject();
        root["format"] = ModelFile.FormatVersion + 1;
        var e = Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(root.ToJsonString()));
        Assert.Contains("versão mais nova", e.Message);
        Assert.Contains($"formato {ModelFile.FormatVersion + 1}", e.Message);
    }

    [Fact]
    public void EveryOlderFormatOpensOrIsRefusedClearly()
    {
        foreach (var name in new[] { "galpao-20x18.reacao", "galpao-mezanino.reacao" })
        {
            var root = JsonNode.Parse(Example(name))!.AsObject();
            for (var format = 1; format <= ModelFile.FormatVersion; format++)
            {
                root["format"] = format;
                RefusedClearly(root.ToJsonString(), $"{name} como formato {format}");
            }
        }
    }

    [Fact]
    public void OlderExampleMigratesAndReopensUnchanged()
    {
        // O exemplo usa só campos do formato 21, em que nasceu.
        var root = JsonNode.Parse(Example("galpao-mezanino.reacao"))!.AsObject();
        root["format"] = 21;
        var model = ModelFile.FromJson(root.ToJsonString(), out var migration);
        Assert.NotNull(migration);
        var json = ModelFile.ToJson(model);
        var again = ModelFile.FromJson(json, out var none);
        Assert.Null(none);
        Assert.Equal(json, ModelFile.ToJson(again));
    }

    [Fact]
    public void ReadingErrorsAreExplainedInPortuguese()
    {
        var json = Example("galpao-20x18.reacao");
        Assert.Equal("O arquivo está vazio.", Assert.Throws<InvalidDataException>(() => ModelFile.FromJson("  ")).Message);

        var cut = Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(json[..(json.Length / 2)])).Message;
        Assert.Contains("incompleto", cut);
        Assert.Contains("linha", cut);

        var root = JsonNode.Parse(json)!.AsObject();
        root["members"]![3]!["start"] = "x";
        var wrong = Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(root.ToJsonString())).Message;
        Assert.Contains("valor inválido", wrong);
        Assert.Contains("barras, item 4", wrong);

        root = JsonNode.Parse(json)!.AsObject();
        root["sections"] = null;
        Assert.Contains("seções", Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(root.ToJsonString())).Message);

        // Nenhuma recusa repete a mensagem em inglês do leitor de JSON ou do .NET.
        foreach (var bad in new[] { json[..(json.Length / 3)], json.Replace("\"x\":", "\"x\":tru"), root.ToJsonString() })
        {
            var message = Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(bad)).Message;
            Assert.DoesNotContain("Expected", message);
            Assert.DoesNotContain("Path:", message);
        }
    }
}
