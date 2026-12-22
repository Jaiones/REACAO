using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>8.8f: plano de referência na vista e no corte, e chapa frontal como operação composta (ADR 0163).</summary>
public class FrontPlateTests
{
    // Pilar CS 300 × 62 até o nó (0, 0, 3) e viga VS 450 × 51 de 6 m ao longo de +x.
    private static StructuralModel Model()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section Profile(string d) => new(d, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, d) };
        var o = model.AddNode(1, 0, 0, 3);
        model.AddMember(new Member(1, model.AddNode(2, 0, 0, 0), o, Profile("CS 300 x 62"), steel));
        model.AddMember(new Member(2, o, model.AddNode(3, 6, 0, 3), Profile("VS 450 x 51"), steel));
        return model;
    }

    [Fact]
    public void Plano_de_referencia_aparece_na_vista_e_corta_a_barra()
    {
        var model = Model();
        var g = new GenericConnection(1, 1, 1, 2, SupportFace.ColumnFlange,
            [new ReferencePlaneOperation(1, new PartPlacement(2, 0.2, 0, 0, PartPlane.YZ)), new CutOperation(2, 2, 0) { Part = 1 }]);
        Assert.Equal(0.2, ConnectionOperations.Start(model, g, 2), 9);
        var plane = Assert.Single(ConnectionGeometry.ReferencePlanes(model, g));
        Assert.Equal(1, plane.Part);
        var face = Assert.Single(plane.Faces);
        Assert.Equal(4, face.Length);
        Assert.All(face, p => Assert.Equal(0.2, p.X, 9));
        // Sem espessura: não é chapa, não entra nas peças.
        Assert.Empty(ConnectionGeometry.Plates(model, g));
    }

    [Fact]
    public void Chapa_frontal_recua_a_barra_e_solda_na_ponta()
    {
        var model = Model();
        var g = new GenericConnection(1, 1, 1, 2, SupportFace.ColumnFlange, [new CutOperation(1, 2, 0.15)]);
        var f = ConnectionOperations.FrontPlate(model, g, 2, 0.016);
        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, f.Operations.Select(o => o.Id));
        // A barra recua a espessura: a chapa ocupa de 150 a 166 mm do nó.
        Assert.Equal(0.166, ConnectionOperations.Start(model, f, 2), 9);
        var plate = Assert.Single(ConnectionGeometry.Plates(model, f));
        var xs = plate.Faces.SelectMany(x => x).Select(p => p.X).ToList();
        Assert.Equal((0.15, 0.166), (Math.Round(xs.Min(), 9), Math.Round(xs.Max(), 9)));
        // VS 450 × 51 (b_f = 200 mm) com 10 mm de sobra: 220 × 470 mm.
        var ys = plate.Faces.SelectMany(x => x).Select(p => p.Y).ToList();
        var zs = plate.Faces.SelectMany(x => x).Select(p => p.Z).ToList();
        Assert.Equal(0.220, ys.Max() - ys.Min(), 6);
        Assert.Equal(0.470, zs.Max() - zs.Min(), 6);
        Assert.Equal(2, f.Operations.OfType<WeldOperation>().Count(w => w.Part == 3 && w.Target == 2));
        Assert.NotEmpty(ConnectionGeometry.Welds(model, f));
    }
}
