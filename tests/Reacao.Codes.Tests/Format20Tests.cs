using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>
/// Formato 20 (ADR 0244): ligação genérica por operações (chapa, parafusos, solda, corte). Ida e volta, arquivo do 19
/// e recusas.
/// </summary>
public class Format20Tests
{
    private static StructuralModel Model()
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 3);
        m.AddNode(2, 6, 0, 3);
        m.AddNode(3, 0, 0, 0);
        var section = new Section("P", 0.01, 1e-5, 1e-5, 2e-5);
        var steel = new Material("aço", 200e6, 0.3, 77);
        m.AddMember(new Member(1, m.GetNode(3), m.GetNode(1), section, steel));
        m.AddMember(new Member(2, m.GetNode(1), m.GetNode(2), section, steel));
        (double, double)[] rectangle = [(-0.1, -0.2), (0.1, -0.2), (0.1, 0.2), (-0.1, 0.2)];
        m.Connections =
        [
            new GenericConnection(1, 1, 1, 2, SupportFace.ColumnFlange,
            [
                new CutOperation(1, 2, 0.15),
                new PlateOperation(2, rectangle, 0.02, "ASTM A36", new PartPlacement(2, 0.15, 0, 0, PartPlane.YZ, Rotation: 0.5)),
                new WeldOperation(3, 2, 2, true, new FilletWeld(0.008, 0.4, 485e3)),
                new BoltOperation(4, new BoltGroup(0.019, "ASTM F3125 A325", 2, 2, 0.3, 0.12, 0.05, 0.04), new PartPlacement(2, 0.15, 0, 0, PartPlane.YZ), [2, -1]),
            ]),
        ];
        return m;
    }

    [Fact]
    public void RoundTripKeepsTheOperationsInOrder()
    {
        var json = ModelFile.ToJson(Model());
        Assert.Contains("\"type\": \"generic\"", json);
        Assert.Contains("\"op\": \"cut\"", json);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(json, "\"rotation\"")); // giro 0 omitido

        var copy = ModelFile.FromJson(json, out var migration);
        Assert.Null(migration);
        Assert.Equal(json, ModelFile.ToJson(copy));
        var g = Assert.IsType<GenericConnection>(Assert.Single(copy.Connections));
        Assert.Equal(["CutOperation", "PlateOperation", "WeldOperation", "BoltOperation"], g.Operations.Select(o => o.GetType().Name));
        var plate = (PlateOperation)g.Operations[1];
        Assert.Equal((0.1, 0.2), plate.Outline[2]);
        Assert.Equal(0.5, plate.At.Rotation);
        Assert.Equal([2, -1], ((BoltOperation)g.Operations[3]).Parts);
    }

    [Fact]
    public void Format19OpensAndBadOperationsAreRefused()
    {
        var root = JsonNode.Parse(ModelFile.ToJson(new StructuralModel()))!.AsObject();
        root["format"] = 19;
        Assert.Equal(19, ModelFile.FromJson(root.ToJsonString(), out var migration).Connections.Count + migration!.FromVersion);

        var json = ModelFile.ToJson(Model());
        Assert.Contains("desconhecida", Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(json.Replace("\"op\": \"cut\"", "\"op\": \"drill\""))).Message);
        Assert.Contains("já criadas", Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(json.Replace("\"parts\": [\n            2,", "\"parts\": [\n            9,"))).Message);
        Assert.Contains("falta \"steel\"", Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(json.Replace("\"steel\": \"ASTM A36\",", ""))).Message);
    }
}
