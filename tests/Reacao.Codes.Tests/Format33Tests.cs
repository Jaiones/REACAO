using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>Formato 33 (ADR 0257): fator da rigidez à flexão da placa (NBR 6118 15.7.3), atrito e excentricidade do vento.</summary>
public class Format33Tests
{
    private static readonly Material Concrete = new("C30", 30e6, 0.2, 25);
    private static readonly Vector3[] Floor = [new(0, 0, 3), new(4, 0, 3), new(4, 5, 3), new(0, 5, 3)];

    private static StructuralModel Model(double factor, WindSettings wind)
    {
        var m = new StructuralModel();
        m.SetPlate(new Plate(1, Floor, 0.12, Concrete, 0.5) { StiffnessFactor = factor });
        m.Wind = wind;
        return m;
    }

    [Fact]
    public void FieldsRoundTrip()
    {
        var json = ModelFile.ToJson(Model(0.3, new WindSettings { V0 = 30, Friction = 0.01, Eccentric = true }));
        var copy = ModelFile.FromJson(json, out var migration);
        Assert.Null(migration);
        Assert.Equal(json, ModelFile.ToJson(copy));
        Assert.Equal(0.3, copy.Plates.Single().StiffnessFactor);
        Assert.Equal((0.01, true), (copy.Wind!.Friction, copy.Wind.Eccentric));
    }

    [Fact]
    public void DefaultsAreOmittedAndFormat32StillOpens()
    {
        var root = JsonNode.Parse(ModelFile.ToJson(Model(1, new WindSettings { V0 = 30 })))!.AsObject();
        var text = root.ToJsonString();
        Assert.DoesNotContain("stiffnessFactor", text);
        Assert.DoesNotContain("friction", text);
        Assert.DoesNotContain("eccentric", text);
        root["format"] = 32;
        var old = ModelFile.FromJson(root.ToJsonString());
        Assert.Equal((1.0, (double?)null, false), (old.Plates.Single().StiffnessFactor, old.Wind!.Friction, old.Wind.Eccentric));
    }

    [Fact]
    public void BadValuesAreRefused()
    {
        var json = ModelFile.ToJson(Model(0.3, new WindSettings { V0 = 30, Friction = 0.02 }));
        Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(json.Replace("\"stiffnessFactor\": 0.3", "\"stiffnessFactor\": 1.5")));
        Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(json.Replace("\"friction\": 0.02", "\"friction\": -0.1")));
        Assert.NotEmpty(new Plate(1, Floor, 0.12, Concrete, 0.5) { StiffnessFactor = 0 }.Validate());
        Assert.NotEqual(new WindSettings { V0 = 30 }, new WindSettings { V0 = 30, Eccentric = true });
    }
}
