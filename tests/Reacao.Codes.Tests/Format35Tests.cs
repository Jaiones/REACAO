using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>Formato 35 (ADR 0259): cabos de pós-tração da laje.</summary>
public class Format35Tests
{
    private static readonly Material Concrete = new("C35", 32e6, 0.2, 25);
    private static readonly Vector3[] Floor = [new(0, 0, 3), new(8, 0, 3), new(8, 6, 3), new(0, 6, 3)];

    private static readonly SlabTendon Cable = new("C1", [new(0, 3, 3), new(4, 3, 3), new(8, 3, 3)], [0, -0.06, 0], 150, "Protensão")
    {
        Friction = 0.05, Wobble = 0.01, AnchorSlip = 0.006, ElasticShortening = 0.02, LongTermLosses = 0.12, BothEnds = true,
        Area = 2 * 1.01e-4, Strands = 2, Fptk = 1.9e6, Fpyk = 1.71e6, Bonded = false, Prestressing = PrestressLevel.Limited,
        TransferAge = 7, Cover = 0.025,
    };

    private static StructuralModel Model(params SlabTendon[] tendons)
    {
        var m = new StructuralModel();
        m.AddLoadCase(new LoadCase("Protensão"));
        m.SetPlate(new Plate(1, Floor, 0.18, Concrete, 0.5) { Tendons = tendons });
        return m;
    }

    [Fact]
    public void TendonRoundTrip()
    {
        var json = ModelFile.ToJson(Model(Cable));
        var copy = ModelFile.FromJson(json, out var migration);
        Assert.Null(migration);
        Assert.Equal(json, ModelFile.ToJson(copy));
        var t = copy.FindPlate(1)!.Tendons!.Single();
        Assert.Equal(Cable with { Path = t.Path, Eccentricities = t.Eccentricities }, t);
        Assert.Equal(Cable.Path, t.Path);
        Assert.Equal(Cable.Eccentricities, t.Eccentricities);
        Assert.Equal(195e6, t.Ep);
    }

    [Fact]
    public void Format34OpensWithoutTendons()
    {
        var root = JsonNode.Parse(ModelFile.ToJson(Model()))!.AsObject();
        root["format"] = 34;
        Assert.Null(ModelFile.FromJson(root.ToJsonString()).FindPlate(1)!.Tendons);
        Assert.DoesNotContain("tendons", ModelFile.ToJson(Model()));
    }

    [Fact]
    public void BadTendonsAreRefused()
    {
        var json = ModelFile.ToJson(Model(Cable));
        Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(json.Replace("\"jackingForce\": 150", "\"jackingForce\": 0")));
        Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(json.Replace("\"longTermLosses\": 0.12", "\"longTermLosses\": 1")));
        Assert.Throws<ArgumentException>(() => Model(Cable with { Eccentricities = [0, 0] }));
        Assert.Throws<ArgumentException>(() => Model(Cable with { Path = [new(0, 3, 3), new(9, 3, 3)], Eccentricities = [0, 0] }));
        Assert.Throws<ArgumentException>(() => Model(Cable with { Path = [new(0, 3, 3), new(4, 3, 3.5)], Eccentricities = [0, 0] }));
        var wall = new Plate(2, [new(0, 0, 0), new(4, 0, 0), new(4, 0, 3), new(0, 0, 3)], 0.2, Concrete, 0.5)
            { Kind = PlateKind.Wall, Tendons = [Cable] };
        Assert.Contains(wall.Validate(), e => e.Contains("só vale na laje"));
    }
}
