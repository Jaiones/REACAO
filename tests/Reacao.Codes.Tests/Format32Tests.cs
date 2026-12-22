using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>Formato 32 (ADR 0256): perfil adicional, plano de referência, prolongar até a peça e abertura no perfil.</summary>
public class Format32Tests
{
    private static readonly PartPlacement OnBeam = new(2, 0, 0, 0, PartPlane.XZ);

    private static StructuralModel Model(params ConnectionOperation[] ops)
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 0, 0, 4);
        m.AddNode(3, 4, 0, 4);
        var section = new Section("P", 0.01, 1e-5, 1e-5, 2e-5);
        var steel = new Material("aço", 200e6, 0.3, 77);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), section, steel));
        m.AddMember(new Member(2, m.GetNode(2), m.GetNode(3), section, steel));
        m.Connections = [new GenericConnection(1, 2, 1, 2, SupportFace.ColumnFlange, ops) { Template = "chapaPassante" }];
        return m;
    }

    private static ConnectionOperation[] All() =>
    [
        new ProfileOperation(1, "W 310 x 32,7", "ASTM A572 G50", 0.6, OnBeam),
        new ReferencePlaneOperation(2, OnBeam with { Plane = PartPlane.YZ, X = 0.4 }),
        new ExtendOperation(3, 1, 0) { Part = 2 },
        new CutOperation(4, 2, 0.01) { Part = 2 },
        new HoleOperation(5, -2, 0.3, 0.05, 0) { Width = 0.12, Height = 0.03, Face = PartFace.TopFlange },
        new HoleOperation(6, -1, 0.5, 0, 0.1),
        new WeldOperation(7, 1, 2, true, new FilletWeld(0.006, 0.6, 485e3)),
    ];

    [Fact]
    public void NewOperationsRoundTrip()
    {
        var json = ModelFile.ToJson(Model(All()));
        var copy = ModelFile.FromJson(json, out var migration);
        Assert.Null(migration);
        Assert.Equal(json, ModelFile.ToJson(copy));
        var ops = ((GenericConnection)copy.Connections[0]).Operations;
        Assert.Equal("W 310 x 32,7", ((ProfileOperation)ops[0]).Profile);
        Assert.Equal(2, ((ExtendOperation)ops[2]).Part);
        var slot = (HoleOperation)ops[4];
        Assert.Equal((0.12, 0.03, PartFace.TopFlange), (slot.Width!.Value, slot.Height!.Value, slot.Face!.Value));
        Assert.Null(((HoleOperation)ops[5]).Width);
        var g = (GenericConnection)copy.Connections[0];
        Assert.Equal("chapaPassante", g.Without(7).With(new HoleOperation(8, 1, 0, 0, 0.02)).Template);
    }

    [Fact]
    public void Format31StillOpens()
    {
        var root = JsonNode.Parse(ModelFile.ToJson(Model(new HoleOperation(1, -2, 0.3, 0, 0.02))))!.AsObject();
        root["format"] = 31;
        Assert.Single(ModelFile.FromJson(root.ToJsonString()).Connections);
    }

    [Fact]
    public void BadReferencesAreRefused()
    {
        var plane = new ReferencePlaneOperation(1, OnBeam);
        Assert.Throws<ArgumentException>(() => Model(plane, new BoltOperation(2, new BoltGroup(0.016, "A325", 1, 1, 0, 0, 0.03, 0.03), OnBeam, [1]))); // plano não é peça
        Assert.Throws<ArgumentException>(() => Model(new ExtendOperation(1, 1, 0))); // sem peça precisa de distância
        Assert.Throws<ArgumentException>(() => Model(new ExtendOperation(1, 1, 0) { Part = -1 })); // até ela mesma
        Assert.Throws<ArgumentException>(() => Model(new HoleOperation(1, -2, 0, 0, 0) { Width = 0.1 })); // falta a altura
        Assert.Throws<ArgumentException>(() => Model(new HoleOperation(1, -2, 0, 0, 0.02) { Face = PartFace.End }));
        Assert.Throws<ArgumentException>(() => Model(new ProfileOperation(1, "", "A36", 0.5, OnBeam)));
        Assert.Throws<ArgumentException>(() => Model(new ProfileOperation(1, "W 200 x 15", "A36", 0, OnBeam)));
    }
}
