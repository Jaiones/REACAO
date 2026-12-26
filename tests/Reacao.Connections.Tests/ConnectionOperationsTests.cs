using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>Formato 25 no núcleo: operações desligadas, chapa retangular e chapa encostada numa face da barra.</summary>
public class ConnectionOperationsTests
{
    // Pilar CS 300 × 62 em pé no nó 1; viga VS 450 × 51 (t_w 6,3 mm, d 450, t_f 9,5) ao longo de +X global.
    private static StructuralModel Model()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section Profile(string designation) =>
            new(designation, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, designation) };
        var n1 = model.AddNode(1, 0, 0, 3);
        model.AddMember(new Member(1, model.AddNode(3, 0, 0, 0), n1, Profile("CS 300 x 62"), steel));
        model.AddMember(new Member(2, n1, model.AddNode(2, 6, 0, 3), Profile("VS 450 x 51"), steel));
        return model;
    }

    [Fact]
    public void Chapa_desligada_leva_junto_parafusos_e_solda()
    {
        var model = Model();
        var g = ConnectionTemplates.ToGeneric(model, ConnectionDefaults.ShearPlate(model, 1, 1, 1, 2));
        var off = new GenericConnection(g.Id, g.Node, g.SupportingMember, g.SupportedMember, g.Face,
            g.Operations.Select(o => o.Id == 2 ? o with { Enabled = false } : o).ToList());
        // Fica o corte e o prolongamento do pilar (topo do pilar: a chapa passa da ponta dele).
        Assert.Equal(new[] { 1, 5 }, ConnectionOperations.Active(off).Operations.Select(o => o.Id));
        Assert.Empty(ConnectionGeometry.Plates(model, off));
        Assert.Empty(ConnectionGeometry.Bolts(model, off));
        Assert.Same(g, ConnectionOperations.Active(g));
    }

    [Fact]
    public void Modelo_pronto_grava_chapa_retangular()
    {
        var model = Model();
        var p = ConnectionTemplates.ToGeneric(model, ConnectionDefaults.ShearPlate(model, 1, 1, 1, 2)).Operations.OfType<PlateOperation>().Single();
        Assert.Equal(PlateShape.Rectangular, p.Shape);
        Assert.Equal(PlateOperation.RectangleOutline(p.Width, p.Height), p.Outline);
    }

    [Theory]
    [InlineData(PartSide.Front, 0.0063 / 2, 0.0063 / 2 + 0.008)]
    [InlineData(PartSide.Back, -0.0063 / 2 - 0.008, -0.0063 / 2)]
    public void Chapa_encostada_na_alma_fica_do_lado_pedido(PartSide side, double min, double max)
    {
        // Chapa de 8 mm no plano x–z da viga (normal −y local); o y local da viga horizontal ao longo de +X é o Y global.
        var model = Model();
        var plate = PlateOperation.Rectangle(1, 0.2, 0.3, 0.008, "ASTM A36",
            new PartPlacement(2, 0.4, 0.5, 0, PartPlane.XZ) { Against = PartContact.Member, Face = PartFace.Web, Side = side });
        var g = new GenericConnection(1, 1, 1, 2, SupportFace.ColumnFlange, new ConnectionOperation[] { plate });
        var ys = ConnectionGeometry.Plates(model, g).Single().Faces.SelectMany(f => f).Select(v => v.Y).ToList();
        Assert.Equal(min, ys.Min(), 1e-9);
        Assert.Equal(max, ys.Max(), 1e-9);
    }

    [Fact]
    public void Chapa_encostada_por_fora_na_mesa_de_cima()
    {
        var model = Model();
        var plate = PlateOperation.Rectangle(1, 0.2, 0.15, 0.01, "ASTM A36",
            new PartPlacement(2, 0.4, 0, 0, PartPlane.XY) { Against = PartContact.Member, Face = PartFace.TopFlange, Side = PartSide.Front });
        var g = new GenericConnection(1, 1, 1, 2, SupportFace.ColumnFlange, new ConnectionOperation[] { plate });
        var zs = ConnectionGeometry.Plates(model, g).Single().Faces.SelectMany(f => f).Select(v => v.Z).ToList();
        Assert.Equal(3 + 0.225, zs.Min(), 1e-9);
        Assert.Equal(3 + 0.235, zs.Max(), 1e-9);
    }
}
