using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>
/// Formato 15 (ADR 0059): dados do vento pela NBR 6123, origem dos casos de vento gerados e uso dos pisos na redução da
/// NBR 6120. Ida e volta, chaves omitidas quando vazias, arquivo do 14 e recusa de valores inválidos.
/// </summary>
public class Format15Tests
{
    private static StructuralModel Model()
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 0, 0, 3);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), new Section("P", 0.01, 1e-5, 1e-5, 2e-5), new Material("aço", 200e6, 0.3, 77)));
        m.AddLoadCase(new LoadCase("Vento 90° Cpi +0,2") { WindOrigin = new WindCaseOrigin(90, 0.2) });
        m.AddLoadCase(new LoadCase("Sobrecarga"));
        m.Wind = new WindSettings { V0 = 30, Category = "IV", S3Group = 2, Cpi = [0.2, -0.3], Panels = [3, 4] };
        m.LoadReductionFloors = [new LoadReductionFloor(3, "escritorio", true), new LoadReductionFloor(6, "cobertura", false)];
        return m;
    }

    [Fact]
    public void RoundTrip()
    {
        var json = ModelFile.ToJson(Model());
        Assert.Contains($"\"format\": {ModelFile.FormatVersion}", json);
        Assert.Contains("\"windOrigin\"", json);
        Assert.Contains("\"loadReductionFloors\"", json);

        var copy = ModelFile.FromJson(json, out var migration);
        Assert.Null(migration);
        Assert.Equal(Model().Wind, copy.Wind);
        Assert.Equal(new WindCaseOrigin(90, 0.2), copy.LoadCases[0].WindOrigin);
        Assert.Null(copy.LoadCases[1].WindOrigin); // caso do usuário
        Assert.Equal(new[] { 6.0, 3.0 }, copy.LoadReductionFloors.Select(f => f.Elevation)); // gravados de cima para baixo
        Assert.Equal(json, ModelFile.ToJson(copy));

        var plain = ModelFile.ToJson(new StructuralModel());
        Assert.DoesNotContain("\"wind\"", plain);
        Assert.DoesNotContain("loadReductionFloors", plain);
    }

    [Fact]
    public void Format14FileAndBadValues()
    {
        var root = JsonNode.Parse(ModelFile.ToJson(new StructuralModel()))!.AsObject();
        root["format"] = 14;
        var old = ModelFile.FromJson(root.ToJsonString(), out var fromV14);
        Assert.Equal((14, ModelFile.FormatVersion), (fromV14!.FromVersion, fromV14.ToVersion));
        Assert.Null(old.Wind);
        Assert.Empty(old.LoadReductionFloors);

        var json = ModelFile.ToJson(Model());
        Assert.Contains("V0", Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(json.Replace("\"v0\": 30", "\"v0\": 0"))).Message);
        Assert.Contains("categoria", Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(json.Replace("\"category\": \"IV\"", "\"category\": \"VI\""))).Message);
        Assert.Contains("duas vezes", Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(json.Replace("\"elevation\": 3", "\"elevation\": 6"))).Message);
    }
}
