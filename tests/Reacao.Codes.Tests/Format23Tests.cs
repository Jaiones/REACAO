using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>
/// Formato 23 (ADR 0247): base de pilar, emenda e as operações furo, chumbadores e recorte da ligação genérica. Ida e
/// volta, arquivo do 22 e recusas.
/// </summary>
public class Format23Tests
{
    private static readonly ConnectionPlate Plate = new(0.0125, 0.2, 0.4, "ASTM A36");
    private static readonly BoltGroup Bolts = new(0.019, "ASTM F3125 A325", 2, 2, 0.075, 0.1, 0.04, 0.04);

    private static StructuralModel Model()
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 0, 0, 4);
        m.AddNode(3, 0, 0, 8);
        var section = new Section("P", 0.01, 1e-5, 1e-5, 2e-5);
        var steel = new Material("aço", 200e6, 0.3, 77);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), section, steel));
        m.AddMember(new Member(2, m.GetNode(2), m.GetNode(3), section, steel));
        m.Connections =
        [
            new ColumnBaseConnection(1, 1, 1, 1, 4, 0.025, 0.05, 0.2, 0.025, "ASTM A36", "ASTM A36", 25e3, 2)
            {
                AnchorArm = 0.18, ShearLug = new ShearLug(0.1, 0.15, 0.019),
            },
            new ColumnBaseConnection(2, 1, 1, 2, 4, 0.019, 0.05, 0.2, 0.019, "ASTM A36", "ASTM A36", 20e3),
            new SpliceConnection(3, 2, 1, 2, Plate, Bolts, Plate with { Thickness = 0.008 }, Bolts with { Columns = 1, Gauge = 0 }),
            new GenericConnection(4, 1, 1, 2, SupportFace.ColumnFlange,
            [
                new PlateOperation(1, [(-0.2, -0.2), (0.2, -0.2), (0.2, 0.2), (-0.2, 0.2)], 0.025, "ASTM A36", new PartPlacement(1, 0, 0, 0, PartPlane.YZ)),
                new HoleOperation(2, 1, 0.15, 0.15, 0.03),
                new AnchorOperation(3, Bolts with { Diameter = 0.025 }, new PartPlacement(1, 0, 0, 0, PartPlane.YZ), [1], 0.5),
                new CopeOperation(4, 2, 0.12, 0.05, Top: true),
            ]),
        ];
        return m;
    }

    [Fact]
    public void RoundTripKeepsBaseSpliceAndNewOperations()
    {
        var json = ModelFile.ToJson(Model());
        Assert.Contains("\"type\": \"columnBase\"", json);
        Assert.Contains("\"memberA\": 1", json);
        Assert.Contains("\"op\": \"cope\"", json);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(json, "\"concreteAreaRatio\"")); // 1 omitido
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(json, "\"face\"")); // só a genérica tem face

        var copy = ModelFile.FromJson(json, out var migration);
        Assert.Null(migration);
        Assert.Equal(json, ModelFile.ToJson(copy));
        var b = Assert.IsType<ColumnBaseConnection>(copy.Connections[0]);
        Assert.Equal((1, 0, 4, 0.18, 2.0), (b.Column, b.SupportingMember, b.Anchors, b.AnchorArm, b.ConcreteAreaRatio));
        Assert.Equal(new ShearLug(0.1, 0.15, 0.019), b.ShearLug);
        Assert.Equal(1.0, ((ColumnBaseConnection)copy.Connections[1]).ConcreteAreaRatio);
        var s = Assert.IsType<SpliceConnection>(copy.Connections[2]);
        Assert.Equal((1, 2, 0.008), (s.MemberA, s.MemberB, s.WebPlate.Thickness));
        var g = Assert.IsType<GenericConnection>(copy.Connections[3]);
        Assert.Equal(new HoleOperation(2, 1, 0.15, 0.15, 0.03), g.Operations[1]);
        Assert.Equal(0.5, ((AnchorOperation)g.Operations[2]).Embedment);
        Assert.Equal(new CopeOperation(4, 2, 0.12, 0.05, true), g.Operations[3]);
    }

    [Fact]
    public void Format22OpensAndBadValuesAreRefused()
    {
        var root = JsonNode.Parse(ModelFile.ToJson(new StructuralModel()))!.AsObject();
        root["format"] = 22;
        Assert.Empty(ModelFile.FromJson(root.ToJsonString()).Connections);

        var json = ModelFile.ToJson(Model());
        Assert.Contains("use 4 a 8", Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(json.Replace("\"anchors\": 4,", "\"anchors\": 3,"))).Message);
        Assert.Contains("barra 9", Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(json.Replace("\"memberB\": 2", "\"memberB\": 9"))).Message);
        Assert.Contains("chapa já criada", Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(json.Replace("\"part\": 1,", "\"part\": 7,"))).Message);
        Assert.Throws<ArgumentException>(() => new ShearPlateConnection(9, 1, 0, 2, SupportFace.ColumnFlange, Plate, Bolts, new FilletWeld(0.006, 0.2, 485e3)));
    }
}
