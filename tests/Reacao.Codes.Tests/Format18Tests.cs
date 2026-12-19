using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>
/// Formato 18 (ADR 0242): ligações de aço no arquivo, com o tipo em <c>type</c>. Ida e volta dos três tipos, padrões
/// omitidos, arquivo do 17 e recusas.
/// </summary>
public class Format18Tests
{
    private static readonly ConnectionPlate Plate = new(0.0095, 0.1, 0.23, "ASTM A36");
    private static readonly FilletWeld Weld = new(0.006, 0.23, 485e3);

    private static StructuralModel Model()
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 0, 0, 4);
        m.AddNode(3, 6, 0, 4);
        var section = new Section("P", 0.01, 1e-5, 1e-5, 2e-5);
        var steel = new Material("aço", 200e6, 0.3, 77);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), section, steel));
        m.AddMember(new Member(2, m.GetNode(2), m.GetNode(3), section, steel));
        m.Connections =
        [
            new ShearPlateConnection(1, 2, 1, 2, SupportFace.ColumnFlange, Plate, new BoltGroup(0.019, "ASTM A325", 3, 1, 0.075, 0, 0.04, 0.04), Weld),
            new DoubleAngleConnection(2, 2, 1, 2, SupportFace.ColumnWeb, new AngleCleat(0.076, 0.076, 0.0079, 0.23, "ASTM A36"),
                new BoltGroup(0.019, "ASTM A325", 3, 1, 0.075, 0, 0.04, 0.035, ThreadsInShearPlane: false),
                new BoltGroup(0.019, "ASTM A325", 3, 1, 0.075, 0.14, 0.04, 0.035)),
            new EndPlateConnection(3, 2, 1, 2, SupportFace.ColumnFlange, Plate with { Width = 0.18 },
                new BoltGroup(0.016, "ASTM A325", 2, 2, 0.15, 0.1, 0.04, 0.04), Weld with { Length = 0.18 }, Weld),
        ];
        return m;
    }

    [Fact]
    public void RoundTripKeepsTheThreeTypesAndOmitsDefaults()
    {
        var json = ModelFile.ToJson(Model());
        Assert.Contains("\"type\": \"shearPlate\"", json);
        Assert.Contains("\"type\": \"endPlate\"", json);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(json, "threadsInShearPlane")); // só o false
        Assert.DoesNotMatch("\"gauge\": 0,", json); // coluna única: sem gabarito

        var copy = ModelFile.FromJson(json, out var migration);
        Assert.Null(migration);
        Assert.Equal(json, ModelFile.ToJson(copy));
        var angles = Assert.IsType<DoubleAngleConnection>(copy.Connections[1]);
        Assert.False(angles.BeamBolts.ThreadsInShearPlane);
        Assert.Equal((0.14, SupportFace.ColumnWeb), (angles.SupportBolts.Gauge, angles.Face));
        Assert.Equal(4, Assert.IsType<EndPlateConnection>(copy.Connections[2]).Bolts.Count);
    }

    [Fact]
    public void Format17OpensWithoutConnectionsAndBadValuesAreRefused()
    {
        var root = JsonNode.Parse(ModelFile.ToJson(new StructuralModel()))!.AsObject();
        root["format"] = 17;
        var old = ModelFile.FromJson(root.ToJsonString(), out var migration);
        Assert.Equal((17, ModelFile.FormatVersion), (migration!.FromVersion, migration.ToVersion));
        Assert.Empty(old.Connections);

        var json = ModelFile.ToJson(Model());
        Assert.Contains("desconhecido", Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(json.Replace("\"endPlate\"", "\"seat\""))).Message);
        Assert.Contains("espessura", Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(json.Replace("\"thickness\": 0.0095", "\"thickness\": 0"))).Message);
        Assert.Contains("barra 7", Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(json.Replace("\"supportedMember\": 2", "\"supportedMember\": 7"))).Message);
        Assert.Contains("falta \"weld\"", Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(json.Replace("\"type\": \"endPlate\"", "\"type\": \"shearPlate\""))).Message);
    }

    [Fact]
    public void ConnectionOfADeletedMemberIsNotWritten()
    {
        var m = Model();
        m.Connections = [.. m.Connections, new ShearPlateConnection(4, 2, 1, 9, SupportFace.ColumnFlange, Plate, new BoltGroup(0.019, "ASTM A325", 2, 1, 0.075, 0, 0.04, 0.04), Weld)];
        Assert.Equal(3, ModelFile.FromJson(ModelFile.ToJson(m)).Connections.Count);
    }
}
