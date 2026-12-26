using GeometryGym.Ifc;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Interop.Ifc;
using Reacao.Interop.Revit;
using Xunit;

namespace Reacao.Interop.Tests;

/// <summary>
/// Formato 52 (ADR 0276): posição do plano da placa na espessura, só para o desenho. Laje de 12 cm com o contorno na cota
/// 3 m: no meio, a peça vai de 2,94 a 3,06; com o contorno na face de cima (laje no nível do pavimento), de 2,88 a 3,00.
/// </summary>
public sealed class Format52Tests
{
    private static StructuralModel Model(PlateAlignment alignment)
    {
        var m = new StructuralModel();
        var concrete = new Material("C30", 2.6e7, 25, 1.1e7, 1e-5, 2.5) { Kind = MaterialKind.CastInPlaceConcrete };
        m.SetPlate(new Plate(1, [new(0, 0, 3), new(6, 0, 3), new(6, 5, 3), new(0, 5, 3)], 0.12, concrete, 0.5) { Alignment = alignment });
        return m;
    }

    [Fact]
    public void Alignment_round_trips_and_middle_stays_out_of_the_file()
    {
        var json = ModelFile.ToJson(Model(PlateAlignment.Top));
        Assert.Contains("\"alignment\": \"Top\"", json);
        Assert.Equal(PlateAlignment.Top, ModelFile.FromJson(json).Plates.Single().Alignment);
        Assert.DoesNotContain("alignment", ModelFile.ToJson(Model(PlateAlignment.Middle)));
        Assert.Equal(-0.06, Model(PlateAlignment.Top).Plates.Single().MidPlaneOffset, 12);
        Assert.Equal(0.06, Model(PlateAlignment.Bottom).Plates.Single().MidPlaneOffset, 12);
    }

    [Theory]
    [InlineData(PlateAlignment.Middle, 3.06)]
    [InlineData(PlateAlignment.Top, 3.0)]
    [InlineData(PlateAlignment.Bottom, 3.12)]
    public void Physical_ifc_and_revit_put_the_top_face_where_the_alignment_says(PlateAlignment alignment, double top)
    {
        var db = new DatabaseIfc(new StringReader(IfcPhysicalExporter.Export(Model(alignment), _ => null).Text));
        var slab = db.OfType<IfcSlab>().Single();
        var solid = (IfcExtrudedAreaSolid)slab.Representation.Representations[0].Items.First();
        var z0 = ((IfcAxis2Placement3D)((IfcLocalPlacement)slab.ObjectPlacement).RelativePlacement).Location.Coordinates[2]
            + solid.Position.Location.Coordinates[2];
        Assert.Equal(top, z0 + solid.Depth, 9);

        Assert.All(RevitExchange.Export(Model(alignment)).Package.Slabs.Single().Outline, p => Assert.Equal(top, p.Z, 9));
    }
}
