using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>
/// Formato 24 (ADR 0248): fundações do módulo Fundações (sapata isolada, de divisa, associada e bloco sobre estacas).
/// Ida e volta, arquivo do 23 e recusas.
/// </summary>
public class Format24Tests
{
    private static StructuralModel Model()
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 5, 0, 0);
        m.AddNode(3, 10, 0, 0);
        m.AddNode(4, 15, 0, 0);
        m.Foundations =
        [
            new Foundation(1, FoundationKind.Footing, [new FoundationColumn(1, 0.2, 0.4)], 1.6, 1.8, 0.5, 0.05, 25e3)
            {
                SoilPressure = 200, Steel = "CA-50",
                Bars = [new FoundationBars("a", 0.0125, 9, 0.2), new FoundationBars("b", 0.0125, 8, 0.2)],
            },
            new Foundation(2, FoundationKind.EdgeFooting, [new FoundationColumn(2, 0.2, 0.4)], 1.2, 2.4, 0.6, 0.05, 25e3)
            {
                SoilPressure = 200, LeverNode = 3, OffsetX = 0.5,
            },
            new Foundation(3, FoundationKind.CombinedFooting, [new FoundationColumn(3, 0.2, 0.4), new FoundationColumn(4, 0.2, 0.4)], 6.2, 1.8, 0.8, 0.05, 30e3)
            {
                SoilPressure = 250, OffsetX = 2.5, Rotation = 0.1,
            },
            new Foundation(4, FoundationKind.PileCap, [new FoundationColumn(4, 0.3, 0.3)], 1.9, 0.8, 0.9, 0.05, 30e3)
            {
                Piles = [new FoundationPile(-0.6, 0), new FoundationPile(0.6, 0)], PileDiameter = 0.4, PileCapacity = 500,
                Bars = [new FoundationBars("tirante", 0.016, 5)],
            },
        ];
        return m;
    }

    [Fact]
    public void RoundTripKeepsAllFoundationKinds()
    {
        var json = ModelFile.ToJson(Model());
        Assert.Contains("\"foundations\"", json);
        Assert.Contains("\"kind\": \"PileCap\"", json);
        Assert.Contains("\"leverNode\": 3", json);

        var copy = ModelFile.FromJson(json, out var migration);
        Assert.Null(migration);
        Assert.Equal(json, ModelFile.ToJson(copy));
        Assert.Equal(4, copy.Foundations.Count);
        var edge = copy.Foundations[1];
        Assert.Equal((FoundationKind.EdgeFooting, 3, 0.5), (edge.Kind, edge.LeverNode!.Value, edge.OffsetX));
        Assert.Equal([1, 2, 3, 3, 4, 4], copy.Foundations.SelectMany(f => f.Nodes));
        var cap = copy.Foundations[3];
        Assert.Equal([new FoundationPile(-0.6, 0), new FoundationPile(0.6, 0)], cap.Piles!);
        Assert.Equal(new FoundationBars("tirante", 0.016, 5), Assert.Single(cap.Bars!));
        Assert.Equal(new FoundationBars("a", 0.0125, 9, 0.2), copy.Foundations[0].Bars![0]);
    }

    [Fact]
    public void Format23OpensAndBadValuesAreRefused()
    {
        var root = JsonNode.Parse(ModelFile.ToJson(new StructuralModel()))!.AsObject();
        Assert.DoesNotContain("foundations", root.ToJsonString());
        root["format"] = 23;
        Assert.Empty(ModelFile.FromJson(root.ToJsonString()).Foundations);

        var json = ModelFile.ToJson(Model());
        string Refused(string from, string to)
        {
            var bad = json.Replace(from, to);
            Assert.NotEqual(json, bad);
            return Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(bad)).Message;
        }

        Assert.Contains("nó 9 não existe", Refused("\"leverNode\": 3", "\"leverNode\": 9"));
        Assert.Contains("viga alavanca", Refused("\"leverNode\": 3", "\"leverNode\": 2"));
        Assert.Contains("tensão admissível", Refused("\"soilPressure\": 250", "\"soilPressure\": 0"));
        Assert.Contains("diâmetro da estaca", Refused("\"pileDiameter\": 0.4", "\"pileDiameter\": -0.4"));
        Assert.Contains("repetida", Refused("\"id\": 4,\n      \"kind\": \"PileCap\"", "\"id\": 3,\n      \"kind\": \"PileCap\""));
    }

    [Fact]
    public void CombinedFootingNeedsTwoColumnsAndCoverBelowHeight()
    {
        var f = new Foundation(1, FoundationKind.CombinedFooting, [new FoundationColumn(1, 0.2, 0.2)], 2, 1, 0.5, 0.6, 25e3) { SoilPressure = 200 };
        var errors = f.Validate();
        Assert.Contains(errors, e => e.Contains("dois pilares"));
        Assert.Contains(errors, e => e.Contains("cobrimento"));
        Assert.Empty(Model().Foundations.SelectMany(x => x.Validate()));
    }

    [Fact]
    public void FoundationOnMissingNodeIsNotWritten()
    {
        var m = Model();
        m.Foundations = [.. m.Foundations, new Foundation(5, FoundationKind.Footing, [new FoundationColumn(99, 0.2, 0.2)], 1, 1, 0.4, 0.05, 25e3) { SoilPressure = 200 }];
        Assert.Equal(4, ModelFile.FromJson(ModelFile.ToJson(m)).Foundations.Count);
    }

    [Fact]
    public void GenericConnectionMayRestOnTheFoundation()
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 0, 0, 4);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), new Section("P", 0.01, 1e-5, 1e-5, 2e-5), new Material("aço", 200e6, 0.3, 77)));
        var at = new PartPlacement(1, 0, 0, 0, PartPlane.XY);
        m.Connections =
        [
            new GenericConnection(1, 1, 0, 1, SupportFace.ColumnFlange,
            [
                new PlateOperation(1, [(-0.2, -0.2), (0.2, -0.2), (0.2, 0.2), (-0.2, 0.2)], 0.025, "ASTM A36", at),
                new AnchorOperation(2, new BoltGroup(0.025, "ASTM F1554 36", 2, 2, 0.25, 0.25, 0.05, 0.05), at, [1], 0.5),
            ]),
        ];
        var copy = ModelFile.FromJson(ModelFile.ToJson(m));
        Assert.Equal((0, 1), (copy.Connections[0].SupportingMember, copy.Connections[0].SupportedMember));
        Assert.Throws<ArgumentException>(() => new GenericConnection(2, 1, 0, 1, SupportFace.ColumnFlange,
            [new AnchorOperation(1, new BoltGroup(0.025, "ASTM F1554 36", 2, 2, 0.25, 0.25, 0.05, 0.05), at, [0], 0.5)]));
    }
}
