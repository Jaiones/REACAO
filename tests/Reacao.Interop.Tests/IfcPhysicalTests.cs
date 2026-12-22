using GeometryGym.Ifc;
using Reacao.Core.Model;
using Reacao.Interop.Ifc;
using Xunit;

namespace Reacao.Interop.Tests;

/// <summary>
/// IFC físico (peças com volume, para compatibilizar com arquitetura e instalações). O volume de cada peça é conta
/// fechada: área do perfil × comprimento de nó a nó, área da placa menos aberturas × espessura, a × b × h da sapata.
/// O mesmo arquivo foi aberto no IfcOpenShell 0.8 (leitor independente) na revisão: mesmos volumes e posições, sem erro
/// de esquema IFC4 nem das regras EXPRESS.
/// </summary>
public sealed class IfcPhysicalTests
{
    private const double B = 0.1, H = 0.2, Tf = 0.008, Tw = 0.005;

    // Perfil I: u no y local (largura das mesas), v no z local (altura).
    private static IReadOnlyList<SectionLoop> I(Section _) =>
    [
        new([(-B / 2, -H / 2), (B / 2, -H / 2), (B / 2, -H / 2 + Tf), (Tw / 2, -H / 2 + Tf), (Tw / 2, H / 2 - Tf), (B / 2, H / 2 - Tf),
             (B / 2, H / 2), (-B / 2, H / 2), (-B / 2, H / 2 - Tf), (-Tw / 2, H / 2 - Tf), (-Tw / 2, -H / 2 + Tf), (-B / 2, -H / 2 + Tf)], false),
    ];

    private static StructuralModel Frame()
    {
        var steel = new Material("ASTM A572 Gr.50", 2e8, 78.5) { Kind = MaterialKind.Steel };
        var concrete = new Material("C30", 2.6e7, 25, 1.1e7, 1e-5, 2.5) { Kind = MaterialKind.CastInPlaceConcrete };
        var s = new Section("W 200x15", 1e-3, 1e-5, 1e-6, 1e-8) { Bounds = new SectionBounds(-0.05, 0.05, -0.1, 0.1) };
        var model = new StructuralModel();
        var n1 = model.AddNode(1, 0, 0, 0);
        var n2 = model.AddNode(2, 0, 0, 3);
        var n3 = model.AddNode(3, 6, 0, 3);
        var n4 = model.AddNode(4, 3, 0, 4.5);
        model.AddMember(new Member(1, n1, n2, s, steel));
        model.AddMember(new Member(2, n2, n3, s, steel));
        model.AddMember(new Member(3, n2, n4, s, steel));
        model.SetPlate(new Plate(1, [new(0, 0, 3), new(6, 0, 3), new(6, 5, 3), new(0, 5, 3)], 0.12, concrete, 0.5)
        {
            Name = "Laje L1",
            Openings = [[new(1, 1, 3), new(2, 1, 3), new(2, 2, 3), new(1, 2, 3)]],
        });
        model.SetPlate(new Plate(2, [new(0, 5, 0), new(6, 5, 0), new(6, 5, 3), new(0, 5, 3)], 0.15, concrete, 0.5) { Kind = PlateKind.Wall });
        model.Foundations = [new Foundation(1, FoundationKind.Footing, [new FoundationColumn(1, 0.2, 0.1)], 1.2, 1.0, 0.5, 0.05, 25000)];
        return model;
    }

    private static double Area(IfcProfileDef p)
    {
        static double Shoelace(IfcCurve c)
        {
            var pts = ((IfcPolyline)c).Points.Select(q => (q.Coordinates[0], q.Coordinates[1])).ToList();
            return Math.Abs(pts.Zip(pts.Skip(1)).Sum(e => e.First.Item1 * e.Second.Item2 - e.Second.Item1 * e.First.Item2)) / 2;
        }

        var a = Shoelace(((IfcArbitraryClosedProfileDef)p).OuterCurve);
        return p is IfcArbitraryProfileDefWithVoids v ? a - v.InnerCurves.Sum(Shoelace) : a;
    }

