using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>Formato 36 (ADR 0260): abertura dominante do vento.</summary>
public class Format36Tests
{
    private static StructuralModel Model(WindDominantOpening? opening)
    {
        var m = new StructuralModel();
        m.SetLoadPanel(new LoadPanel(7, [new(0, 0, 0), new(6, 0, 0), new(6, 0, 4), new(0, 0, 4)]));
        m.Wind = new WindSettings { V0 = 30, DominantOpening = opening };
        return m;
    }

    [Fact]
    public void DominantOpeningRoundTrip()
    {
        var json = ModelFile.ToJson(Model(new WindDominantOpening(7, 3.5)));
        Assert.Contains("\"dominantOpening\"", json);
        var copy = ModelFile.FromJson(json, out var migration);
        Assert.Null(migration);
        Assert.Equal(new WindDominantOpening(7, 3.5), copy.Wind!.DominantOpening);
        Assert.Equal(json, ModelFile.ToJson(copy));

        // Sem abertura, o campo nem vai para o arquivo, e o formato 35 abre sem ela.
        var none = ModelFile.ToJson(Model(null));
        Assert.DoesNotContain("dominantOpening", none);
        var old = JsonNode.Parse(none)!.AsObject();
        old["format"] = 35;
        Assert.Null(ModelFile.FromJson(old.ToJsonString()).Wind!.DominantOpening);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void BadRatioIsRefused(double ratio)
    {
        var root = JsonNode.Parse(ModelFile.ToJson(Model(new WindDominantOpening(7, 1))))!.AsObject();
        root["wind"]!["dominantOpening"]!["ratio"] = ratio;
        var e = Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(root.ToJsonString()));
        Assert.Contains("abertura dominante", e.Message);
    }

    [Fact]
    public void MissingPanelStillOpens()
    {
        // Pano apagado depois: o arquivo abre e quem avisa é o gerador.
        var json = ModelFile.ToJson(Model(new WindDominantOpening(99, 2)));
        Assert.Equal(99, ModelFile.FromJson(json).Wind!.DominantOpening!.Panel);
    }
}
