using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>
/// Formato 65 (ADR 0122): faixas da carga do pano (zonas das Tabelas 6 e 7 da NBR 6123:2023). O valor do pano continua a média;
/// as faixas dão a distribuição ao longo do eixo e escalam com o valor (a combinação multiplica só <c>Value</c>).
/// </summary>
public class Format65Tests
{
    private static StructuralModel Model(PanelLoad load)
    {
        var m = new StructuralModel();
        m.SetLoadPanel(new LoadPanel(1, [new(0, 0, 0), new(10, 0, 0), new(10, 5, 0), new(0, 5, 0)]));
        var c = new LoadCase("V1") { Nature = LoadNature.Wind };
        c.Add(load);
        m.AddLoadCase(c);
        return m;
    }

    private static PanelLoad Banded() => new(1, -0.7)
    {
        // 2 m a −1,0 e 8 m a −0,625: média (2·1,0 + 8·0,625)/10 = 0,7.
        Bands = new PanelLoadBands(new Vector3(1, 0, 0), [new PanelLoadBand(0, -1.0), new PanelLoadBand(2, -0.625)], -0.7),
    };

    [Fact]
    public void Bands_round_trip_and_scale_with_the_value()
    {
        var json = ModelFile.ToJson(Model(Banded()));
        Assert.Contains("\"bands\"", json);
        var back = ModelFile.FromJson(json).LoadCases[0].PanelLoads.Single();
        Assert.Equal(Banded(), back);
        Assert.Equal(json, ModelFile.ToJson(ModelFile.FromJson(json)));
        Assert.Equal(-1.0, back.At(1), 12);
        Assert.Equal(-0.625, back.At(5), 12);
        var scaled = back with { Value = 1.4 * back.Value };
        Assert.Equal(-1.4, scaled.At(1), 12);
    }

    [Fact]
    public void Uniform_load_writes_no_bands()
    {
        var json = ModelFile.ToJson(Model(new PanelLoad(1, -0.7)));
        Assert.DoesNotContain("bands", json);
        Assert.Equal(-0.7, (ModelFile.FromJson(json).LoadCases[0].PanelLoads.Single()).At(3), 12);
    }

    [Theory]
    [InlineData("[1, 1, 0]")]
    [InlineData("steps")]
    public void Bad_bands_are_refused(string axis)
    {
        var compact = System.Text.Json.Nodes.JsonNode.Parse(ModelFile.ToJson(Model(Banded())))!;
        var bands = compact["loadCases"]![0]!["panelLoads"]![0]!["bands"]!;
        if (axis.Contains("steps")) bands["steps"] = new System.Text.Json.Nodes.JsonArray();
        else bands["axis"] = System.Text.Json.Nodes.JsonNode.Parse(axis);
        Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(compact.ToJsonString()));
    }
}