    [Fact]
    public void Pieces_go_as_solids_with_their_real_shape_name_and_material()
    {
        var export = IfcPhysicalExporter.Export(Frame(), I);
        Assert.Empty(export.Warnings);
        var db = new DatabaseIfc(new StringReader(export.Text));
        var elements = db.OfType<IfcBuiltElement>().ToDictionary(e => e.Name);

        double Volume(IfcBuiltElement e)
        {
            var solid = (IfcExtrudedAreaSolid)e.Representation.Representations.Single().Items.Single();
            return Area(solid.SweptArea) * solid.Depth;
        }

        var area = 2 * B * Tf + Tw * (H - 2 * Tf);
        Assert.IsType<IfcColumn>(elements["Barra 1"]);
        Assert.IsType<IfcBeam>(elements["Barra 2"]);
        Assert.IsType<IfcMember>(elements["Barra 3"]);
        Assert.Equal(area * 3, Volume(elements["Barra 1"]), 9);
        Assert.Equal(area * 6, Volume(elements["Barra 2"]), 9);
        Assert.Equal(area * Math.Sqrt(9 + 2.25), Volume(elements["Barra 3"]), 9);
        Assert.Equal("W 200x15", elements["Barra 2"].ObjectType);

        Assert.IsType<IfcSlab>(elements["Laje L1"]);
        Assert.Equal((30 - 1) * 0.12, Volume(elements["Laje L1"]), 9);
        Assert.IsType<IfcWall>(elements["Parede 2"]);
        Assert.Equal(18 * 0.15, Volume(elements["Parede 2"]), 9);
        var footing = Assert.IsType<IfcFooting>(elements["Fundação 1"]);
        Assert.Equal(IfcFootingTypeEnum.PAD_FOOTING, footing.PredefinedType);
        Assert.Equal(1.2 * 1.0 * 0.5, Volume(footing), 9);

        string MaterialOf(IfcBuiltElement e) => ((IfcMaterial)e.HasAssociations.OfType<IfcRelAssociatesMaterial>().Single().RelatingMaterial).Name;
        Assert.Equal("ASTM A572 Gr.50", MaterialOf(elements["Barra 1"]));
        Assert.Equal("C30", MaterialOf(elements["Laje L1"]));
        Assert.Equal("C25", MaterialOf(footing));
        Assert.Equal("steel", ((IfcMaterial)elements["Barra 1"].HasAssociations.OfType<IfcRelAssociatesMaterial>().Single().RelatingMaterial).Category);

        // O analítico não muda: nenhuma peça física nele.
        Assert.DoesNotContain("IFCBEAM(", IfcExporter.Export(Frame()).Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Section_without_outline_goes_as_its_bounding_box_and_without_bounds_is_warned()
    {
        var model = Frame();
        var export = IfcPhysicalExporter.Export(model, _ => null);
        var db = new DatabaseIfc(new StringReader(export.Text));
        var beam = db.OfType<IfcBeam>().Single();
        var solid = (IfcExtrudedAreaSolid)beam.Representation.Representations.Single().Items.Single();
        Assert.Equal(0.1 * 0.2 * 6, Area(solid.SweptArea) * solid.Depth, 9);

        var bare = new StructuralModel();
        bare.AddMember(new Member(1, bare.AddNode(1, 0, 0, 0), bare.AddNode(2, 4, 0, 0), new Section("Digitada", 1e-3, 1e-5, 1e-6, 1e-8),
            new Material("Aço", 2e8, 78.5)));
        var warned = IfcPhysicalExporter.Export(bare, _ => null);
        Assert.Contains(warned.Warnings, w => w.StartsWith("1 barra(s) sem contorno", StringComparison.Ordinal));
    }
}
