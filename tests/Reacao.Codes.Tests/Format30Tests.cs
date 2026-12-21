using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>Formato 30 (ADR 0254): solda de barra direto em barra na ligação genérica (peça soldada como −id).</summary>
public class Format30Tests
{
    private static StructuralModel Model(int part)
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 0, 0, 4);
        m.AddNode(3, 4, 0, 4);
        var section = new Section("P", 0.01, 1e-5, 1e-5, 2e-5);
        var steel = new Material("aço", 200e6, 0.3, 77);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), section, steel));
        m.AddMember(new Member(2, m.GetNode(2), m.GetNode(3), section, steel));
        m.Connections = [new GenericConnection(1, 2, 1, 2, SupportFace.ColumnFlange, [new WeldOperation(1, part, 1, true, new FilletWeld(0.008, 0.3, 485e3))])];
        return m;
    }

    [Fact]
    public void BeamWeldedStraightToTheColumn()
    {
        var json = ModelFile.ToJson(Model(-2));
        var copy = ModelFile.FromJson(json, out var migration);
        Assert.Null(migration);
        Assert.Equal(json, ModelFile.ToJson(copy));
        Assert.Equal(-2, ((WeldOperation)((GenericConnection)copy.Connections[0]).Operations[0]).Part);

        var root = JsonNode.Parse(ModelFile.ToJson(new StructuralModel()))!.AsObject();
        root["format"] = 29;
        Assert.Empty(ModelFile.FromJson(root.ToJsonString()).Connections);
    }

    [Fact]
    public void WeldToItselfOrToAnUnknownPartIsRefused()
    {
        Assert.Throws<ArgumentException>(() => Model(-1)); // a barra 1 soldada nela mesma
        Assert.Throws<ArgumentException>(() => Model(-9)); // barra fora da ligação
        Assert.Throws<ArgumentException>(() => Model(3)); // chapa que não existe
    }

    [Fact]
    public void StiffenerMayGoPastTheNodeOnlyOnTheSupportingMember()
    {
        StiffenerOperation At(int member, double position) => new(1, member, position, 0.01, 0.02, "ASTM A36", PartSide.Front, true);
        var g = new GenericConnection(1, 2, 1, 2, SupportFace.ColumnFlange, [At(1, -0.2)]);
        var m = Model(-2);
        m.Connections = [g];
        Assert.Equal(-0.2, ((StiffenerOperation)((GenericConnection)ModelFile.FromJson(ModelFile.ToJson(m)).Connections[0]).Operations[0]).Position);
        Assert.Throws<ArgumentException>(() => new GenericConnection(1, 2, 1, 2, SupportFace.ColumnFlange, [At(2, -0.2)]));
    }
}
