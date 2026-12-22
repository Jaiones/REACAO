using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>Formato 41 (ADR 0265): edificações vizinhas.</summary>
public class Format41Tests
{
    private static StructuralModel Model(params NeighborBuilding[] neighbors)
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.NeighborBuildings = neighbors;
        return m;
    }

    private static NeighborBuilding Block(double z = 0, double height = 12) =>
        new([new(20, 0, z), new(30, 0, z), new(30, 8, z), new(20, 8, z)], height);

    [Fact]
    public void NeighborsRoundTrip()
    {
        var m = Model(Block(), Block(-1.5, 30) with { Footprint = [new(-10, -5, -1.5), new(-2, -5, -1.5), new(-6, 3, -1.5)] });
        var json = ModelFile.ToJson(m);
        Assert.Contains("\"footprint\": [", json);
        var back = ModelFile.FromJson(json, out var migration);
        Assert.Null(migration);
        Assert.Equal(m.NeighborBuildings, back.NeighborBuildings);

        // Sem vizinhos, nada vai para o arquivo, e o formato 40 abre sem eles.
        var none = ModelFile.ToJson(Model());
        Assert.DoesNotContain("neighbor", none);
        var old = JsonNode.Parse(none)!.AsObject();
        old["format"] = 40;
        Assert.Empty(ModelFile.FromJson(old.ToJsonString()).NeighborBuildings);
    }

    public static TheoryData<NeighborBuilding, string> Bad => new()
    {
        { Block(height: 0), "altura" },
        { new([new(0, 0, 0), new(1, 0, 0)], 5), "3 pontos" },
        { new([new(0, 0, 0), new(0, 8, 0), new(10, 8, 0), new(10, 0, 0)], 5), "anti-horário" },
        { new([new(0, 0, 0), new(10, 0, 0), new(10, 8, 1), new(0, 8, 0)], 5), "mesmo z" },
        { new([new(0, 0, 0), new(10, 0, 0), new(10, 8, 0), new(5, -3, 0), new(0, 8, 0)], 5), "se cruza" },
    };

    [Theory]
    [MemberData(nameof(Bad))]
    public void BadNeighborIsFound(NeighborBuilding neighbor, string message) =>
        Assert.Contains(neighbor.Validate(), e => e.Contains(message, StringComparison.Ordinal));

    [Fact]
    public void BadNeighborInTheFileIsRefused()
    {
        var e = Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(ModelFile.ToJson(Model(Block(height: -1)))));
        Assert.Contains("altura", e.Message);
        var odd = JsonNode.Parse(ModelFile.ToJson(Model(Block())))!.AsObject();
        odd["neighborBuildings"]![0]!["footprint"]!.AsArray().Add(1.0);
        Assert.Contains("pares x, y", Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(odd.ToJsonString())).Message);
    }
}
