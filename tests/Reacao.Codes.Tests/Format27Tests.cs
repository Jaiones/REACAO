using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>
/// Formato 27 (ADR 0251): nas peças de parafusos, chumbadores e contato da ligação genérica a barra entra como −id.
/// Migração do 26 (mesmo número para chapa e barra) e recusas.
/// </summary>
public class Format27Tests
{
    private static readonly BoltGroup Bolts = new(0.019, "ASTM F3125 A325", 2, 1, 0.075, 0, 0.04, 0.04);

    private static StructuralModel Model()
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 0, 0, 4);
        m.AddNode(3, 4, 0, 4);
        var section = new Section("P", 0.01, 1e-5, 1e-5, 2e-5);
        var steel = new Material("aço", 200e6, 0.3, 77);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), section, steel));
        m.AddMember(new Member(2, m.GetNode(2), m.GetNode(3), section, steel));
        var at = new PartPlacement(2, 0.05, 0, 0, PartPlane.XZ);
        m.Connections =
        [
            new GenericConnection(1, 2, 1, 2, SupportFace.ColumnFlange,
            [
                PlateOperation.Rectangle(2, 0.1, 0.2, 0.008, "ASTM A36", at),
                new BoltOperation(3, Bolts, at, [2, -2]),
                new ContactOperation(4, 2, -1, ContactKind.Welded),
            ]),
        ];
        return m;
    }

    [Fact]
    public void PlateAndMemberWithTheSameNumberStayApart()
    {
        var json = ModelFile.ToJson(Model());
        var copy = ModelFile.FromJson(json, out var migration);
        Assert.Null(migration);
        Assert.Equal(json, ModelFile.ToJson(copy));
        var g = (GenericConnection)copy.Connections[0];
        Assert.Equal([2, -2], ((BoltOperation)g.Operations[1]).Parts);
        Assert.Equal((2, -1), (((ContactOperation)g.Operations[2]).PartA, ((ContactOperation)g.Operations[2]).PartB));
    }

    [Fact]
    public void Format26FileGetsTheMemberSign()
    {
        var root = JsonNode.Parse(ModelFile.ToJson(Model()))!.AsObject();
        root["format"] = 26;
        var ops = root["connections"]![0]!["operations"]!.AsArray();
        ops[1]!["parts"] = new JsonArray(2, 2); // chapa 2 e barra 2, do jeito do 26
        ops[2]!["parts"] = new JsonArray(2, 1);
        var g = (GenericConnection)ModelFile.FromJson(root.ToJsonString(), out var migration).Connections[0];
        Assert.NotNull(migration);
        Assert.Equal([2, -2], ((BoltOperation)g.Operations[1]).Parts);
        Assert.Equal(-1, ((ContactOperation)g.Operations[2]).PartB);
    }

    [Fact]
    public void PositiveMemberNumberIsRefused()
    {
        var root = JsonNode.Parse(ModelFile.ToJson(Model()))!.AsObject();
        root["connections"]![0]!["operations"]![1]!["parts"] = new JsonArray(2, 1); // 1 não é chapa criada
        Assert.Contains("já criadas", Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(root.ToJsonString())).Message);
    }
}
