using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>Modelos prontos viram operações da ligação genérica com as peças no lugar.</summary>
public class ConnectionTemplatesTests
{
    // Pilar CS 300 × 62 em pé no nó 1; viga VS 450 × 51 ao longo de +X global.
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

    private static (double Min, double Max) Span(PartSolid s, Func<Vector3, double> axis)
    {
        var all = s.Faces.SelectMany(f => f).Select(axis).ToList();
        return (all.Min(), all.Max());
    }

    [Fact]
    public void Chapa_de_extremidade_fica_na_face_do_pilar()
    {
        var model = Model();
        var c = ConnectionDefaults.EndPlate(model, 1, 1, 1, 2);
        var g = ConnectionTemplates.ToGeneric(model, c);
        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, g.Operations.Select(o => o.Id));
        Assert.Equal(0.15 + 0.0095, Assert.IsType<CutOperation>(g.Operations[0]).Distance, 1e-12);

        // Face do pilar a d/2 = 150 mm; chapa de 9,5 mm para dentro da viga, na altura da viga em torno do eixo.
        var plate = Assert.Single(ConnectionGeometry.Plates(model, g));
        var x = Span(plate, p => p.X);
        Assert.Equal(0.15, x.Min, 1e-9);
        Assert.Equal(0.1595, x.Max, 1e-9);
        var z = Span(plate, p => p.Z);
        Assert.Equal(3 - 0.225, z.Min, 1e-9);
        Assert.Equal(3 + 0.225, z.Max, 1e-9);
    }

    [Fact]
    public void Chapa_de_cisalhamento_encosta_na_alma()
    {
        var model = Model();
        var c = ConnectionDefaults.ShearPlate(model, 1, 1, 1, 2);
        var g = ConnectionTemplates.ToGeneric(model, c);
        var plate = Assert.Single(ConnectionGeometry.Plates(model, g));
        var x = Span(plate, p => p.X);
        Assert.Equal(0.15, x.Min, 1e-9);
        Assert.Equal(0.15 + c.Plate.Width, x.Max, 1e-9);

        // Um lado na face da alma (t_w/2 = 3,15 mm), o outro a t_p dela.
        var y = Span(plate, p => Math.Abs(p.Y));
        Assert.Equal(0.00315, y.Min, 1e-9);
        Assert.Equal(0.00315 + 0.0095, y.Max, 1e-9);
        var bolts = Assert.IsType<BoltOperation>(g.Operations[2]);
        Assert.Equal(0.15 + c.Plate.Width - c.Bolts.EndDistance, bolts.At.X, 1e-12);
    }

    [Fact]
    public void Cantoneiras_viram_quatro_abas_sem_se_cruzar()
    {
        var model = Model();
        var c = ConnectionDefaults.DoubleAngle(model, 1, 1, 1, 2);
        var g = ConnectionTemplates.ToGeneric(model, c);
        var plates = ConnectionGeometry.Plates(model, g);
        Assert.Equal(4, plates.Count);

        // Abas na viga, uma de cada lado da alma, do canto até 76 mm da face.
        foreach (var leg in new[] { plates[0], plates[2] })
        {
            var x = Span(leg, p => p.X);
            Assert.Equal(0.15 + 0.008, x.Min, 1e-9);
            Assert.Equal(0.15 + 0.076, x.Max, 1e-9);
            Assert.Equal(0.00315, Span(leg, p => Math.Abs(p.Y)).Min, 1e-9);
        }

        // Abas no apoio, na face, de t_w/2 até t_w/2 + 76 mm.
        foreach (var leg in new[] { plates[1], plates[3] })
        {
            Assert.Equal(0.15, Span(leg, p => p.X).Min, 1e-9);
            var y = Span(leg, p => Math.Abs(p.Y));
            Assert.Equal(0.00315, y.Min, 1e-9);
            Assert.Equal(0.00315 + 0.076, y.Max, 1e-9);
        }

        Assert.Equal(new[] { plates[0].Part, 2, plates[2].Part }, g.Operations.OfType<BoltOperation>().Last().Parts);
    }
}
