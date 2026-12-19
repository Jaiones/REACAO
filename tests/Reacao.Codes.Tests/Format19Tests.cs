using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>
/// Formato 19 (ADR 0243, plano da ADR 0132): tipo de laje e regiões dentro da laje. Ida e volta, arquivo do 18 (laje
/// maciça) e recusas.
/// </summary>
public class Format19Tests
{
    private static readonly Material Concrete = new("C30", 30e6, 0.2, 25);
    private static readonly Vector3[] Floor = [new(0, 0, 3), new(8, 0, 3), new(8, 6, 3), new(0, 6, 3)];
    private static readonly Vector3[] Corner = [new(0, 0, 3), new(1, 0, 3), new(1, 1, 3), new(0, 1, 3)];

    private static StructuralModel Model()
    {
        var m = new StructuralModel();
        m.SetPlate(new Plate(1, Floor, 0.3, Concrete, 0.5)
        {
            System = new SlabSystem(SlabType.Ribbed) { TwoWay = true, RibSpacing = 0.6, RibWidth = 0.12, TotalHeight = 0.3, Topping = 0.05, Filler = "EPS 60x60" },
            Regions =
            [
                new SlabRegion(SlabRegionKind.Drop, Corner) { Thickness = 0.4 },
                new SlabRegion(SlabRegionKind.Recess, [new(4, 4, 3), new(6, 4, 3), new(6, 6, 3), new(4, 6, 3)]) { Offset = -0.05 },
            ],
        });
        m.SetPlate(new Plate(2, [.. Floor.Select(p => p with { Z = 6 })], 0.12, Concrete, 0.5)
        {
            System = new SlabSystem(SlabType.SteelDeck)
            {
                Direction = new(1, 0, 0), Topping = 0.08, Product = "MF-75 0,80", Composite = true,
                InertiaPerMeter = 1.2e-5, SelfWeight = 2.1, StripWidth = 0.4, // formato 21
            },
        });
        m.SetPlate(new Plate(3, [.. Floor.Select(p => p with { Z = 9 })], 0.12, Concrete, 0.5));
        return m;
    }

    [Fact]
    public void RoundTripKeepsSystemAndRegions()
    {
        var json = ModelFile.ToJson(Model());
        Assert.Contains("\"type\": \"Ribbed\"", json);
        Assert.Contains("\"kind\": \"Recess\"", json);

        var copy = ModelFile.FromJson(json, out var migration);
        Assert.Null(migration);
        Assert.Equal(json, ModelFile.ToJson(copy));
        Assert.Equal(Model().FindPlate(2)!.System, copy.FindPlate(2)!.System);
        Assert.Equal((0.6, true, "EPS 60x60"), (copy.FindPlate(1)!.System!.RibSpacing, copy.FindPlate(1)!.System!.TwoWay, copy.FindPlate(1)!.System!.Filler));
        Assert.Equal([0.4, null], copy.FindPlate(1)!.Regions!.Select(r => r.Thickness));
        Assert.Null(copy.FindPlate(3)!.System); // sem tipo = maciça
    }

    [Fact]
    public void Format18PlateOpensSolid()
    {
        var m = new StructuralModel();
        m.SetPlate(new Plate(1, Floor, 0.12, Concrete, 0.5));
        var root = JsonNode.Parse(ModelFile.ToJson(m))!.AsObject();
        root["format"] = 18;
        var old = ModelFile.FromJson(root.ToJsonString(), out var migration);
        Assert.Equal((18, ModelFile.FormatVersion), (migration!.FromVersion, migration.ToVersion));
        Assert.Null(old.FindPlate(1)!.System);
        Assert.Null(old.FindPlate(1)!.Regions);
    }

    [Theory]
    [InlineData("\"ribWidth\": 0.12", "\"ribWidth\": 0.7", "mais estreita")]
    [InlineData("\"thickness\": 0.4", "\"thickness\": 0", "espessura maior que zero")]
    [InlineData("\"offset\": -0.05", "\"offset\": 0", "deslocamento do rebaixo")]
    [InlineData("\"product\": \"MF-75 0,80\",", "", "falta o nome")]
    [InlineData("\"selfWeight\": 2.1", "\"selfWeight\": -2.1", "o peso maior que zero")]
    public void BadValuesAreRefused(string from, string to, string message)
    {
        var json = ModelFile.ToJson(Model());
        Assert.Contains(from, json);
        Assert.Contains(message, Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(json.Replace(from, to))).Message);
    }

    [Fact]
    public void DirectionAndPlaneAreChecked()
    {
        Assert.Contains("direção principal", Assert.Single(new Plate(1, Floor, 0.12, Concrete, 0.5) { System = new SlabSystem(SlabType.HollowCore) { Product = "LA20" } }.Validate()));
        Assert.Contains("plano da laje", Assert.Single(new Plate(1, Floor, 0.12, Concrete, 0.5)
        {
            System = new SlabSystem(SlabType.HollowCore) { Product = "LA20", Direction = new(0, 0, 1) },
        }.Validate()));
        Assert.Contains("só valem na laje", Assert.Single(new Plate(1, [new(0, 0, 0), new(4, 0, 0), new(4, 0, 3), new(0, 0, 3)], 0.15, Concrete, 0.5)
        {
            Kind = PlateKind.Wall, System = new SlabSystem(SlabType.Solid),
        }.Validate()));
    }
}
