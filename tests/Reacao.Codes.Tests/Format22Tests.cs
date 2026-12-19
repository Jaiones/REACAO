using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>
/// Formato 22 (ADR 0246): resultados do túnel virtual dentro do arquivo, sem pasta do caso. Ida e volta, listas planas
/// numa linha só, arquivo do 21 e recusas.
/// </summary>
public class Format22Tests
{
    private static StructuralModel Model()
    {
        var m = new StructuralModel();
        m.WindTunnel =
        [
            new WindTunnelDirection(90, "v2406", 32.5, new WindTunnelMesh(0.8, 120, 60, 30, 3), [new(1, 0.72, 0.03), new(2, -0.41, 0.08)])
            {
                Stable = false,
                Messages = ["Pano 2: Cp ainda variando."],
                Horizontal = new WindTunnelPlane([new(0, 0, 5), new(1, 0, 5)], [new(30.1, 0.2, 0), new(-1.5, 2.25, 0.125)]),
                Vertical = new WindTunnelPlane([new(0, 0, 1)], [new(12, 0, 0)]),
                Building = new WindTunnelSurface([new(0.5, -1, 2), new(0.5, 1, 2)], [0.8, -0.35]),
            },
            new WindTunnelDirection(0, "v2406", 32.5, new WindTunnelMesh(0.8, 120, 60, 30, 3), [new(1, -0.6, 0.02)]),
        ];
        return m;
    }

    [Fact]
    public void RoundTripKeepsFieldsOnOneLine()
    {
        var json = ModelFile.ToJson(Model());
        Assert.Contains("\"velocities\": [30.1,0.2,0,-1.5,2.25,0.125]", json);
        Assert.Contains("\"cp\": [0.8,-0.35]", json);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(json, "\"stable\"")); // só o falso

        var copy = ModelFile.FromJson(json, out var migration);
        Assert.Null(migration);
        Assert.Equal(json, ModelFile.ToJson(copy));
        var d = copy.WindTunnel[0];
        Assert.Equal((90.0, "v2406", 32.5, false), (d.Direction, d.Version, d.ReferenceSpeed, d.Stable));
        Assert.Equal(new Vector3(-1.5, 2.25, 0.125), d.Horizontal!.Velocities[1]);
        Assert.Equal(new WindTunnelPanel(2, -0.41, 0.08), d.Panels[1]);
        Assert.Null(copy.WindTunnel[1].Building);
    }

    [Fact]
    public void Format21OpensAndBadValuesAreRefused()
    {
        var root = JsonNode.Parse(ModelFile.ToJson(new StructuralModel()))!.AsObject();
        root["format"] = 21;
        Assert.Empty(ModelFile.FromJson(root.ToJsonString()).WindTunnel);

        var json = ModelFile.ToJson(Model());
        Assert.Contains("múltipla de 3", Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(json.Replace("[0,0,1]", "[0,0]"))).Message);
        Assert.Contains("número diferente", Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(json.Replace("[0.8,-0.35]", "[0.8]"))).Message);
        Assert.Contains("repetida", Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(json.Replace("\"direction\": 0,", "\"direction\": 90,"))).Message);
        Assert.Contains("Vk(h)", Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(json.Replace("\"referenceSpeed\": 32.5", "\"referenceSpeed\": 0"))).Message);
    }
}
