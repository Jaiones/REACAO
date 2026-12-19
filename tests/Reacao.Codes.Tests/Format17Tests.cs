using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>
/// Formato 17 (ADR 0241): parede como placa de papel próprio e cor livre por caso de carga. Ida e volta, migração do
/// 16 (placa vertical vira parede) e recusas.
/// </summary>
public class Format17Tests
{
    private static readonly Material Concrete = new("C30", 30e6, 0.2, 25);

    private static readonly Vector3[] Floor = [new(0, 0, 3), new(4, 0, 3), new(4, 5, 3), new(0, 5, 3)];
    private static readonly Vector3[] Facade = [new(0, 0, 0), new(4, 0, 0), new(4, 0, 3), new(0, 0, 3)];

    private static StructuralModel Model()
    {
        var m = new StructuralModel();
        m.SetPlate(new Plate(1, Floor, 0.12, Concrete, 0.5));
        m.SetPlate(new Plate(2, Facade, 0.15, Concrete, 0.5)
        {
            Kind = PlateKind.Wall,
            Openings = [[new(1, 0, 0.5), new(2, 0, 0.5), new(2, 0, 2.5), new(1, 0, 2.5)]],
        });
        m.AddLoadCase(new LoadCase("Vento") { Color = "#1E90FF" });
        m.AddLoadCase(new LoadCase("Sobrecarga"));
        return m;
    }

    [Fact]
    public void RoundTripKeepsWallAndColor()
    {
        var json = ModelFile.ToJson(Model());
        Assert.Contains("\"kind\": \"Wall\"", json);
        Assert.DoesNotContain("\"Slab\"", json); // laje é o padrão, omitido

        var copy = ModelFile.FromJson(json, out var migration);
        Assert.Null(migration);
        Assert.Equal(json, ModelFile.ToJson(copy));
        Assert.Equal((PlateKind.Slab, PlateKind.Wall), (copy.FindPlate(1)!.Kind, copy.FindPlate(2)!.Kind));
        Assert.Equal(["#1E90FF", null], copy.LoadCases.Select(c => c.Color));
    }

    [Fact]
    public void Format16VerticalPlateBecomesWall()
    {
        var root = JsonNode.Parse(ModelFile.ToJson(Model()))!.AsObject();
        root["format"] = 16;
        foreach (var p in root["plates"]!.AsArray())
        {
            p!.AsObject().Remove("kind");
        }

        var old = ModelFile.FromJson(root.ToJsonString(), out var migration);
        Assert.Equal((16, ModelFile.FormatVersion), (migration!.FromVersion, migration.ToVersion));
        Assert.Contains(migration.Notes, n => n.StartsWith("1 placa(s) em plano vertical"));
        Assert.Equal((PlateKind.Slab, PlateKind.Wall), (old.FindPlate(1)!.Kind, old.FindPlate(2)!.Kind));
    }

    [Fact]
    public void RefusesHorizontalWallAndBadColor()
    {
        Assert.Contains("plano vertical", Assert.Single(new Plate(3, Floor, 0.2, Concrete, 0.5) { Kind = PlateKind.Wall }.Validate()));

        var json = ModelFile.ToJson(Model());
        Assert.Contains("#RRGGBB", Assert.ThrowsAny<Exception>(() => ModelFile.FromJson(json.Replace("#1E90FF", "azul"))).Message);
        Assert.Contains("plano vertical", Assert.ThrowsAny<Exception>(() => ModelFile.FromJson(json.Replace("\"thickness\": 0.12", "\"thickness\": 0.12, \"kind\": \"Wall\""))).Message);
    }
}
