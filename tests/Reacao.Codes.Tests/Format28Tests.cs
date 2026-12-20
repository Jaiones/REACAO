using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>Formato 28 (ADR 0252): prolongamento da barra na ligação genérica ("Ajustar barra"). Ida e volta e recusas.</summary>
public class Format28Tests
{
    private static StructuralModel Model(double distance)
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 0, 0, 4);
        m.AddNode(3, 4, 0, 4);
        var section = new Section("P", 0.01, 1e-5, 1e-5, 2e-5);
        var steel = new Material("aço", 200e6, 0.3, 77);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), section, steel));
        m.AddMember(new Member(2, m.GetNode(2), m.GetNode(3), section, steel));
        m.Connections = [new GenericConnection(1, 2, 1, 2, SupportFace.ColumnFlange, [new ExtendOperation(1, 1, distance) { Name = "AJUSTE1" }])];
        return m;
    }

    [Fact]
    public void RoundTripKeepsTheExtension()
    {
        var json = ModelFile.ToJson(Model(0.3));
        Assert.Contains("\"op\": \"extend\"", json);
        var copy = ModelFile.FromJson(json, out var migration);
        Assert.Null(migration);
        Assert.Equal(json, ModelFile.ToJson(copy));
        Assert.Equal(new ExtendOperation(1, 1, 0.3) { Name = "AJUSTE1" }, ((GenericConnection)copy.Connections[0]).Operations[0]);
    }

    [Fact]
    public void Format27OpensAndBadExtensionIsRefused()
    {
        var root = JsonNode.Parse(ModelFile.ToJson(new StructuralModel()))!.AsObject();
        root["format"] = 27;
        Assert.Empty(ModelFile.FromJson(root.ToJsonString()).Connections);
        Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(ModelFile.ToJson(Model(0.3)).Replace("\"distance\": 0.3", "\"distance\": 0")));
        Assert.Throws<ArgumentException>(() => Model(-0.1));
        Assert.Throws<ArgumentException>(() => new GenericConnection(1, 2, 1, 2, SupportFace.ColumnFlange, [new ExtendOperation(1, 9, 0.2)]));
    }
}
