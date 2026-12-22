using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>Formato 31 (ADR 0255): peça em plano inclinado e barras adicionais na ligação genérica (cartela com diagonais).</summary>
public class Format31Tests
{
    private static StructuralModel Model(double tilt, IReadOnlyList<int>? others)
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 0, 0, 4);
        m.AddNode(3, 4, 0, 4);
        m.AddNode(4, 4, 0, 0);
        var section = new Section("P", 0.01, 1e-5, 1e-5, 2e-5);
        var steel = new Material("aço", 200e6, 0.3, 77);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), section, steel));
        m.AddMember(new Member(2, m.GetNode(2), m.GetNode(3), section, steel));
        m.AddMember(new Member(3, m.GetNode(2), m.GetNode(4), section, steel));
        var gusset = PlateOperation.Rectangle(1, 0.3, 0.3, 0.01, "ASTM A36", new PartPlacement(3, 0, 0, 0.2, PartPlane.XZ) { Tilt = tilt });
        m.Connections = [new GenericConnection(1, 2, 1, 2, SupportFace.ColumnFlange, [gusset, new WeldOperation(2, -3, 1, false, new FilletWeld(0.006, 0.2, 485e3))], others)];
        return m;
    }

    [Fact]
    public void TiltAndOtherMembersRoundTrip()
    {
        var json = ModelFile.ToJson(Model(0.3, [3]));
        var copy = ModelFile.FromJson(json, out var migration);
        Assert.Null(migration);
        Assert.Equal(json, ModelFile.ToJson(copy));
        var g = (GenericConnection)copy.Connections[0];
        Assert.Equal([3], g.OtherMembers!);
        Assert.Equal(0.3, ((PlateOperation)g.Operations[0]).At.Tilt);
        Assert.Equal([3], g.With(new ExtendOperation(3, 3, 0.1)).OtherMembers!);
    }

    [Fact]
    public void ZeroTiltIsOmittedAndFormat30StillOpens()
    {
        var root = JsonNode.Parse(ModelFile.ToJson(Model(0, [3])))!.AsObject();
        Assert.DoesNotContain("tilt", root.ToJsonString());
        root["format"] = 30;
        var old = ModelFile.FromJson(root.ToJsonString(), out _);
        Assert.Equal(0, ((PlateOperation)((GenericConnection)old.Connections[0]).Operations[0]).At.Tilt);
    }

    [Fact]
    public void ConnectionDroppedOnSaveWhenOtherMemberIsGone()
    {
        var m = Model(0, [3]);
        m.RemoveMember(3);
        Assert.Empty(ModelFile.FromJson(ModelFile.ToJson(m)).Connections);
    }

    [Fact]
    public void BadOtherMembersAndTiltAreRefused()
    {
        Assert.Throws<ArgumentException>(() => Model(0, null)); // barra 3 fora da ligação
        Assert.Throws<ArgumentException>(() => Model(0, [3, 3]));
        Assert.Throws<ArgumentException>(() => Model(0, [2, 3])); // já é a apoiada
        Assert.Throws<ArgumentException>(() => Model(double.NaN, [3]));
    }
}
