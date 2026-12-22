using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>
/// Formato 25 (ADR 0249): propriedades por operação da ligação genérica (árvore do CYPE Connect), enrijecedor,
/// contato, bloco de concreto e modelo de cálculo por barra. Ida e volta, arquivo do 24 e recusas.
/// </summary>
public class Format25Tests
{
    private static readonly BoltGroup Bolts = new(0.019, "ASTM F3125 A325", 2, 2, 0.075, 0.1, 0.04, 0.04);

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
        var onColumn = new PartPlacement(1, 0, 0, 0, PartPlane.YZ) { Against = PartContact.Member, Face = PartFace.TopFlange, Side = PartSide.Back };
        m.Connections =
        [
            new GenericConnection(1, 2, 1, 2, SupportFace.ColumnFlange,
            [
                PlateOperation.Rectangle(1, 0.3, 0.3, 0.012, "ASTM A36", onColumn) with { Name = "CHAPA1", Corners = [new PlateCorner(2, CornerKind.Chamfer, 0.02)] },
                new PlateOperation(2, [(0, 0), (0.2, 0), (0, 0.2)], 0.008, "ASTM A36", new PartPlacement(2, 0, 0, 0, PartPlane.XZ) { Against = PartContact.Part, Part = 1 }) { Enabled = false },
                new BoltOperation(3, Bolts, onColumn, [1, 2]),
                new StiffenerOperation(4, 1, 0.15, 0.01, 0.02, "ASTM A36", PartSide.Front, BothSides: true),
                new ContactOperation(5, 1, 2, ContactKind.Welded),
                new ConcreteBlockOperation(6, 0.6, 0.6, 0.5, 25e3),
            ])
            {
                MemberModels = [new ConnectionMemberModel(2, ForceComponents.N | ForceComponents.Vz | ForceComponents.My, 0.1)],
            },
        ];
        return m;
    }

    [Fact]
    public void RoundTripKeepsOperationProperties()
    {
        var json = ModelFile.ToJson(Model());
        Assert.Contains("\"width\": 0.3", json);
        Assert.Contains("\"enabled\": false", json);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(json, "\"enabled\"")); // ligada = omitido
        Assert.Contains("\"op\": \"stiffener\"", json);
        Assert.Contains("\"forces\": \"N, Vz, My\"", json);

        var copy = ModelFile.FromJson(json, out var migration);
        Assert.Null(migration);
        Assert.Equal(json, ModelFile.ToJson(copy));
        var g = Assert.IsType<GenericConnection>(Assert.Single(copy.Connections));
        var p1 = Assert.IsType<PlateOperation>(g.Operations[0]);
        Assert.Equal((PlateShape.Rectangular, 0.3, 0.3, "CHAPA1", true), (p1.Shape, p1.Width, p1.Height, p1.Name, p1.Enabled));
        Assert.Equal((PartContact.Member, PartFace.TopFlange, PartSide.Back), (p1.At.Against, p1.At.Face, p1.At.Side));
        Assert.Equal(new PlateCorner(2, CornerKind.Chamfer, 0.02), Assert.Single(p1.Corners!));
        var p2 = Assert.IsType<PlateOperation>(g.Operations[1]);
        Assert.Equal((PlateShape.Polygon, false, PartContact.Part, 1), (p2.Shape, p2.Enabled, p2.At.Against, p2.At.Part!.Value));
        Assert.Equal(new StiffenerOperation(4, 1, 0.15, 0.01, 0.02, "ASTM A36", PartSide.Front, true), g.Operations[3]);
        Assert.Equal(new ContactOperation(5, 1, 2, ContactKind.Welded), g.Operations[4]);
        Assert.Equal(new ConcreteBlockOperation(6, 0.6, 0.6, 0.5, 25e3), g.Operations[5]);
        Assert.Equal(new ConnectionMemberModel(2, ForceComponents.N | ForceComponents.Vz | ForceComponents.My, 0.1), Assert.Single(g.MemberModels!));
        Assert.Equal(g.MemberModels, g.Without(6).MemberModels);
    }

    [Fact]
    public void Format24OpensAndBadValuesAreRefused()
    {
        var root = JsonNode.Parse(ModelFile.ToJson(new StructuralModel()))!.AsObject();
        root["format"] = 24;
        Assert.Empty(ModelFile.FromJson(root.ToJsonString()).Connections);

        var json = ModelFile.ToJson(Model());
        string Refused(string from, string to)
        {
            var bad = json.Replace(from, to);
            Assert.NotEqual(json, bad);
            return Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(bad)).Message;
        }

        Assert.Contains("canto modificado", Refused("\"vertex\": 2", "\"vertex\": 7"));
        Assert.Contains("encosta numa chapa", Refused("\"part\": 1", "\"part\": 9"));
        Assert.Contains("modelo de cálculo", Refused("\"loadDistance\": 0.1", "\"loadDistance\": -0.1"));
        Assert.Contains("enrijecedor", Refused("\"chamfer\": 0.02", "\"chamfer\": -0.02"));
    }

    [Fact]
    public void RectangularShapeMustMatchItsOutline()
    {
        var at = new PartPlacement(1, 0, 0, 0, PartPlane.YZ);
        var odd = new PlateOperation(1, [(0, 0), (0.2, 0), (0.2, 0.1), (0, 0.1)], 0.01, "ASTM A36", at) { Shape = PlateShape.Rectangular };
        Assert.Throws<ArgumentException>(() => new GenericConnection(1, 2, 1, 2, SupportFace.ColumnFlange, [odd]));
        Assert.Throws<ArgumentException>(() => new GenericConnection(1, 2, 1, 2, SupportFace.ColumnFlange, [new ContactOperation(1, 2, 2, ContactKind.Contact)]));
        Assert.Throws<ArgumentException>(() => new GenericConnection(1, 2, 1, 2, SupportFace.ColumnFlange, []) { MemberModels = [new ConnectionMemberModel(9, ForceComponents.All)] });
    }
}
