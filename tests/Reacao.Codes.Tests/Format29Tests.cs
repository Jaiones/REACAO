using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>Formato 29 (ADR 0253): grupos de barras do usuário e peças definidas à mão. Ida e volta, arquivo do 28 e recusas.</summary>
public class Format29Tests
{
    private static StructuralModel Model()
    {
        var m = new StructuralModel();
        for (var i = 1; i <= 4; i++)
            m.AddNode(i, i, 0, 0);
        var section = new Section("P", 0.01, 1e-5, 1e-5, 2e-5);
        var steel = new Material("aço", 200e6, 0.3, 77);
        for (var i = 1; i <= 3; i++)
            m.AddMember(new Member(i, m.GetNode(i), m.GetNode(i + 1), section, steel));
        m.SetMemberGroup(new MemberGroup("Terças", [1, 3]));
        m.SetMemberGroup(new MemberGroup("Viga", [2]));
        m.SetPiece(new MemberPiece("P1", [3, 2, 1]));
        return m;
    }

    [Fact]
    public void RoundTripKeepsTheGroups()
    {
        var json = ModelFile.ToJson(Model());
        Assert.Contains("\"memberGroups\"", json);
        var copy = ModelFile.FromJson(json, out var migration);
        Assert.Null(migration);
        Assert.Equal(json, ModelFile.ToJson(copy));
        Assert.Equal("Terças", copy.MemberGroupOf(3)!.Name);
        Assert.Equal([1, 3], copy.MemberGroups[0].Members);
    }

    [Fact]
    public void Format28OpensAndBadGroupsAreRefused()
    {
        var root = JsonNode.Parse(ModelFile.ToJson(new StructuralModel()))!.AsObject();
        Assert.DoesNotContain("memberGroups", root.ToJsonString());
        root["format"] = 28;
        Assert.Empty(ModelFile.FromJson(root.ToJsonString()).MemberGroups);

        var m = Model();
        Assert.Throws<ArgumentException>(() => m.SetMemberGroup(new MemberGroup("Outro", [1])));
        Assert.Throws<ArgumentException>(() => m.SetMemberGroup(new MemberGroup(" ", [2])));
        Assert.Throws<ArgumentException>(() => m.SetMemberGroup(new MemberGroup("viga", [2, 3]))); // 3 já é das terças
        Assert.Equal("Viga", m.SetMemberGroup(new MemberGroup("viga", [2])).Name); // troca pelo nome, mantém a grafia

        var bad = JsonNode.Parse(ModelFile.ToJson(Model()))!.AsObject();
        bad["memberGroups"]![1]!["members"] = new JsonArray(9);
        Assert.Contains("barra 9", Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(bad.ToJsonString())).Message);
        bad["memberGroups"]![1]!["members"] = new JsonArray(1);
        Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(bad.ToJsonString()));
    }

    [Fact]
    public void RemovedMembersLeaveTheGroupOnSave()
    {
        var m = Model();
        m.SetMemberGroup(new MemberGroup("Terças", [1, 3, 99]));
        var copy = ModelFile.FromJson(ModelFile.ToJson(m));
        Assert.Equal([1, 3], copy.MemberGroups[0].Members);
        Assert.True(copy.RemoveMemberGroup("terças"));
        Assert.Null(copy.MemberGroupOf(1));
    }

    [Fact]
    public void PiecesKeepChainOrderAndOneBarPerPiece()
    {
        var json = ModelFile.ToJson(Model());
        Assert.Contains("\"pieces\"", json);
        var copy = ModelFile.FromJson(json);
        Assert.Equal([3, 2, 1], copy.PieceOf(2)!.Members);
        Assert.Throws<ArgumentException>(() => copy.SetPiece(new MemberPiece("P2", [1, 2])));
        Assert.Throws<ArgumentException>(() => copy.SetPiece(new MemberPiece("P2", [1])));

        var bad = JsonNode.Parse(json)!.AsObject();
        bad["pieces"]![0]!["members"] = new JsonArray(1, 9);
        Assert.Contains("barra 9", Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(bad.ToJsonString())).Message);

        var m = Model();
        m.SetPiece(new MemberPiece("P1", [3, 99]));
        Assert.Empty(ModelFile.FromJson(ModelFile.ToJson(m)).Pieces); // sobrou uma barra só: a peça sai
    }

    [Fact]
    public void CutByAPartKeepsThePart()
    {
        var m = Model();
        var at = new PartPlacement(1, 0, 0, 0, PartPlane.YZ);
        m.Connections =
        [
            new GenericConnection(1, 2, 1, 2, SupportFace.ColumnFlange,
            [
                PlateOperation.Rectangle(1, 0.2, 0.3, 0.012, "ASTM A36", at),
                new CutOperation(2, 2, 0) { Part = 1 },
                new CutOperation(3, 1, 0.01) { Part = -2 },
            ]),
        ];
        var json = ModelFile.ToJson(m);
        var g = (GenericConnection)ModelFile.FromJson(json).Connections[0];
        Assert.Equal((1, -2), (((CutOperation)g.Operations[1]).Part!.Value, ((CutOperation)g.Operations[2]).Part!.Value));
        Assert.Throws<ArgumentException>(() => new GenericConnection(1, 2, 1, 2, SupportFace.ColumnFlange, [new CutOperation(1, 2, 0) { Part = -2 }]));
        Assert.Throws<ArgumentException>(() => new GenericConnection(1, 2, 1, 2, SupportFace.ColumnFlange, [new CutOperation(1, 2, 0) { Part = 5 }]));
    }
}
