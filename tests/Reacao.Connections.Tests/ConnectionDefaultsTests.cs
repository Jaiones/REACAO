using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Connections.Design;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>Os valores iniciais têm de caber na viga e passar nas verificações de geometria.</summary>
public class ConnectionDefaultsTests
{
    private static StructuralModel Model(bool catalog)
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section Profile(string designation) => new(designation, 0.006, 1e-4, 1e-5, 1e-7)
        {
            Profile = catalog ? new CatalogReference(ProfileCatalogs.Nbr5884.Name, designation) : null,
        };
        var n1 = model.AddNode(1, 0, 0, 3);
        model.AddMember(new Member(1, model.AddNode(3, 0, 0, 0), n1, Profile("CS 300 x 62"), steel));
        model.AddMember(new Member(2, n1, model.AddNode(2, 6, 0, 3), Profile("VS 450 x 51"), steel));
        return model;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Cabem_na_alma_e_passam_na_geometria(bool catalog)
    {
        var model = Model(catalog);
        SteelConnection[] all =
        {
            ConnectionDefaults.ShearPlate(model, 1, 1, 1, 2),
            ConnectionDefaults.DoubleAngle(model, 2, 1, 1, 2),
            ConnectionDefaults.EndPlate(model, 3, 1, 1, 2),
        };

        // VS 450 × 51: d = 450 mm, t_f = 9,5 mm; 60% da alma = 259 mm → 3 linhas (205 mm de chapa).
        var shear = (ShearPlateConnection)all[0];
        Assert.Equal(catalog ? 3 : 2, shear.Bolts.Rows);
        Assert.True(shear.Plate.Height < 0.450 - 2 * 0.0095);

        // Chapa de extremidade na altura da viga, 20 mm mais larga que a mesa de 200 mm.
        var end = (EndPlateConnection)all[2];
        Assert.Equal(catalog ? 0.450 : 0.300, end.Plate.Height, 1e-12);
        Assert.Equal(catalog ? 0.220 : 0.180, end.Plate.Width, 1e-12);

        model.Connections = all;
        foreach (var c in all)
        {
            var trail = catalog
                ? ConnectionChecks.Check(model, c, 50).Trail!
                : c switch
                {
                    ShearPlateConnection p => ShearPlateDesign.Check(p, 0.0063, "MR250", 50),
                    DoubleAngleConnection a => DoubleAngleDesign.Check(a, 0.0063, "MR250", 0.0095, "MR250", 50),
                    EndPlateConnection p => EndPlateDesign.Check(p, 0.0063, "MR250", 0.0095, "MR250", 50),
                    _ => throw new InvalidOperationException(),
                };
            Assert.All(trail.All().Where(s => s.Unit == "m" && s.Verdict is not null), s => Assert.True(s.Verdict!.Ok, $"{c.GetType().Name}: {s.Title}"));
            Assert.True(trail.Verdict!.Ok, c.GetType().Name);
        }
    }
}
