using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>Formato 34 (ADR 0258): armaduras adotadas das lajes.</summary>
public class Format34Tests
{
    private static readonly Material Concrete = new("C30", 30e6, 0.2, 25);
    private static readonly Vector3[] Floor = [new(0, 0, 3), new(4, 0, 3), new(4, 5, 3), new(0, 5, 3)];

    private static StructuralModel Model(SlabReinforcement bars)
    {
        var m = new StructuralModel();
        m.SetPlate(new Plate(1, Floor, 0.12, Concrete, 0.5));
        m.SlabReinforcements = [bars];
        return m;
    }

    private static readonly SlabReinforcement Mesh = new(1) { BottomX = new(0.008, 0.15), BottomY = new(0.008, 0.2), TopX = new(0.01, 0.125) };

    [Fact]
    public void SlabBarsRoundTrip()
    {
        var json = ModelFile.ToJson(Model(Mesh));
        var copy = ModelFile.FromJson(json, out var migration);
        Assert.Null(migration);
        Assert.Equal(json, ModelFile.ToJson(copy));
        Assert.Equal(Mesh, copy.SlabReinforcements.Single());
        Assert.Null(copy.SlabReinforcements.Single().TopY);
    }

    [Fact]
    public void Format33OpensAndMissingPlateIsDroppedOnSave()
    {
        var root = JsonNode.Parse(ModelFile.ToJson(new StructuralModel()))!.AsObject();
        root["format"] = 33;
        Assert.Empty(ModelFile.FromJson(root.ToJsonString()).SlabReinforcements);

        var m = Model(Mesh);
        m.SlabReinforcements = [Mesh, new SlabReinforcement(9) { TopY = new(0.01, 0.1) }];
        Assert.Single(ModelFile.FromJson(ModelFile.ToJson(m)).SlabReinforcements);
    }

    [Fact]
    public void BadValuesAreRefused()
    {
        var json = ModelFile.ToJson(Model(Mesh));
        Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(json.Replace("\"plate\": 1", "\"plate\": 7")));
        Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(json.Replace("\"spacing\": 0.15", "\"spacing\": 0")));
        Assert.NotEmpty(new SlabReinforcement(1) { TopY = new(-0.01, 0.1) }.Validate());
    }
}
